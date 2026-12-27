using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Notices that the mouse is pressed on a window's minimize button, a moment before the window goes. Windows only tells that some window
/// took the mouse; nothing is read from it, and it is asked just which part of its frame lies under the pointer.
/// </summary>
internal sealed class MinimizePress : IDisposable
{
    internal const string Chromium = "Chrome_WidgetWin_1"; // Chrome, and apps built on it
    private readonly Native.WinEventProc _cb; private readonly Action<IntPtr> _pressed; private readonly Action _closing; private IntPtr _hook;
    public MinimizePress(Action<IntPtr> pressed, Action closing) { _pressed = pressed; _closing = closing; _cb = OnCapture; _hook = Native.Listen(0x0008, 0x0008, _cb); }
    private void OnCapture(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (h == IntPtr.Zero || !Native.GetCursorPos(out var p) || !Native.GetWindowRect(h, out var r) || p.X < (r.Left + r.Right) / 2 || p.X >= r.Right || p.Y < r.Top || p.Y > r.Top + 130) return; // buttons are at the top right
        if (Native.GetDpiForMonitor(Native.MonitorFromWindow(h, 2), 0, out uint dpi, out _) != 0 || Native.GetDpiForWindow(h) != dpi) return; // Windows enlarges this old app, and the answer would be for another place
        bool Says(int x, int y) => Native.SendMessageTimeoutW(h, 0x84 /* what is here? */, IntPtr.Zero, (IntPtr)((y << 16) | (x & 0xFFFF)), 2, 40, out var part) != IntPtr.Zero && (int)part == 8 /* minimize */;
        bool on;
        if (Native.Class(h) == Chromium && p.X >= r.Right - 54 * dpi / 96 && p.Y < r.Top + 48 * dpi / 96) { _closing(); return; } // its close button. No question to the app: it may be gone before it answers
        if (Native.DwmGetWindowAttribute(h, 5 /* where its three buttons are drawn */, out Native.RECT b, 16) == 0 && b.Width > 0 && p.X >= r.Left + b.Left && p.X < r.Left + b.Right && p.Y < r.Top + b.Bottom)
            // An ordinary window answers for a layout from before Windows 10. One that draws its own buttons, like Chrome, knows better: it also says so in the middle of the first button.
            // Each button is 46 wide, counted from the right: the space Windows reports begins a little before the first one.
            on = p.X < r.Left + b.Right - (int)(92 * dpi / 96) || Says(p.X, p.Y) && Says(r.Left + b.Left + b.Width / 6, r.Top + (b.Top + b.Bottom) / 2);
        else on = Says(p.X, p.Y);
        if (on) _pressed(h);
    }
    public void Dispose() { if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
}

/// <summary>
/// The minimize effect. Windows' compositor draws thin strips of the window at the positions we give it, so the
/// app never reads the window's pixels. The helper window exists only while an animation runs.
/// </summary>
internal sealed class Genie
{
    private const int Strips = 32; // at most. Windows draws each one separately: many more make the movement stutter, many fewer look blocky
    private HwndSource? _src; private Pacer? _pacer; private int _used; private readonly List<IntPtr> _thumbs = new(); private Action? _done; private Stopwatch _clock = new();
    private Native.RECT _from, _to; private Native.SIZE _size; private bool _reverse, _scale, _slide; private double _seconds; private string _edge = "bottom"; private Native.MonitorInfo _mon = null!;
    public bool Busy => _src != null;

    /// <summary>Slides a window over one edge of the free area, in or out. At the end the picture stays until Stop, so that the real window can take its place unseen.</summary>
    public void Slide(IntPtr window, Native.RECT place, Native.MonitorInfo mon, string edge, bool comes, double speed, Action done) { Stop(); _slide = true; Play(window, place, mon.Work, mon, edge, comes, true, speed, done); }
    public void Play(IntPtr window, Native.RECT place, Native.RECT icon, Native.MonitorInfo mon, string edge, bool reverse, bool scale, double speed, Action? done)
    {
        if (!_slide) Stop(); _mon = mon; _from = Local(place); _to = Local(icon); _reverse = reverse; scale |= Motion.Simple; _scale = scale; _edge = edge; _seconds = (scale ? 0.22 : 0.38) * Motion.Length / speed; _done = done;
        _src = Layer.Create(mon, "Pier Genie");
        for (int i = 0; i < (scale ? 1 : Strips); i++) if (Native.DwmRegisterThumbnail(_src.Handle, window, out var t) == 0) _thumbs.Add(t);
        if (_thumbs.Count < (scale ? 1 : Strips)) { Stop(); return; }
        Native.DwmQueryThumbnailSourceSize(_thumbs[0], out _size); _used = 0; _clock.Restart(); Draw(0);
        Native.ShowWindow(_src.Handle, 8 /* show, don't activate */); _pacer ??= new Pacer(Tick); _pacer.Limit = Motion.Rate(); _pacer.Start();
    }

