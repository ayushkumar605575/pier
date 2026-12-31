using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Pier;

/// <summary>Full-screen app grid. Only the visible page has icons loaded. Closing it frees everything at once, except the icons, which go after ten minutes.</summary>
internal sealed class LaunchpadWindow : Window, ILaunchpad
{
    private readonly int Cols, Rows; private readonly double IconDip;
    private readonly App _app; private readonly Native.MonitorInfo _mon;
    private readonly Finder _find; private readonly TextBox _search; private readonly UniformGrid _grid = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _root = new(); private readonly Image _ghost = new() { IsHitTestVisible = false, Opacity = 0.8, Visibility = Visibility.Collapsed };
    private List<object> _items = new(); private int _page; private bool _closing; private int _wheel;
    private Point? _from; private bool _swiping, _turned, _finger; private long _wheelAt; private readonly TranslateTransform _slide = new();
    private readonly IntPtr _before = Native.GetForegroundWindow(); // the window in use when Launchpad was opened
    private Border? _overlay; private AppEntry? _press; private Point _pressAt; private bool _dragging;

    internal LaunchpadWindow(App app, Native.MonitorInfo mon)
    {
        _drop?.Stop(); _app = app; _mon = mon; IconDip = app.Settings.LaunchpadIcon;
        Cols = Math.Clamp((int)((mon.Bounds.Width / mon.Scale - 120) / (IconDip + 100)), 4, 12); Rows = Math.Clamp((int)((mon.Bounds.Height / mon.Scale - 160 - (app.Settings.Suggested ? 60 : 0) - (app.Closed?.Items.Count > 0 ? app.Settings.Suggested ? 44 : 60 : 0)) / (IconDip + 66)), 3, 8);
        _grid.RenderTransform = _slide; _grid.Columns = Cols; _grid.Rows = Rows; _ghost.Width = _ghost.Height = IconDip;
        Title = "Launchpad"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C));
        if (Wallpaper() is { } wall) _root.Children.Add(new Image { Source = wall, Stretch = Stretch.UniformToFill });
        else _root.Children.Add(new Rectangle { Fill = new SolidColorBrush(Tint) });
        _search = new TextBox { Width = 420, FontSize = 16, Padding = new Thickness(8, 5, 8, 5), Foreground = Brushes.White, CaretBrush = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)), BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 44, 0, 16) };
        _find = new Finder(app, mon, this, _search, 660, new Look((t, strength) => t.Foreground = White(strength), (b, on) => b.Background = on ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent, b => b.Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)))) { Menu = a => Menu(a, null) };
        _find.View.Visibility = Visibility.Collapsed; _find.Changed += () => { _page = 0; Filter(); };
        var hint = new TextBlock { Text = L.T("Search"), FontSize = 15, Foreground = White(0.65), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 28, 0, 0) };
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var panel = new DockPanel { Margin = new Thickness(60, 0, 60, 40) }; var head = new Grid { Children = { _search, hint } };
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_dots, Dock.Bottom);
        DockPanel.SetDock(_next, Dock.Top); panel.Children.Add(head); panel.Children.Add(_next); panel.Children.Add(_dots); panel.Children.Add(new Grid { Children = { _grid, _find.View } });
        _root.Children.Add(panel); var top = new Canvas { IsHitTestVisible = false }; top.Children.Add(_ghost); _root.Children.Add(top); Panel.SetZIndex(top, 10);
        Content = _root;
        var h = Ui.Handle(this); Native.MakeOverlay(h, false);
        Ui.Put(h, mon.Bounds.Left, mon.Bounds.Top, mon.Bounds.Width, mon.Bounds.Height, 0);
        System.Windows.Interop.HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool done) => { if (m == 0x20E) { done = true; Scroll(-(short)((long)w >> 16)); } return IntPtr.Zero; }); // sideways swipe on a touchpad
        Loaded += (_, _) => { Native.TakeKeyboard(h); Activate(); _search.Focus(); if (app.Settings.Suggested || app.Closed != null) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => _find.Suggest(_next, mon.Bounds.Width / mon.Scale - 120)); };
        Deactivated += (_, _) => { if (!_find.Busy) Finish(); };
        MouseLeftButtonUp += (_, _) => { if (!_dragging && _press == null) { if (_overlay != null) CloseFolder(); else Finish(); } };
        Filter(); if (Looks.Lively(app.Settings) && _grid.Visibility == Visibility.Visible) { foreach (UIElement t in _grid.Children) t.Opacity = 0; _dots.Opacity = 0; ContentRendered += Wave; }
    }

    // ---- the wave (Settings.Lively) --------------------------------------------------------------------------
    // The icons come up from the middle of the screen outwards. It begins when the first picture of the window is really there, and leaves nothing behind.
    /// <summary>Tiles whose icon is still being read, which happens the first time: each starts when it has come, or its name would come up alone.</summary>
    private Dictionary<Image, Action>? _late;
    private void Wave(object? sender, EventArgs e)
    {
        ContentRendered -= Wave; if (_closing) return; double length = Motion.Length; var clock = System.Diagnostics.Stopwatch.StartNew(); var tiles = _grid.Children.Cast<FrameworkElement>().ToList(); int rows = (tiles.Count + Cols - 1) / Cols; _late = new(); _dots.Opacity = 1;
        for (int i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i]; double x = i % Cols - (Cols - 1) / 2.0, y = i / Cols - (rows - 1) / 2.0, due = Math.Sqrt(x * x + y * y) * 0.035 * length; void Go() => Rise(t, Math.Max(0, due - clock.Elapsed.TotalSeconds), length);
            if (t is Border { Tag: AppEntry } && Picture(t) is { Source: null } im) _late[im] = Go; else Go();
        }
        if (_late.Count == 0) { _late = null; return; } var most = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(0.6) }; most.Tick += (_, _) => { most.Stop(); var rest = _late; _late = null; if (rest != null && !_closing) foreach (var go in rest.Values) go(); }; most.Start(); // a drive that is asleep holds up nobody
    }
    private static Image? Picture(DependencyObject o) { if (o is Image im) return im; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) if (Picture(VisualTreeHelper.GetChild(o, i)) is { } found) return found; return null; }
    private static void Rise(FrameworkElement t, double wait, double length)
    {
        var size = new ScaleTransform(1, 1); var move = new TranslateTransform(); t.RenderTransformOrigin = new Point(0.5, 0.5); t.RenderTransform = new TransformGroup { Children = { size, move } }; t.Opacity = 1; var soft = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 };
        AnimationTimeline To(double from, double to, double lasts, bool swings = true) { var a = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop }; a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.Zero)); a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, TimeSpan.FromSeconds(wait))); a.KeyFrames.Add(new EasingDoubleKeyFrame(to, TimeSpan.FromSeconds(wait + lasts * length), swings ? soft : null)); return a.Paced(); }
        size.BeginAnimation(ScaleTransform.ScaleXProperty, To(0.8, 1, 0.34)); size.BeginAnimation(ScaleTransform.ScaleYProperty, To(0.8, 1, 0.34)); t.BeginAnimation(OpacityProperty, To(0, 1, 0.12, false));
        var last = To(22, 0, 0.34); last.Completed += (_, _) => t.RenderTransform = Transform.Identity; move.BeginAnimation(TranslateTransform.YProperty, last);
    }

    /// <summary>A half-transparent colour costs nothing, while Opacity makes Windows draw on an extra surface first.</summary>
    private static Brush White(double strength) => new SolidColorBrush(Color.FromArgb((byte)(strength * 255), 255, 255, 255));
    private static readonly Color Tint = Color.FromArgb(0x78, 0x10, 0x12, 0x18); private static ImageSource? _wall; private static string _wallOf = "";
    private static (string Of, int Wide, int High, byte[] Bits)? _small; private static readonly object _one = new();
    /// <summary>The wallpaper, 40 pixels wide. Windows has to read the whole picture for it, so it is kept (4 KB). Null for a desktop without one. From any thread.</summary>
    internal static (string Of, int Wide, int High, byte[] Bits)? Small()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"); if (k?.GetValue("WallPaper") is not string f || !File.Exists(f)) return null;
        string of = f + "|" + File.GetLastWriteTimeUtc(f).Ticks;
        lock (_one)
        {
            if (_small?.Of == of) return _small;
            using var file = File.OpenRead(f); var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 40; b.StreamSource = file; b.EndInit();
            var plain = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0); int w = plain.PixelWidth, h = plain.PixelHeight; var bits = new byte[w * h * 4]; plain.CopyPixels(bits, w * 4, 0); _small = (of, w, h, bits); return _small;
        }
    }
    /// <summary>A tiny decode of the wallpaper, darkened and stretched: looks blurred and costs a few KB. It is kept, because Windows has to read the whole picture for it.</summary>
    internal static ImageSource? Wallpaper()
    {
        try
        {
            if (Small() is not { } p) return null; if (p.Of == _wallOf) return _wall; var bits = (byte[])p.Bits.Clone(); int w = p.Wide, h = p.High;
            for (int i = 0; i < bits.Length; i += 4) { bits[i] = Mix(bits[i], Tint.B); bits[i + 1] = Mix(bits[i + 1], Tint.G); bits[i + 2] = Mix(bits[i + 2], Tint.R); }
            static byte Mix(byte under, byte over) => (byte)((under * (255 - Tint.A) + over * Tint.A) / 255);
            _wall = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, bits, w * 4); _wall.Freeze(); _wallOf = p.Of; return _wall;
        }
        catch (Exception e) when (Board.Odd(e)) { return null; }
    }

    public bool Leaving => _closing;
    public async void Finish()
    {
        if (_closing) return; _closing = true; _find.End(); if (_overlay != null) _app.Settings.Save(); // a folder may just have been renamed
        // The graphics driver keeps the full-screen drawing surface (20 MB and more) until the window has been drawn a few times at another size, for as long as Pier runs if it never is.
        // So it stays for those frames as a single pixel. The window used before gets the keyboard back at once, because commands chosen here act on it. Hiding wouldn't do, because a hidden window isn't drawn.
        var h = Ui.Handle(this); Content = null; Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 1, 1, 0x16);
        if (Native.GetForegroundWindow() == h && Native.IsWindowVisible(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before); // with nothing to go back to, Windows chooses when it closes
        await Ui.Drain(this);
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; _find.End(); DropLater(); base.OnClosing(e); } // losing focus while closing must not close twice

    // ---- grid ----------------------------------------------------------------------------------------------

    /// <summary>Apps have come or gone since it was opened.</summary>
    internal void Renew() { if (!_closing && _press == null && !_dragging) Filter(); }
    private void Filter()
    {
        var folders = _app.Settings.Folders; bool searching = _find.Searching;
        _find.View.Visibility = searching ? Visibility.Visible : Visibility.Collapsed; _grid.Visibility = _dots.Visibility = _next.Visibility = searching ? Visibility.Collapsed : Visibility.Visible; if (searching) return;
        {
            var filed = folders.SelectMany(f => f.Apps).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _items = folders.Cast<object>().Concat(Catalog.Apps.Where(a => !filed.Contains(a.Id) && !_app.Settings.LaunchpadHidden.Contains(a.Id))).ToList();
        }
        Draw();
    }

    private readonly StackPanel _next = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), MinHeight = 0 };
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
            pic = new Border { Width = IconDip, Height = IconDip, CornerRadius = Looks.R(16), Background = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)), Child = mini };
        }
        else { var a = (AppEntry)item; name = a.Name; var im = new Image { Width = IconDip, Height = IconDip }; Load(im, a, IconDip); pic = im; }
        var label = new TextBlock { Text = name, Foreground = Brushes.White, FontSize = 12.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 120, Margin = new Thickness(0, 7, 0, 0) };
        var t = new Border { Tag = item, Background = selected ? new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) : Brushes.Transparent, CornerRadius = Looks.R(12), Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new StackPanel { Children = { pic, label } } };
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
            else _find.Run((AppEntry)item);
        };
        t.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(item, inside); };
        return t;
    }

    private async void Load(Image im, AppEntry a, double dip) { var s = await Icons.GetAsync(a.ShellPath, a.Name, (int)Math.Ceiling(dip * _mon.Scale)); if (_closing) return; im.Source = s; if (_late?.Remove(im, out var go) == true) go(); if (s != null && dip == IconDip && _kept.Count < 80) _kept.Add(s); }
    // The icons of the grid (about 3 MB a page) stay for a while after closing (in "Performance" for good), because loading them is most of the work of opening Launchpad.
    private static readonly HashSet<ImageSource> _kept = new(); private static System.Windows.Threading.DispatcherTimer? _drop;
    internal static void DropLater()
    {
        if (_drop == null) { _drop = new(); _drop.Tick += (_, _) => { _drop.Stop(); _kept.Clear(); App.Tidy(); }; }
        _drop.Stop(); if (Motion.Fine) return; _drop.Interval = TimeSpan.FromMinutes(Motion.Simple ? 1 : 10); _drop.Start();
    }
    /// <summary>Lets the user give something a short name. Each short name belongs to one thing only; an empty one removes it.</summary>
    internal static void AskShortName(App app, string key, string name, Action? done) => new NameWindow("Short name", name, app.Settings.Aliases.GetValueOrDefault(key, ""), "Type this in Launchpad to get it first. Leave it empty to remove it.", n =>
    {
        var all = app.Settings.Aliases; foreach (var k in all.Where(a => a.Value.Equals(n, StringComparison.CurrentCultureIgnoreCase)).Select(a => a.Key).ToList()) all.Remove(k);
        if (n.Length == 0) all.Remove(key); else all[key] = n; app.Settings.Save(); done?.Invoke(); return true;
    }).Show();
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
        var m = _find.Open();
        if (item is AppEntry a)
        {
            _find.Fill(m, a);
            if (inside == null) m.Items.Add(Ui.Item("Hide from Launchpad (search still finds it)", () => { _app.Settings.LaunchpadHidden.Add(a.Id); _app.Settings.Save(); Filter(); }));
            if (inside != null) m.Items.Add(Ui.Item("Remove from folder", () => { inside.Apps.Remove(a.Id); if (inside.Apps.Count == 0) { _app.Settings.Folders.Remove(inside); CloseFolder(); } else OpenFolder(inside); _app.Settings.Save(); Filter(); }));
        }
        else if (item is AppFolder f) { m.Items.Add(Ui.Item("Open", () => OpenFolder(f))); m.Items.Add(Ui.Item("Ungroup", () => { _app.Settings.Folders.Remove(f); _app.Settings.Save(); Filter(); })); }
        m.IsOpen = true;
    }

    // ---- folders -------------------------------------------------------------------------------------------

    private Border? _hid; private AppFolder? _opened; private Rectangle? _shade; // the icon that a folder came out of, which isn't drawn meanwhile, and what darkens the rest
    private void OpenFolder(AppFolder f)
    {
        var icon = _overlay == null && Looks.Lively(_app.Settings) ? IconOf(f) : null; CloseFolder(false);
        var name = new TextBox { Text = f.Name, FontSize = 20, Foreground = Brushes.White, CaretBrush = Brushes.White, Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
        name.TextChanged += (_, _) => f.Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : "Folder";
        var wrap = new WrapPanel { Width = 5 * 140 }; foreach (var id in f.Apps) if (Catalog.Find(id) is { } a) { var t = Tile(a, false, f); t.Width = 136; t.Margin = new Thickness(2, 6, 2, 6); wrap.Children.Add(t); }
        bool fits = (wrap.Children.Count + 4) / 5 * (IconDip + 54) <= 460; if (icon != null && fits) wrap.MaxHeight = 460; // a scroll box would cut off icons on their way
        var box = new StackPanel { Children = { name, icon != null && fits ? wrap : new ScrollViewer { MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = wrap } } };
        _overlay = new Border { Child = box, Padding = new Thickness(24), CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Looks.On ? Looks.Night("Panel", Looks.High(_app.Settings)) : Color.FromArgb(0xF0, 0x3A, 0x40, 0x4C)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _overlay.MouseLeftButtonUp += (_, e) => e.Handled = true;
        if (Looks.On) { _overlay.BorderThickness = new Thickness(1); _overlay.BorderBrush = new SolidColorBrush(Looks.Night("DockEdge", Looks.High(_app.Settings))); if (!Motion.Simple) _root.Children.Add(_shade = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(Dim, 0, 0, 0)), IsHitTestVisible = false }); }
        _root.Children.Add(_overlay); _opened = f; if (icon != null) Unfold(icon, _overlay, wrap, name);
    }
    private void CloseFolder(bool folds = true)
    {
        if (_overlay is not { } over) return; _overlay = null; var f = _opened; _opened = null; var shade = _shade; _shade = null; _hid = null; _app.Settings.Save(); Filter(); _search.Focus();
        if (folds && f != null && Looks.Lively(_app.Settings) && IconOf(f) is { } icon) Fold(icon, over, shade); else { _root.Children.Remove(over); _root.Children.Remove(shade); }
    }

    // ---- a folder comes out of its icon and goes back into it (Settings.Lively) ------------------------------
    // The graphics card draws this window, and only what is written here moves: the ground, the first icons and the darkening.
    private const byte Dim = 0x66; private const double Opens = 0.32, Shuts = 0.22;
    private Border? IconOf(AppFolder f) { if (_grid.Visibility == Visibility.Visible) foreach (var t in _grid.Children) if (t is Border { Child: StackPanel { Children.Count: > 0 } s } b && b.Tag == f) return s.Children[0] as Border; return null; }
    private Rect Where(FrameworkElement e) => e.TransformToAncestor(_root).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
    /// <summary>The places of the small icons in the folder's icon, whether they have been read already or not.</summary>
    private List<(Rect At, Image Of)> Minis(Border icon) { var l = new List<(Rect, Image)>(); if (icon.Child is UniformGrid g) foreach (Image im in g.Children) { var r = LayoutInformation.GetLayoutSlot(im); r.Inflate(-1.5, -1.5); l.Add((g.TransformToAncestor(_root).TransformBounds(r), im)); } return l; }
    private static DoubleAnimation Go(double from, double to, double lasts, IEasingFunction? ease = null, double wait = 0) => new DoubleAnimation(from, to, TimeSpan.FromSeconds(lasts)) { EasingFunction = ease, BeginTime = TimeSpan.FromSeconds(wait), FillBehavior = FillBehavior.Stop }.Paced();
    /// <summary>The ground on its way. The box itself is see-through meanwhile.</summary>
    private System.Windows.Shapes.Path Ground(Border over, Rect from, Rect to, double round, double rounder, double lasts, IEasingFunction ease, Action done)
    {
        var shape = new RectangleGeometry(to, rounder, rounder); var ground = new System.Windows.Shapes.Path { Data = shape, Fill = over.Background, Stroke = over.BorderBrush, StrokeThickness = 1, IsHitTestVisible = false }; _root.Children.Insert(_root.Children.IndexOf(over), ground);
        var way = new RectAnimation(from, to, TimeSpan.FromSeconds(lasts)) { EasingFunction = ease }.Paced(); way.Completed += (_, _) => { _root.Children.Remove(ground); done(); }; shape.BeginAnimation(RectangleGeometry.RectProperty, way); foreach (var p in new[] { RectangleGeometry.RadiusXProperty, RectangleGeometry.RadiusYProperty }) shape.BeginAnimation(p, Go(round, rounder, lasts)); return ground;
    }
    /// <summary>The icons between their places in the small picture and those in the box.</summary>
    private void Fly(Border icon, WrapPanel wrap, bool opens, double lasts, IEasingFunction ease)
    {
        var small = Minis(icon); for (int i = 0; i < wrap.Children.Count; i++)
        {
            if (wrap.Children[i] is not Border { Child: StackPanel { Children: var parts } } tile || parts[0] is not Image im) continue; if (i >= small.Count) { tile.BeginAnimation(OpacityProperty, Hold(opens ? Go(0, 1, 0.14, null, opens ? 0.12 : 0) : Go(1, 0, 0.08), !opens)); continue; }
            var (at, of) = small[i]; if (!opens) of.Source ??= im.Source; im.RenderTransform = Transform.Identity; var slot = LayoutInformation.GetLayoutSlot(im); /* one whose picture hasn't been read yet has no size */ var own = new Rect(VisualTreeHelper.GetParent(im) is UIElement holds ? holds.TranslatePoint(new Point(slot.X + (slot.Width - IconDip) / 2, slot.Y), _root) : default, new Size(IconDip, IconDip)); double size = at.Width / own.Width; var s = new ScaleTransform(1, 1); var m = new TranslateTransform(); im.RenderTransform = new TransformGroup { Children = { s, m } };
            DoubleAnimation Way(double far, double near) => Hold(Go(opens ? far : near, opens ? near : far, lasts, ease), !opens); var last = Way(at.X - own.X, 0); if (opens) last.Completed += (_, _) => im.RenderTransform = Transform.Identity;
            s.BeginAnimation(ScaleTransform.ScaleXProperty, Way(size, 1)); s.BeginAnimation(ScaleTransform.ScaleYProperty, Way(size, 1)); m.BeginAnimation(TranslateTransform.YProperty, Way(at.Y - own.Y, 0)); m.BeginAnimation(TranslateTransform.XProperty, last);
            parts[1].BeginAnimation(OpacityProperty, Hold(opens ? Late(0.14, 0.14) : Go(1, 0, 0.07), !opens));
        }
        static DoubleAnimation Hold(DoubleAnimation a, bool on) { if (on) a.FillBehavior = FillBehavior.HoldEnd; return a; }
    }
    /// <summary>Appears after a while, and isn't there until then.</summary>
    private static DoubleAnimation Late(double wait, double lasts) => Go(-wait / lasts, 1, wait + lasts);
    private void Unfold(Border icon, Border over, WrapPanel wrap, FrameworkElement name)
    {
        var small = Minis(icon); for (int i = 0; i < Math.Min(small.Count, wrap.Children.Count); i++) if (Picture(wrap.Children[i]) is { } im) im.Source ??= small[i].Of.Source; /* the small one until the other has been read */ _root.UpdateLayout(); var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }; var (fill, edge) = (over.Background, over.BorderBrush); _hid = icon; Rect from = Where(icon), to = Where(over);
        Ground(over, from, to, 16, 26, Opens, ease, () => { if (_closing) return; over.Background = fill; over.BorderBrush = edge; }); over.Background = over.BorderBrush = Brushes.Transparent; Fly(icon, wrap, true, Opens, ease); icon.Opacity = 0; name.BeginAnimation(OpacityProperty, Late(0.14, 0.14)); Darken(_shade, 0, Dim, 0.2);
    }
    /// <summary>By its colour: fading it as a whole took a surface as large as the screen, 21 MB that the graphics driver kept in Performance (measured).</summary>
    private static void Darken(Rectangle? shade, byte from, byte to, double lasts) => (shade?.Fill as SolidColorBrush)?.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(from, 0, 0, 0), Color.FromArgb(to, 0, 0, 0), TimeSpan.FromSeconds(lasts)).Paced());
    private void Fold(Border icon, Border over, Rectangle? shade)
    {
        over.IsHitTestVisible = false; _root.UpdateLayout(); foreach (var old in _root.Children.OfType<System.Windows.Shapes.Path>().ToList()) _root.Children.Remove(old); var ease = new CubicEase { EasingMode = EasingMode.EaseInOut }; var high = Looks.High(_app.Settings); over.Background = new SolidColorBrush(Looks.Night("Panel", high)); over.BorderBrush = new SolidColorBrush(Looks.Night("DockEdge", high));
        Ground(over, Where(over), Where(icon), 26, 16, Shuts, ease, () => { _root.Children.Remove(over); _root.Children.Remove(shade); if (_hid != icon) icon.Opacity = 1; }); over.Background = over.BorderBrush = Brushes.Transparent; icon.Opacity = 0;
        if (over.Child is StackPanel { Children: var parts }) { var gone = Go(1, 0, 0.07); gone.FillBehavior = FillBehavior.HoldEnd; if (parts[1] is WrapPanel w) Fly(icon, w, false, Shuts, ease); else parts[1].BeginAnimation(OpacityProperty, gone); parts[0].BeginAnimation(OpacityProperty, gone); }
        Darken(shade, Dim, 0, Shuts);
    }

    // ---- keyboard and wheel (only while this window is open and focused) ------------------------------------

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: if (_find.Press(Key.Escape)) break; if (_overlay != null) CloseFolder(); else if (_search.Text.Length > 0) _search.Text = ""; else Finish(); break;
            case Key.PageDown or Key.PageUp when _find.Count == 0: Turn(e.Key == Key.PageDown ? 1 : -1); break;
            default: if (_overlay == null && _find.Press(e.Key)) break; base.OnPreviewKeyDown(e); return;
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
        if (_overlay != null || _find.Count > 0) return; long now = Environment.TickCount64; if (now - _wheelAt > 180) { _wheel = 0; _turned = false; } _wheelAt = now;
        bool notch = delta % 120 == 0; _wheel += delta; if (Math.Abs(_wheel) < 120 || (_turned && !notch)) return; int by = _wheel < 0 ? 1 : -1; _wheel = 0; _turned = true; Turn(by);
    }
    private void Turn(int by)
    {
        int to = Math.Clamp(_page + by, 0, Pages - 1); double from = _slide.X, wide = Math.Max(400, _grid.ActualWidth); if (to != _page) { by = to - _page; _page = to; Draw(); from += Math.Sign(by) * wide * 0.55; }
        Slide(from);
    }
    private void Slide(double from)
    {
        var ease = new System.Windows.Media.Animation.CubicEase(); var time = TimeSpan.FromMilliseconds(260); _slide.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, time) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }.Paced()); _slide.X = 0;
        if (Math.Abs(from) > 200) _grid.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.2, 1, time) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }.Paced());
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _swiping = false; _finger = Ui.ByTouch(e); _from = _overlay == null && _find.Count == 0 && Pages > 1 && !_search.IsMouseOver && (_finger || TargetAt(e.GetPosition(_root)) == null) ? e.GetPosition(_root) : null; base.OnPreviewMouseLeftButtonDown(e);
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
