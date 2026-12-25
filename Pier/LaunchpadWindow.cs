using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Pier;

/// <summary>Full-screen app grid. Only the visible page has icons loaded. Closing it frees everything at once, except the icons, which go after ten minutes.</summary>
public sealed class LaunchpadWindow : Window
{
    private readonly int Cols, Rows; private readonly double IconDip;
    private readonly App _app; private readonly Native.MonitorInfo _mon;
    private readonly StackPanel _list = new() { Width = 660 }; private readonly ScrollViewer _results; private List<Found> _found = new(); private readonly List<Border> _rows = new();
    private FileNames? _files; private readonly System.Threading.CancellationTokenSource _stop = new(); private bool _reading;
    private readonly System.Windows.Threading.DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(200) }; private List<string>? _inside; private bool _asking, _noIndex, _wanted;
    private readonly TextBox _search; private readonly UniformGrid _grid = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _root = new(); private readonly Image _ghost = new() { IsHitTestVisible = false, Opacity = 0.8, Visibility = Visibility.Collapsed };
    private List<object> _items = new(); private int _page, _selected; private bool _closing, _busy, _moved; private Point? _pointer; private int _wheel;
    private Point? _from; private bool _swiping, _turned, _finger; private long _wheelAt; private readonly TranslateTransform _slide = new();
    private readonly IntPtr _before = Native.GetForegroundWindow(); // the window in use when Launchpad was opened
    private Border? _overlay; private AppEntry? _press; private Point _pressAt; private bool _dragging;

    internal LaunchpadWindow(App app, Native.MonitorInfo mon)
    {
        _drop?.Stop(); _app = app; _mon = mon; IconDip = app.Settings.LaunchpadIcon;
        Cols = Math.Clamp((int)((mon.Bounds.Width / mon.Scale - 120) / (IconDip + 100)), 4, 12); Rows = Math.Clamp((int)((mon.Bounds.Height / mon.Scale - (app.Settings.Suggested ? 220 : 160)) / (IconDip + 66)), 3, 8);
        _grid.RenderTransform = _slide; _grid.Columns = Cols; _grid.Rows = Rows; _ghost.Width = _ghost.Height = IconDip;
        Title = "Launchpad"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C));
        if (Wallpaper() is { } wall) _root.Children.Add(new Image { Source = wall, Stretch = Stretch.UniformToFill });
        else _root.Children.Add(new Rectangle { Fill = new SolidColorBrush(Tint) });
        _search = new TextBox { Width = 420, FontSize = 16, Padding = new Thickness(8, 5, 8, 5), Foreground = Brushes.White, CaretBrush = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 44, 0, 16) };
        System.Windows.Automation.AutomationProperties.SetName(_search, L.T("Search apps"));
        _pause.Tick += (_, _) => { _pause.Stop(); if (_wanted) ReadFiles(); if (_asking) ReadInside(); };
        _search.TextChanged += (_, _) => { _page = _selected = 0; _inside = null; _pause.Stop(); _asking = app.Settings.SearchInside && !_noIndex && Inside.Question(_search.Text, 1) != null; _wanted = app.Settings.SearchFiles && _files == null && _search.Text.Trim().Length > 1; if (_asking || _wanted) _pause.Start(); Filter(); };
        PreviewMouseMove += (_, e) => { var p = e.GetPosition(this); _moved = _pointer is { } was && was != p; _pointer = p; }; // rows that appear under a resting pointer are reported as a move too, and mustn't take the selection
        var hint = new TextBlock { Text = L.T("Search"), FontSize = 15, Foreground = White(0.65), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 28, 0, 0) };
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var panel = new DockPanel { Margin = new Thickness(60, 0, 60, 40) }; var head = new Grid { Children = { _search, hint } };
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_dots, Dock.Bottom);
        DockPanel.SetDock(_next, Dock.Top); panel.Children.Add(head); panel.Children.Add(_next); panel.Children.Add(_dots); _results = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Focusable = false }; panel.Children.Add(new Grid { Children = { _grid, _results } });
        _root.Children.Add(panel); var top = new Canvas { IsHitTestVisible = false }; top.Children.Add(_ghost); _root.Children.Add(top); Panel.SetZIndex(top, 10);
        Content = _root;
        var h = Ui.Handle(this); Native.MakeOverlay(h, false);
        Ui.Put(h, mon.Bounds.Left, mon.Bounds.Top, mon.Bounds.Width, mon.Bounds.Height, 0);
        System.Windows.Interop.HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool done) => { if (m == 0x20E) { done = true; Scroll(-(short)((long)w >> 16)); } return IntPtr.Zero; }); // sideways swipe on a touchpad
        Loaded += (_, _) => { Native.TakeKeyboard(h); Activate(); _search.Focus(); if (app.Settings.Suggested) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Suggest); };
        Deactivated += (_, _) => { if (!_busy) Finish(); };
        MouseLeftButtonUp += (_, _) => { if (!_dragging && _press == null) { if (_overlay != null) CloseFolder(); else Finish(); } };
        Filter();
    }

    /// <summary>A half-transparent colour costs nothing, while Opacity makes Windows draw on an extra surface first.</summary>
    private static Brush White(double strength) => new SolidColorBrush(Color.FromArgb((byte)(strength * 255), 255, 255, 255));
    private static readonly Color Tint = Color.FromArgb(0x78, 0x10, 0x12, 0x18); private static ImageSource? _wall; private static string _wallOf = "";
    /// <summary>A tiny decode of the wallpaper, darkened and stretched: looks blurred and costs a few KB. It is kept, because Windows has to read the whole picture for it.</summary>
    private static ImageSource? Wallpaper()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (k?.GetValue("WallPaper") is not string f || !File.Exists(f)) return null;
            string of = f + "|" + File.GetLastWriteTimeUtc(f).Ticks; if (of == _wallOf) return _wall;
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache; b.DecodePixelWidth = 40; b.UriSource = new Uri(f); b.EndInit();
            var plain = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); int w = plain.PixelWidth, h = plain.PixelHeight; var bits = new byte[w * h * 4]; plain.CopyPixels(bits, w * 4, 0);
            for (int i = 0; i < bits.Length; i += 4) { bits[i] = Mix(bits[i], Tint.B); bits[i + 1] = Mix(bits[i + 1], Tint.G); bits[i + 2] = Mix(bits[i + 2], Tint.R); }
            static byte Mix(byte under, byte over) => (byte)((under * (255 - Tint.A) + over * Tint.A) / 255);
            _wall = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, w * 4); _wall.Freeze(); _wallOf = of; return _wall;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or UriFormatException or System.Runtime.InteropServices.COMException) { return null; }
    }

    /// <summary>True from the moment it leaves the screen; the window itself closes a few frames later.</summary>
    internal bool Leaving => _closing;
    public async void Finish()
    {
        if (_closing) return; _closing = true; _pause.Stop(); if (_overlay != null) _app.Settings.Save(); // a folder may just have been renamed
        // The graphics driver keeps the full-screen drawing surface (20 MB and more) until the window has been drawn a few times at another size, for as long as Pier runs if it never is.
        // So it stays for those frames as a single pixel. The window used before gets the keyboard back at once, because commands chosen here act on it. Hiding wouldn't do, because a hidden window isn't drawn.
        var h = Ui.Handle(this); Content = null; Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 1, 1, 0x16);
        if (Native.GetForegroundWindow() == h && Native.IsWindowVisible(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before); // with nothing to go back to, Windows chooses when it closes
        for (int i = 0; i < 5; i++) { Background = new SolidColorBrush(Color.FromRgb(0, 0, (byte)(i % 2 * 8))); await System.Threading.Tasks.Task.Delay(16); }
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; _pause.Stop(); _stop.Cancel(); DropLater(); base.OnClosing(e); } // losing focus while closing must not close twice

    // ---- grid ----------------------------------------------------------------------------------------------

    private void Filter()
    {
        string q = _search.Text.Trim(); var folders = _app.Settings.Folders;
        bool searching = q.Length > 0; _results.Visibility = searching ? Visibility.Visible : Visibility.Collapsed; _grid.Visibility = _dots.Visibility = _next.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        if (searching) { Results(q); return; }
        _found = new(); _list.Children.Clear(); _rows.Clear();
        {
            var filed = folders.SelectMany(f => f.Apps).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _items = folders.Cast<object>().Concat(Catalog.Apps.Where(a => !filed.Contains(a.Id) && !_app.Settings.LaunchpadHidden.Contains(a.Id))).ToList();
        }
        Draw();
    }

    /// <summary>File names are read once, on another thread, when typing first pauses. Someone who types a few letters of an app and presses Enter never needs them.</summary>
    private async void ReadFiles()
    {
        if (_reading) return; _reading = true; var stop = _stop.Token; var files = await System.Threading.Tasks.Task.Run(() => FileNames.Read(stop)); if (_closing) return;
        _files = files; if (_search.Text.Trim().Length > 0) Results(_search.Text.Trim());
    }
    /// <summary>Asks Windows' index for the words, once typing pauses. An answer that comes after more was typed is dropped.</summary>
    private async void ReadInside()
    {
        string q = _search.Text; var found = await System.Threading.Tasks.Task.Run(() => Inside.Find(q, 12)); if (_closing || q != _search.Text) return;
        _noIndex = found == null; _inside = found; _asking = false; if (q.Trim().Length > 0) Results(q.Trim());
    }
    private readonly StackPanel _next = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), MinHeight = 0 };
    /// <summary>A line of apps that often come next. It is worked out once Launchpad can be seen.</summary>
    private void Suggest()
    {
        if (_closing) return; var all = _app.Well.Suggested(5); if (all.Count == 0) return;
        _next.Children.Add(new TextBlock { Text = L.T("Suggested"), Foreground = White(0.65), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        foreach (var a in all)
        {
            var im = new Image { Width = 26, Height = 26, Margin = new Thickness(0, 0, 9, 0) }; Load(im, a, 26); var name = new TextBlock { Text = a.Name, Foreground = Brushes.White, FontSize = 13, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var b = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { im, name } }, () => Run(a), new Thickness(11, 7, 13, 7), 12); b.Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)); b.Margin = new Thickness(0, 0, 8, 0); b.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(a, null); };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T("Suggested") + ": " + a.Name); _next.Children.Add(b);
        }
    }
    private void Results(string q)
    {
        _found = Search.Run(_app, q, _files, _inside); _selected = Math.Clamp(_selected, 0, Math.Max(0, _found.Count - 1)); _list.Children.Clear(); _rows.Clear(); string section = "";
        TextBlock Line(string t, double size, double strength) => new() { Text = t, Foreground = White(strength), FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        foreach (var f in _found)
        {
            if (f.Section != section) { section = f.Section; var head = Line(L.T(section), 12, 0.65); head.Margin = new Thickness(12, _rows.Count == 0 ? 0 : 12, 0, 4); _list.Children.Add(head); }
            bool sum = f.Section == "Calculator"; FrameworkElement pic;
            if (f.App != null || f.Path != null) { var im = new Image { Width = 32, Height = 32 }; if (f.App != null) Load(im, f.App, 32); else LoadFile(im, f.Path!); pic = im; } else pic = new TextBlock { Text = f.Glyph, FontFamily = Ui.Glyphs, FontSize = 20, Width = 32, Foreground = Brushes.White, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            pic.Margin = new Thickness(0, 0, 14, 0); var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Line((sum ? "= " : "") + f.Title, sum ? 24 : 14.5, 1) } }; if (f.Detail.Length > 0 && !sum) text.Children.Add(Line(f.Detail, 11.5, 0.6));
            var row = new DockPanel(); DockPanel.SetDock(pic, Dock.Left); row.Children.Add(pic); row.Children.Add(text);
            var box = new Border { Child = row, Padding = new Thickness(12, 7, 12, 7), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent }; System.Windows.Automation.AutomationProperties.SetName(box, f.Title); int i = _rows.Count;
            box.MouseMove += (_, _) => { if (_moved && _selected != i) { _selected = i; Mark(false); } }; box.MouseLeftButtonUp += (_, e) => { e.Handled = true; Choose(i, false); };
            if (f.App != null && f.Key != null) box.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(f.App, null); };
            else if (f.Key != null) box.MouseRightButtonUp += (_, e) => { e.Handled = true; var m = new ContextMenu(); _busy = true; m.Closed += (_, _) => _busy = false; m.Items.Add(Ui.Item("Open", () => Choose(i, false))); m.Items.Add(ShortName(f.Key, f.Title)); m.IsOpen = true; };
            _rows.Add(box); _list.Children.Add(box);
        }
        if (_found.Count == 0) { var none = Line(L.T(_wanted && _files == null || _asking ? "Searching…" : "Nothing found"), 14, 0.7); none.TextAlignment = TextAlignment.Center; none.Margin = new Thickness(0, 30, 0, 0); _list.Children.Add(none); }
        Mark(true);
    }
    private void Mark(bool scroll) { for (int i = 0; i < _rows.Count; i++) _rows[i].Background = i == _selected ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent; if (scroll && _selected < _rows.Count) { if (_selected == 0) _results.ScrollToTop(); else _rows[_selected].BringIntoView(); } }
    private void Choose(int i, bool folder)
    {
        if (i >= _found.Count) return; var f = _found[i];
        if (f.Run == null) { _search.Text = f.Title.Split(' ')[0]; _search.SelectAll(); return; } // a result goes into the box, ready to continue with or copy
        var app = f.Key != null ? Catalog.Find(f.Key) : null; if (app != null && Beside(app)) { Run(app); return; }
        Learn.Used(_app.Settings, f.Key); Finish(); if (folder && f.Path != null) Shell.Open("explorer.exe", $"/select,\"{f.Path}\""); else f.Run();
    }
    private async void LoadFile(Image im, string path) { var s = await Icons.GetAsync(path, "", (int)Math.Ceiling(32 * _mon.Scale)); if (!_closing) im.Source = s; }

    private int Pages => Math.Max(1, (_items.Count + Cols * Rows - 1) / (Cols * Rows));
    private void Draw()
    {
        _page = Math.Clamp(_page, 0, Pages - 1); _grid.Children.Clear(); _dots.Children.Clear();
        int i = _page * Cols * Rows;
        foreach (var it in _items.Skip(i).Take(Cols * Rows)) _grid.Children.Add(Tile(it, false));
        for (int p = 0; p < Pages && Pages > 1; p++)
        {
            int n = p; var d = new Border { Padding = new Thickness(6), Background = Brushes.Transparent, Child = new Ellipse { Width = 8, Height = 8, Fill = White(p == _page ? 1 : 0.4) } };
            d.MouseLeftButtonUp += (_, e) => { e.Handled = true; Turn(n - _page); }; _dots.Children.Add(d);
        }
    }

    private FrameworkElement Tile(object item, bool selected, AppFolder? inside = null)
    {
        FrameworkElement pic; string name;
        if (item is AppFolder f)
        {
            name = f.Name; var mini = new UniformGrid { Columns = 3, Rows = 3, Margin = new Thickness(7) };
            foreach (var id in f.Apps.Take(9)) if (Catalog.Find(id) is { } a) { var im = new Image { Margin = new Thickness(1.5) }; Load(im, a, 18); mini.Children.Add(im); }
            pic = new Border { Width = IconDip, Height = IconDip, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = mini };
        }
        else { var a = (AppEntry)item; name = a.Name; var im = new Image { Width = IconDip, Height = IconDip }; Load(im, a, IconDip); pic = im; }
        var label = new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 12.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 120, Margin = new Thickness(0, 7, 0, 0) };
        var t = new Border { Tag = item, Background = selected ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent, CornerRadius = new CornerRadius(12), Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new StackPanel { Children = { pic, label } } };
        t.MouseLeftButtonDown += (_, e) => { _press = item as AppEntry; _pressAt = e.GetPosition(_root); if (_press != null) t.CaptureMouse(); };
        t.MouseMove += (_, e) =>
        {
            if (_press == null || inside != null || _swiping || _finger || _search.Text.Length > 0 || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(_root);
            if (!_dragging && (p - _pressAt).Length < 8) return;
            if (!_dragging) { _dragging = true; _ghost.Source = (pic as Image)?.Source; _ghost.Visibility = Visibility.Visible; t.Opacity = 0.3; }
            Canvas.SetLeft(_ghost, p.X - IconDip / 2); Canvas.SetTop(_ghost, p.Y - IconDip / 2);
        };
        t.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true; var app = _press; bool drag = _dragging; _press = null; _dragging = false; t.ReleaseMouseCapture(); _ghost.Visibility = Visibility.Collapsed; t.Opacity = 1;
            if (drag) { if (app != null) DropOn(app, TargetAt(e.GetPosition(_root))); }
            else if (item is AppFolder folder) OpenFolder(folder);
            else Run((AppEntry)item);
        };
        t.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(item, inside); };
        return t;
    }

    private async void Load(Image im, AppEntry a, double dip) { var s = await Icons.GetAsync(a.ShellPath, a.Name, (int)Math.Ceiling(dip * _mon.Scale)); if (_closing) return; im.Source = s; if (s != null && dip == IconDip && _kept.Count < 80) _kept.Add(s); }
    // The icons of the grid (about 3 MB a page) stay for a while after closing, because loading them is most of the work of opening Launchpad.
    private static readonly HashSet<ImageSource> _kept = new(); private static System.Windows.Threading.DispatcherTimer? _drop;
    private static void DropLater()
    {
        if (_drop == null) { _drop = new() { Interval = TimeSpan.FromMinutes(10) }; _drop.Tick += (_, _) => { _drop.Stop(); _kept.Clear(); App.Tidy(); }; }
        _drop.Stop(); _drop.Start();
    }
    private MenuItem ShortName(string key, string name) => Ui.Item("Short name…", () => { Finish(); AskShortName(_app, key, name, null); });
    /// <summary>Lets the user give something a short name. Each short name belongs to one thing only; an empty one removes it.</summary>
    internal static void AskShortName(App app, string key, string name, Action? done) => new NameWindow("Short name", name, app.Settings.Aliases.GetValueOrDefault(key, ""), "Type this in Launchpad to get it first. Leave it empty to remove it.", n =>
    {
        var all = app.Settings.Aliases; foreach (var k in all.Where(a => a.Value.Equals(n, StringComparison.CurrentCultureIgnoreCase)).Select(a => a.Key).ToList()) all.Remove(k);
        if (n.Length == 0) all.Remove(key); else all[key] = n; app.Settings.Save(); done?.Invoke(); return true;
    }).Show();
    private void Run(AppEntry a) { bool beside = Beside(a); Learn.Used(_app.Settings, a.Id); Finish(); if (beside) _app.Beside(a); else a.Launch(); }
    /// <summary>With Ctrl, Stage Manager leaves the current app where it is.</summary>
    private bool Beside(AppEntry a) => Keyboard.Modifiers == ModifierKeys.Control && _app.Settings.Stage && a.IsProgram;

    private object? TargetAt(Point p)
    {
        for (var v = _root.InputHitTest(p) as DependencyObject; v != null; v = VisualTreeHelper.GetParent(v)) if (v is Border { Tag: not null } b) return b.Tag;
        return null;
    }
    private void DropOn(AppEntry app, object? target)
    {
        if (target is AppFolder f) f.Apps.Add(app.Id);
        else if (target is AppEntry other && other != app) _app.Settings.Folders.Add(new AppFolder { Apps = { other.Id, app.Id } });
        else return;
        _app.Settings.Save(); Filter();
    }
    private void Menu(object item, AppFolder? inside)
    {
        var m = new ContextMenu(); _busy = true; m.Closed += (_, _) => _busy = false;
        if (item is AppEntry a)
        {
            m.Items.Add(Ui.Item("Open", () => Run(a))); m.Items.Add(Ui.Item("Keep in dock", () => _app.TogglePin(a.Id), true, _app.Settings.Pins.Contains(a.Id))); m.Items.Add(ShortName(a.Id, a.Name));
            if (a.Exe != null) m.Items.Add(Ui.Item("Run as administrator", () => { Finish(); Shell.Open(a.Exe, "", true); }));
            if (inside == null) m.Items.Add(Ui.Item("Hide from Launchpad (search still finds it)", () => { _app.Settings.LaunchpadHidden.Add(a.Id); _app.Settings.Save(); Filter(); }));
            if (inside != null) m.Items.Add(Ui.Item("Remove from folder", () => { inside.Apps.Remove(a.Id); if (inside.Apps.Count == 0) { _app.Settings.Folders.Remove(inside); CloseFolder(); } else OpenFolder(inside); _app.Settings.Save(); Filter(); }));
        }
        else if (item is AppFolder f) { m.Items.Add(Ui.Item("Open", () => OpenFolder(f))); m.Items.Add(Ui.Item("Ungroup", () => { _app.Settings.Folders.Remove(f); _app.Settings.Save(); Filter(); })); }
        m.IsOpen = true;
    }

    // ---- folders -------------------------------------------------------------------------------------------

    private void OpenFolder(AppFolder f)
    {
        CloseFolder();
        var name = new TextBox { Text = f.Name, FontSize = 20, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        name.TextChanged += (_, _) => f.Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : "Folder";
        var wrap = new WrapPanel { Width = 5 * 140 }; foreach (var id in f.Apps) if (Catalog.Find(id) is { } a) { var t = Tile(a, false, f); t.Width = 136; t.Margin = new Thickness(2, 6, 2, 6); wrap.Children.Add(t); }
        var box = new StackPanel { Children = { name, new ScrollViewer { MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap } } };
        _overlay = new Border { Child = box, Padding = new Thickness(24), CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x3A, 0x40, 0x4C)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _overlay.MouseLeftButtonUp += (_, e) => e.Handled = true;
        _root.Children.Add(_overlay);
    }
    private void CloseFolder() { if (_overlay == null) return; _root.Children.Remove(_overlay); _overlay = null; _app.Settings.Save(); Filter(); _search.Focus(); }

    // ---- keyboard and wheel (only while this window is open and focused) ------------------------------------

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: if (_overlay != null) CloseFolder(); else if (_search.Text.Length > 0) _search.Text = ""; else Finish(); break;
            case Key.Enter when _overlay == null && _rows.Count > 0: Choose(_selected, Keyboard.Modifiers == ModifierKeys.Control); break; // Ctrl+Enter shows a file in its folder
            case Key.PageDown or Key.PageUp when _rows.Count == 0: Turn(e.Key == Key.PageDown ? 1 : -1); break;
            case Key.Down or Key.Up when _overlay == null && _rows.Count > 0: _selected = Math.Clamp(_selected + (e.Key == Key.Down ? 1 : -1), 0, _rows.Count - 1); Mark(true); break;
            default: base.OnPreviewKeyDown(e); return;
        }
        e.Handled = true;
    }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_overlay != null || _search.Text.Trim().Length > 0) return;
        if (Keyboard.Modifiers == ModifierKeys.Control) { _wheel += e.Delta; if (_wheel >= 120) Finish(); return; } // two fingers spreading on a touchpad
        Scroll(e.Delta);
    }

    // ---- swiping: a finger or pen anywhere, the mouse on empty space, or two fingers on a touchpad ----------

    /// <summary>A mouse wheel turns one page per notch; a touchpad sends many small steps, and one swipe turns one page.</summary>
    private void Scroll(int delta)
    {
        if (_overlay != null || _rows.Count > 0) return; long now = Environment.TickCount64; if (now - _wheelAt > 180) { _wheel = 0; _turned = false; } _wheelAt = now;
        bool notch = delta % 120 == 0; _wheel += delta; if (Math.Abs(_wheel) < 120 || (_turned && !notch)) return; int by = _wheel < 0 ? 1 : -1; _wheel = 0; _turned = true; Turn(by);
    }
    private void Turn(int by)
    {
        int to = Math.Clamp(_page + by, 0, Pages - 1); double from = _slide.X, wide = Math.Max(400, _grid.ActualWidth); if (to != _page) { by = to - _page; _page = to; _selected = 0; Draw(); from += Math.Sign(by) * wide * 0.55; }
        Slide(from);
    }
    private void Slide(double from)
    {
        var ease = new System.Windows.Media.Animation.CubicEase(); var time = TimeSpan.FromMilliseconds(260); _slide.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, time) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }); _slide.X = 0;
        if (Math.Abs(from) > 200) _grid.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.2, 1, time) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _swiping = false; _finger = Ui.ByTouch(e); _from = _overlay == null && _rows.Count == 0 && Pages > 1 && !_search.IsMouseOver && (_finger || TargetAt(e.GetPosition(_root)) == null) ? e.GetPosition(_root) : null; base.OnPreviewMouseLeftButtonDown(e);
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (_from is { } f && e.LeftButton == MouseButtonState.Pressed)
        {
            var d = e.GetPosition(_root) - f; if (!_swiping && Math.Abs(d.X) > 14 && Math.Abs(d.X) > Math.Abs(d.Y)) { _swiping = true; _press = null; _slide.BeginAnimation(TranslateTransform.XProperty, null); }
            if (_swiping) { bool end = d.X > 0 ? _page == 0 : _page == Pages - 1; _slide.X = end ? d.X * 0.25 : d.X; e.Handled = true; }
        }
        base.OnPreviewMouseMove(e);
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_swiping && _from is { } f) { double dx = e.GetPosition(_root).X - f.X; _swiping = false; _from = null; _press = null; Mouse.Capture(null); e.Handled = true; Turn(Math.Abs(dx) < 70 ? 0 : dx < 0 ? 1 : -1); return; }
        _from = null; base.OnPreviewMouseLeftButtonUp(e);
    }
}