    private Native.RECT Local(Native.RECT r) => new() { Left = r.Left - _mon.Bounds.Left, Right = r.Right - _mon.Bounds.Left, Top = r.Top - _mon.Bounds.Top, Bottom = r.Bottom - _mon.Bounds.Top };
    private void Tick() { double t = _clock.Elapsed.TotalSeconds / _seconds; if (t < 1) Draw(t); else if (!_slide) Stop(); else { _pacer!.Stop(); Draw(1); var done = _done; _done = null; done?.Invoke(); } }
    private static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    private static double Mix(double a, double b, double t) => a + (b - a) * t;

    private void Draw(double t)
    {
        if (_reverse) t = 1 - t;
        if (_slide) // only the part within the free area is drawn: it comes out from under the top bar
        {
            double e = Ease(t), dx = _edge == "left" ? _to.Left - _from.Right : _edge == "right" ? _to.Right - _from.Left : 0, dy = _edge == "top" ? _to.Top - _from.Bottom : _edge == "bottom" ? _to.Bottom - _from.Top : 0;
            var now = new Rect(_from.Left + dx * e, _from.Top + dy * e, _from.Width, _from.Height); var part = Rect.Intersect(now, new Rect(_to.Left, _to.Top, _to.Width, _to.Height)); if (part.IsEmpty || part.Width < 1 || part.Height < 1) { Hide(_thumbs[0]); return; }
            double fx = _size.W / now.Width, fy = _size.H / now.Height; Put(_thumbs[0], part, new Rect((part.X - now.X) * fx, (part.Y - now.Y) * fy, part.Width * fx, part.Height * fy), 255); return;
        }
        if (_scale)
        {
            double e = Ease(t); Put(_thumbs[0], new Rect(new Point(Mix(_from.Left, _to.Left, e), Mix(_from.Top, _to.Top, e)), new Point(Mix(_from.Right, _to.Right, e), Mix(_from.Bottom, _to.Bottom, e))), new Rect(0, 0, _size.W, _size.H), (byte)(255 * (1 - 0.6 * e)));
            return;
        }
        // Work in "travel" (towards the dock) and "cross" axes; the window is pulled through a narrowing funnel.
        bool side = _edge != "bottom", back = _edge == "left";
        double a0 = side ? (back ? -_from.Right : _from.Left) : _from.Top, a1 = side ? (back ? -_from.Left : _from.Right) : _from.Bottom;
        double c0 = side ? _from.Top : _from.Left, c1 = side ? _from.Bottom : _from.Right, k0 = side ? _to.Top : _to.Left, k1 = side ? _to.Bottom : _to.Right;
        double end = side ? (back ? -_to.Left : _to.Right) : _to.Bottom, bend = Ease(t / 0.45), pull = Ease((t - 0.2) / 0.8) * (end - a0);
        double span = Math.Max(1, end - a0);
        (double P, double Lo, double Hi) At(double f) { double p = Mix(a0, a1, f) + pull, b = Ease((p - a0) / span) * bend; return (p, Mix(c0, k0, b), Mix(c1, k1, b)); }
        // Strips go where the outline bends: each covers the same sideways change, and what is already in the dock gets none.
        double seen = Math.Clamp((end - pull - a0) / Math.Max(1, a1 - a0), 0, 1); const int Samples = 64; Span<double> sum = stackalloc double[Samples + 1]; var last = At(0); sum[0] = 0;
        for (int i = 1; i <= Samples; i++) { var q = At(seen * i / Samples); sum[i] = sum[i - 1] + Math.Abs(q.Lo - last.Lo) + Math.Abs(q.Hi - last.Hi) + 0.01; last = q; }
        int n = seen <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(sum[Samples] / 2 / (6 * _mon.Scale)), 1, Strips), at = 0; double f0 = 0;
        for (int i = 0; i < n; i++)
        {
            double goal = sum[Samples] * (i + 1) / n; while (at < Samples - 1 && sum[at + 1] < goal) at++;
            double f1 = i == n - 1 ? seen : seen * (at + Math.Clamp((goal - sum[at]) / (sum[at + 1] - sum[at]), 0, 1)) / Samples;
            var (p0, _, _) = At(f0); var (p1, _, _) = At(f1); var (_, lo, hi) = At((f0 + f1) / 2); Rect dst, src;
            if (!side) { dst = new(new Point(lo, p0), new Point(hi, p1)); src = new(0, f0 * _size.H, _size.W, (f1 - f0) * _size.H); }
            else if (back) { dst = new(new Point(-p1, lo), new Point(-p0, hi)); src = new((1 - f1) * _size.W, 0, (f1 - f0) * _size.W, _size.H); }
            else { dst = new(new Point(p0, lo), new Point(p1, hi)); src = new(f0 * _size.W, 0, (f1 - f0) * _size.W, _size.H); }
            Put(_thumbs[i], dst, src, 255); f0 = f1;
        }
        for (int i = n; i < _used; i++) Hide(_thumbs[i]); _used = n;
    }
    private static Native.RECT R(Rect r) => new() { Left = (int)Math.Round(r.Left), Top = (int)Math.Round(r.Top), Right = (int)Math.Round(r.Right), Bottom = (int)Math.Round(r.Bottom) };
    private static void Put(IntPtr t, Rect dst, Rect src, byte opacity) { var p = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Dest = R(dst), Source = R(src), Opacity = opacity, Visible = true }; Native.DwmUpdateThumbnailProperties(t, ref p); }
    private static void Hide(IntPtr t) { var p = new Native.THUMBPROPS { Flags = 8, Visible = false }; Native.DwmUpdateThumbnailProperties(t, ref p); }

    public void Stop()
    {
        if (_src == null) { _slide = false; return; }
        _pacer?.Stop(); _slide = false; var done = _done; _done = null; done?.Invoke();
        foreach (var t in _thumbs) Native.DwmUnregisterThumbnail(t); _thumbs.Clear(); _src.Dispose(); _src = null;
    }

    // What the user chose in Windows. The value in use can't be trusted: an earlier Pier that was ended may have left it off.
    private static int Chosen() { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics"); return k?.GetValue("MinAnimate") as string == "0" ? 0 : 1; }
    private static void Use(int v) { var a = new Native.ANIMATIONINFO { Size = 8, MinAnimate = v }; Native.SystemParametersInfoW(0x49, 8, ref a, 0); }
    private static DispatcherTimer? _hush;
    /// <summary>Pauses Windows' window animations for a moment, while Stage Manager moves windows with its own.</summary>
    public static void Hush(Settings s, int ms = 400)
    {
        if (s.SavedMinAnimate != null || Chosen() == 0) return; // already off
        if (_hush == null) { _hush = new DispatcherTimer(); _hush.Tick += (_, _) => Loud(); }
        Use(0); _hush.Stop(); _hush.Interval = TimeSpan.FromMilliseconds(ms); _hush.Start();
    }
    private static void Loud() { if (_hush is not { IsEnabled: true }) return; _hush.Stop(); Use(Chosen()); }

    /// <summary>Windows' own window animations (one switch for all of them) are off for this session while ours is on, and put back on exit.</summary>
    public static void TakeOver(Settings s, bool on)
    {
        _hush?.Stop();
        if (on) { if (s.SavedMinAnimate == null) { s.SavedMinAnimate = Chosen(); s.Save(); } Use(0); }
        else { Use(Chosen()); if (s.SavedMinAnimate != null) { s.SavedMinAnimate = null; s.Save(); } }
    }
}

