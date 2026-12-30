using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Enumeration;

namespace Pier;

/// <summary>
/// Which apps are using the microphone, camera or location right now. Windows keeps this list for its own privacy page;
/// Pier waits for it to change and reads it. Nothing is recorded.
/// </summary>
internal sealed class InUse : IDisposable
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    public static readonly (string Key, string Glyph, string Name)[] Kinds = { ("microphone", "\uE720", "Microphone"), ("webcam", "\uE722", "Camera"), ("location", "\uE81D", "Location") };
    private readonly List<(RegistryKey Key, AutoResetEvent Signal, RegisteredWaitHandle Wait)> _watch = new(); private readonly Action _changed; private bool _closed;

    public InUse(Action<Action> post, Action changed)
    {
        _changed = changed;
        foreach (var kind in Kinds)
        {
            var key = Registry.CurrentUser.OpenSubKey(Store + kind.Key); if (key == null) continue;
            var signal = new AutoResetEvent(false); Arm(key, signal);
            _watch.Add((key, signal, ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => post(() => { if (_closed) return; Arm(key, signal); _changed(); }), null, -1, false)));
        }
    }
    private static void Arm(RegistryKey k, AutoResetEvent e) => Native.RegNotifyChangeKeyValue(k.Handle.DangerousGetHandle(), true, 0x10000005, e.SafeWaitHandle.DangerousGetHandle(), true);

    /// <summary>When the first of the apps using it now began to.</summary>
    public static DateTime? Since(string kind)
    {
        long first = 0; try { using var root = Registry.CurrentUser.OpenSubKey(Store + kind); if (root != null) Look(root); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { } return first > 0 && first < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(first).ToLocalTime() : null;
        void Look(RegistryKey k) { foreach (var n in k.GetSubKeyNames()) { using var x = k.OpenSubKey(n); if (x == null) continue; if (n == "NonPackaged") Look(x); else if (x.GetValue("LastUsedTimeStart") is long a && a > 0 && x.GetValue("LastUsedTimeStop") is 0L && (first == 0 || a < first)) first = a; } }
    }
    /// <summary>Names of the apps using one device now.</summary>
    public static List<string> Read(string kind)
    {
        var names = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Store + kind); if (root == null) return names;
            void Look(RegistryKey parent, bool desktop)
            {
                foreach (var n in parent.GetSubKeyNames())
                {
                    if (n == "NonPackaged") { using var inner = parent.OpenSubKey(n); if (inner != null) Look(inner, true); continue; }
                    using var k = parent.OpenSubKey(n);
                    if (k?.GetValue("LastUsedTimeStart") is long a && a > 0 && k.GetValue("LastUsedTimeStop") is long b && b == 0)
                        names.Add(desktop ? Path.GetFileNameWithoutExtension(n.Replace('#', '\\')) : Catalog.Apps.FirstOrDefault(x => x.Id.StartsWith(n + "!", StringComparison.OrdinalIgnoreCase))?.Name ?? n.Split('_')[0]);
                }
            }
            Look(root, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names.Distinct().ToList();
    }
    public void Dispose() { _closed = true; foreach (var (k, s, w) in _watch) { w.Unregister(null); k.Dispose(); s.Dispose(); } _watch.Clear(); }
}