/// <summary>A tiny invisible window in a screen corner. It costs nothing until the pointer touches it.</summary>
internal sealed class HotCorner : Window
{
    public HotCorner(Native.MonitorInfo m, string corner, string action)
    {
        Title = "Pier Corner"; WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); var h = Ui.Handle(this); Native.MakeOverlay(h); const int s = 4;
        Ui.Put(h, corner.EndsWith("left") ? m.Bounds.Left : m.Bounds.Right - s, corner.StartsWith("top") ? m.Bounds.Top : m.Bounds.Bottom - s, s, s);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; t.Tick += (_, _) => { t.Stop(); if (!IsMouseOver) return; if (action == "launchpad") ((App)Application.Current).ToggleLaunchpad(m); else Actions.Run(action); };
        // A window that opens over the corner takes the pointer away, and Pier then raises the corner again (App): a pointer that rests here has not come back.
        long covered = -5000; MouseEnter += (_, _) => { if (Environment.TickCount64 - covered > 1000) t.Start(); covered = -5000; };
        MouseLeave += (_, _) => { if (Native.GetCursorPos(out var p) && Native.GetWindowRect(h, out var r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom) covered = Environment.TickCount64; };
        Closed += (_, _) => t.Stop();
    }
}

/// <summary>Black rounded screen corner. Clicks pass through it.</summary>
internal sealed class RoundCorner : Window
{
    public RoundCorner(Native.MonitorInfo m, bool left, bool top, double radius)
    {
        Title = "Pier Rounding"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; IsHitTestVisible = false;
        double r = radius; var g = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, r, r)), new EllipseGeometry(new Point(left ? r : 0, top ? r : 0), r, r));
        Content = new System.Windows.Shapes.Path { Data = g, Fill = Brushes.Black }; var h = Ui.Handle(this); Native.MakeOverlay(h);
        Native.SetWindowLongPtrW(h, Native.GWL_EXSTYLE, new IntPtr((long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE) | 0x20)); int s = (int)Math.Ceiling(r * m.Scale);
        Ui.Put(h, left ? m.Bounds.Left : m.Bounds.Right - s, top ? m.Bounds.Top : m.Bounds.Bottom - s, s, s);
    }
}

/// <summary>Contents of a folder pinned to the dock.</summary>
internal sealed class FolderWindow : Window
{
    private bool _closing; private string? _on;
    public static List<FileSystemInfo> Files(string path, string sort)
    {
        try
        {
            var all = new DirectoryInfo(path).EnumerateFileSystemInfos().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0);
            return (sort switch { "date" => all.OrderByDescending(f => f.LastWriteTimeUtc), "size" => all.OrderByDescending(f => f is FileInfo i ? i.Length : -1), _ => all.OrderByDescending(f => f is DirectoryInfo).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase) }).Take(60).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }
    public FolderWindow(AppEntry folder, List<FileSystemInfo> files, int x, int y, Native.MonitorInfo mon, string edge)
    {
        string path = folder.ShellPath; Title = "Pier Folder"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; SetResourceReference(BackgroundProperty, "Panel");
        int cols = Math.Clamp((int)Math.Ceiling(Math.Sqrt(files.Count * 1.4)), 3, 8); var grid = new WrapPanel { Width = cols * 96 };
        foreach (var f in files)
        {
            var im = new Image { Width = 48, Height = 48 }; Load(im, f.FullName, (int)(48 * mon.Scale)); var name = Ui.Label(f.Name, 11.5); name.TextAlignment = TextAlignment.Center; name.Margin = new Thickness(0, 5, 0, 0);
            var tile = Ui.Button(new StackPanel { Width = 80, Children = { im, name } }, () => { Finish(); Shell.Open(f.FullName); }, new Thickness(8, 6, 8, 6)); tile.MouseEnter += (_, _) => { _on = f.FullName; if (Peek.IsOpen) Peek.Show(_on, mon); }; tile.MouseLeave += (_, _) => { if (!Peek.IsOpen) _on = null; }; grid.Children.Add(tile);
        }
        if (files.Count == 0) grid.Children.Add(Ui.Label("This folder is empty or can't be read."));
        double height = Math.Min(480, Math.Max(1, Math.Ceiling(files.Count / (double)cols)) * 84); var head = Ui.Label(folder.Name, 14); head.FontWeight = FontWeights.SemiBold;
        var open = Ui.Button(Ui.Label("Open in Explorer", 12, "Accent"), () => { Finish(); Shell.Open(path); }); var top = new DockPanel { Margin = new Thickness(6, 0, 6, 8) }; DockPanel.SetDock(open, Dock.Right); top.Children.Add(open); top.Children.Add(head);
        Content = new StackPanel { Margin = new Thickness(12), Children = { top, new ScrollViewer { Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid } } };
        double k = mon.Scale; int w = (int)((cols * 96 + 42) * k), h = (int)((height + 64) * k), l = edge switch { "left" => x, "right" => x - w, _ => x - w / 2 }, t = edge == "bottom" ? y - h : y - h / 2;
        var hwnd = Ui.Handle(this); Native.MakeOverlay(hwnd, false); int round = 2; Native.DwmSetWindowAttribute(hwnd, 33, ref round, 4);
        Ui.Put(hwnd, Math.Clamp(l, mon.Work.Left, Math.Max(mon.Work.Left, mon.Work.Right - w)), Math.Clamp(t, mon.Work.Top, Math.Max(mon.Work.Top, mon.Work.Bottom - h)), w, h, 0);
        Loaded += (_, _) => Activate(); Deactivated += (_, _) => Finish(); KeyDown += (_, e) => { if (e.Key == Key.Escape) { if (!Peek.Shut()) Finish(); } else if (e.Key == Key.Space && !Peek.Shut() && _on != null && ((App)Application.Current).Settings.Peek) Peek.Show(_on, mon); }; // the file under the pointer
    }
    private static async void Load(Image im, string path, int px) => im.Source = await Icons.PictureAsync(path, px);
    private void Finish() { if (!_closing) Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; Peek.Shut(); base.OnClosing(e); }
}