/// <summary>Says when a paired Bluetooth device connects or leaves. Windows raises the events; Pier never scans.</summary>
internal sealed class BluetoothNotice : IDisposable
{
    private readonly List<DeviceWatcher> _watch = new(); private readonly Dictionary<string, string> _names = new(); internal int Ready; private bool _closed;
    public BluetoothNotice(Dispatcher ui)
    {
        foreach (var protocol in new[] { "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}" }) // classic, low energy
            try
            {
                var w = DeviceInformation.CreateWatcher($"System.Devices.Aep.ProtocolId:=\"{protocol}\" AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True AND System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True", null, DeviceInformationKind.AssociationEndpoint); bool listed = false;
                w.Added += (_, d) => { bool tell = listed; ui.BeginInvoke(() => { if (_closed) return; _names[d.Id] = d.Name; if (tell && d.Name.Length > 0) Osd.Message("\uE702", L.T("{0} connected", d.Name), null); }); };
                w.Removed += (_, d) => ui.BeginInvoke(() => { if (!_closed && _names.Remove(d.Id, out var n) && n.Length > 0) Osd.Message("\uE702", L.T("{0} disconnected", n), null); });
                w.Updated += (_, _) => { };
                w.EnumerationCompleted += (_, _) => { listed = true; Interlocked.Increment(ref Ready); };
                w.Start(); _watch.Add(w);
            }
            catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException) { }
    }
    public void Dispose() { _closed = true; foreach (var w in _watch) if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); _watch.Clear(); }
}

/// <summary>
/// A stack: the newest items of a folder, fanning out from its dock icon. Photos and documents show their own picture. Arrow keys and
/// Enter work, and an item can be dragged into another app.
/// </summary>
internal sealed class FanWindow : Window
{
    private const double Step = 60, Pic = 48, Label = 290; private bool _closing, _leaving, _dragging; private int _at = -1; private readonly List<(Border Label, Action Open, string? Path)> _rows = new(); private readonly Native.MonitorInfo _mon; private readonly Canvas _canvas = new();
    /// <summary>Downloads that aren't finished yet are left out.</summary>
    internal static bool Finished(FileSystemInfo f) => f is DirectoryInfo || f.Extension.ToLowerInvariant() is not (".crdownload" or ".part" or ".partial" or ".download" or ".opdownload" or ".tmp");
    public FanWindow(AppEntry folder, List<FileSystemInfo> all, int x, int y, Native.MonitorInfo mon, string edge = "bottom")
    {
        _mon = mon; Title = "Pier Fan"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; Content = _canvas;
        double k = mon.Scale, above = (y - mon.Work.Top) / k, below = (mon.Work.Bottom - y) / k; bool side = edge != "bottom", down = side && below > above; int sign = edge == "right" ? -1 : 1; bool labelsRight = edge == "left"; // names stand away from the dock's own edge
        var files = all.Where(Finished).ToList(); int n = Math.Clamp((int)((down ? below : above) / Step) - 1, 1, 10); var shown = files.Take(n).ToList(); double high = (shown.Count + 1) * Step + 24, bow = Math.Pow(shown.Count, 2) * 0.85 + 34;
        double leftRoom = (labelsRight ? 40 : Label + Pic) + (sign < 0 ? bow : 0), rightRoom = (labelsRight ? Label + Pic : 40) + (sign > 0 ? bow : 0), centre = leftRoom; if (side) x += (int)(sign * 38 * k);
        void Add(int i, string text, string about, FrameworkElement pic, Action open, string? path)
        {
            var words = new StackPanel { Children = { Ui.Label("", 12.5) } }; ((TextBlock)words.Children[0]).Text = text; if (about.Length > 0) words.Children.Add(Ui.Label(about, 10.5, "SubText"));
            var label = new Border { Child = words, Padding = new Thickness(9, 3, 9, 4), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Margin = new Thickness(10, 0, 10, 0), MaxWidth = Label - 20, VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Panel"); int me = _rows.Count; _rows.Add((label, open, path));
            pic.Width = pic.Height = Pic; var row = new DockPanel { Width = Label + Pic, Height = Step - 4, Background = Brushes.Transparent, LastChildFill = false, Cursor = Cursors.Hand }; var where = labelsRight ? Dock.Left : Dock.Right; DockPanel.SetDock(pic, where); DockPanel.SetDock(label, where); row.Children.Add(pic); row.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(row, text); row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Finish(); open(); }; row.MouseEnter += (_, _) => Select(me); Point press = default; row.MouseLeftButtonDown += (_, e) => press = e.GetPosition(this);
            if (path != null)
            {
                row.MouseMove += (_, e) => { if (e.LeftButton != MouseButtonState.Pressed || _dragging || (e.GetPosition(this) - press).Length < 8) return; _dragging = true; try { Drag.Out(DataFormats.FileDrop, new[] { path }, DragDropEffects.Copy | DragDropEffects.Link); } finally { _dragging = false; Finish(); } }; // never a move, so a slip can't lose a file
                row.MouseRightButtonUp += (_, e) => { e.Handled = true; Finish(); Shell.Open("explorer.exe", $"/select,\"{path}\""); }; row.ToolTip = L.T("Right-click: show in Explorer");
            }
            double bend = sign * i * i * 0.85, py = down ? 12 + (i + 0.5) * Step : high - 12 - (i + 0.5) * Step, home = down ? 12 : high - 12; var move = new TranslateTransform(); double pivot = labelsRight ? Pic / 2 : Label + Pic / 2;
            row.RenderTransform = new TransformGroup { Children = { new RotateTransform(sign * (down ? -1 : 1) * i * 0.9, pivot, (Step - 4) / 2), move } }; Canvas.SetLeft(row, centre - pivot + bend); Canvas.SetTop(row, py - (Step - 4) / 2); _canvas.Children.Add(row);
            if (Power.Read().Saver) return; var time = TimeSpan.FromMilliseconds((170 + i * 20) / ((App)Application.Current).Settings.AnimationSpeed); var ease = new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(home - py, 0, time) { EasingFunction = ease }.Paced()); move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-bend, 0, time) { EasingFunction = ease }.Paced()); row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time).Paced());
        }
        for (int i = 0; i < shown.Count; i++) { var f = shown[i]; var im = new Image(); RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); Load(im, f.FullName, (int)(Pic * k)); Add(i, f.Name, About(f), im, () => Shell.Open(f.FullName), f.FullName); }
        int more = files.Count - shown.Count; string rest = all.Count == 0 ? L.T("This folder is empty or can't be read.") : more > 0 && all.Count < 60 ? L.T("{0} more in Explorer", more) : L.T("Open in Explorer");
        Add(shown.Count, rest, "", new Border { CornerRadius = new CornerRadius(Pic / 2), Child = new TextBlock { Text = "\uE838", FontFamily = Ui.Glyphs, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Text") }.Themed(Border.BackgroundProperty, "Panel"), () => Shell.Open(folder.ShellPath), null);
        var h = Ui.Handle(this); Native.MakeOverlay(h, false); Ui.Put(h, x - (int)(centre * k), down ? y - (int)((12 + Step / 2) * k) : y - (int)((side ? high - 12 - Step / 2 : high) * k), (int)((leftRoom + rightRoom) * k), (int)(high * k), 0);
        Loaded += (_, _) => { Activate(); Focus(); }; Deactivated += (_, _) => { if (!_dragging) Finish(); }; PreviewKeyDown += (_, e) => { e.Handled = true; Press(e.Key, down); }; MouseLeftButtonUp += (_, _) => Finish();
    }
    private static string About(FileSystemInfo f)
    {
        try { string when = f.LastWriteTime.Date == DateTime.Today ? f.LastWriteTime.ToString("t") : f.LastWriteTime.ToString("d"); return f is FileInfo i ? $"{when}  ·  {(i.Length >= 1 << 20 ? $"{i.Length / 1048576.0:0.0} MB" : $"{Math.Max(1, i.Length >> 10)} KB")}" : when; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
    private void Press(Key key, bool down)
    {
        if (key == Key.Escape) { if (!Peek.Shut()) Finish(); } else if (key == Key.Space) { if (!Peek.Shut() && _at >= 0 && _rows[_at].Path is { } file && ((App)Application.Current).Settings.Peek) Peek.Show(file, _mon); } else if (key == Key.Enter && _at >= 0) { Finish(); _rows[_at].Open(); }
        else if (key is Key.Up or Key.Down or Key.Tab) Select(_at < 0 ? 0 : (_at + (key == Key.Tab || key == Key.Down == down ? 1 : -1) + _rows.Count) % _rows.Count);
    }
    private void Select(int i) { if (_at >= 0) _rows[_at].Label.BorderBrush = Brushes.Transparent; _at = i; _rows[i].Label.SetResourceReference(Border.BorderBrushProperty, "Accent"); if (Peek.IsOpen) if (_rows[i].Path is { } file) Peek.Show(file, _mon); else Peek.Shut(); }
    private static async void Load(Image im, string path, int px) => im.Source = await Icons.PictureAsync(path, px);
    private void Finish()
    {
        if (_closing || _leaving) return; _leaving = true; Peek.Shut(); IsHitTestVisible = false; if (Power.Read().Saver) { Close(); return; }
        var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110)); a.Completed += (_, _) => { if (!_closing) Close(); }; _canvas.BeginAnimation(OpacityProperty, a.Paced());
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }
}

/// <summary>Adds a command, file or web link to the dock. A link opens in the user's own browser.</summary>
internal sealed class CommandWindow : Window
{
    public CommandWindow(App app)
    {
        Title = L.T("Command or link"); Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; Ui.Centre(this); SetResourceReference(BackgroundProperty, "Panel");
        TextBox Box() => new() { Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 12) }; TextBox name = Box(), target = Box(), args = Box();
        var ok = new Button { Content = L.T("Add"), IsDefault = true, Padding = new Thickness(16, 3, 16, 3), HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) =>
        {
            string t = target.Text.Trim().Trim('"'); if (t.Length == 0) { target.Focus(); return; }
            string id = "cmd:" + Guid.NewGuid().ToString("N")[..8]; app.Settings.Commands[id] = new DockCommand { Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : t, Target = t, Args = args.Text.Trim() }; app.TogglePin(id); Close();
        };
        Content = new StackPanel { Margin = new Thickness(20), Children = { Ui.Label("Name"), name, Ui.Label("Program, file or link"), target, Ui.Label("Options (not needed for links)"), args, ok } };
    }
}