/// <summary>Changes one dock icon's name, picture and size.</summary>
internal sealed class IconWindow : Window
{
    public IconWindow(App app, AppEntry a)
    {
        var old = app.Settings.Icons.GetValueOrDefault(a.Id); string? image = old?.Image;
        Title = L.T("Edit icon"); Width = 360; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; Ui.Centre(this); SetResourceReference(BackgroundProperty, "Panel");
        var name = new TextBox { Text = old?.Name ?? a.Name, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 12) }; var file = Ui.Label(image ?? "Original picture", 12, "SubText"); file.Margin = new Thickness(0, 6, 0, 12);
        var pick = new Button { Content = L.T("Choose picture…"), Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        pick.Click += (_, _) => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Pictures|*.png;*.ico;*.jpg;*.jpeg;*.bmp" }; if (d.ShowDialog() == true) { image = d.FileName; file.Text = image; } };
        var size = new Slider { Minimum = 0.5, Maximum = 1.5, Value = old?.Scale ?? 1, Margin = new Thickness(0, 4, 0, 14) };
        void Save(IconEdit? e) { if (e == null) app.Settings.Icons.Remove(a.Id); else app.Settings.Icons[a.Id] = e; app.Settings.Save(); app.ResetDocks(); Close(); }
        var ok = new Button { Content = L.T("Save"), IsDefault = true, Padding = new Thickness(16, 3, 16, 3) }; ok.Click += (_, _) => Save(new IconEdit { Name = name.Text.Trim().Length == 0 || name.Text.Trim() == a.Name ? null : name.Text.Trim(), Image = image, Scale = size.Value });
        var reset = new Button { Content = L.T("Use original"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) }; reset.Click += (_, _) => Save(null);
        Content = new StackPanel { Margin = new Thickness(20), Children = { Ui.Label("Name"), name, pick, file, Ui.Label("Size"), size, new StackPanel { Orientation = Orientation.Horizontal, Children = { ok, reset } } } };
    }
}

/// <summary>Changes the wallpaper through the day using the pictures in a folder, spread evenly over 24 hours.</summary>
internal static class DayWallpaper
{
    private static string _shown = "", _looked = ""; private static bool _busy;
    /// <summary>Asked with every tick of the clock, but it looks into the folder only once a minute, and on another thread: its drive may be asleep or far away.</summary>
    public static async void Update(Settings s)
    {
        if (s.WallpaperFolder.Length == 0) { Restore(s); return; }
        string from = s.WallpaperFolder, look = from + DateTime.Now.ToString("|HH:mm"); if (_busy || look == _looked) return; _looked = look; _busy = true;
        try
        {
            var files = await System.Threading.Tasks.Task.Run(() => Directory.GetFiles(s.WallpaperFolder).Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp").OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()); // 2.jpg before 10.jpg
            s = ((App)Application.Current).Settings; if (s.WallpaperFolder != from) { _looked = ""; return; } /* chosen anew meanwhile */ if (files.Count == 0) return;
            string f = files[(int)(DateTime.Now.TimeOfDay.TotalDays * files.Count)]; if (f == _shown) return;
            if (s.SavedWallpaper == null) { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"); s.SavedWallpaper = k?.GetValue("WallPaper") as string ?? ""; s.Save(); }
            _shown = f; Native.SystemParametersInfoW(20, 0, f, 3);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        finally { _busy = false; }
        if (_looked.Length == 0 && ((App)Application.Current).Settings is { WallpaperFolder.Length: > 0 } now) Update(now);
    }
    private static void Restore(Settings s) { if (s.SavedWallpaper == null) return; Native.SystemParametersInfoW(20, 0, s.SavedWallpaper, 3); s.SavedWallpaper = null; _shown = _looked = ""; s.Save(); }
}