/// <summary>Live pictures of minimized windows, drawn by Windows over their places in the dock.</summary>
internal sealed class DockShots : IDisposable
{
    private readonly HwndSource _layer; private readonly Native.MonitorInfo _mon; private readonly Dictionary<IntPtr, IntPtr> _thumbs = new(); private bool _on = true;
    public DockShots(IntPtr dock, Native.MonitorInfo mon) { _mon = mon; _layer = Layer.Create(mon, "Pier Shots"); Native.SetWindowLongPtrW(_layer.Handle, -8, dock); Native.ShowWindow(_layer.Handle, 8); }
    internal int Count => _thumbs.Count;
    public void Keep(IEnumerable<IntPtr> windows)
    {
        var want = windows.ToHashSet(); foreach (var h in _thumbs.Keys.Where(h => !want.Contains(h)).ToList()) { Native.DwmUnregisterThumbnail(_thumbs[h]); _thumbs.Remove(h); }
        foreach (var h in want) if (!_thumbs.ContainsKey(h) && Native.DwmRegisterThumbnail(_layer.Handle, h, out var t) == 0) _thumbs[h] = t;
    }
    public void Draw(IntPtr window, double x, double y, double size) { if (_thumbs.TryGetValue(window, out var t)) PreviewWindow.Fit(t, x - _mon.Bounds.Left, y - _mon.Bounds.Top, size, size); }
    public void Show(bool on) { if (on == _on) return; _on = on; Native.ShowWindow(_layer.Handle, on ? 8 : 0); }
    public void Dispose() { foreach (var t in _thumbs.Values) Native.DwmUnregisterThumbnail(t); _thumbs.Clear(); _layer.Dispose(); }
}
