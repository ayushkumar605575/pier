using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The dock. It floats over windows unless told otherwise. Icons are moved with render transforms (no layout
/// passes), and the per-frame callback is attached only while something is actually moving.
/// Positions are kept as "along" the dock and "depth" from the screen edge, so one layout serves all three edges.
/// </summary>
public sealed partial class DockWindow : Window
{
    private enum Kind { Launchpad, App, Separator, Window, Trash }
    private sealed class Slot
    {
        public Kind Kind; public AppEntry? App; public bool Pinned; public string Label = ""; public double Zoom = 1;
        public FrameworkElement Visual = null!; public bool Split /* the gap between two pills */, Used; public double Down /* 1: held down */; public Win? Win /* a minimized window, shown as a picture */, One /* the window this app icon stands for, if there is one icon for each */; public FrameworkElement? Dot; public Ellipse? Badge; public readonly TranslateTransform BadgeMove = new(); public Image? Image, Mirror; public MarkView? Mark; public DockStop? Stop;
        public readonly ScaleTransform Scale = new(), MirrorScale = new(); public readonly TranslateTransform Move = new(), DotMove = new(), MirrorMove = new();
        public double RestX, RestW, X, W, S = 1; public long BounceAt;
        /// <summary>How much of its place it has: it grows when it is new and shrinks when it goes. And how far it still is from where it belongs.</summary>
        public Spring Room = new() { At = 1, To = 1 }, Slip; public double Full; public bool Going; public Look? Art; public Spring DotLong = new() { At = 4, To = 4 };
    }

    private const double DotRoom = 8, Apart = 10; private readonly bool _soft; private double Pad => _soft ? 10 : 8; private double Round => _soft ? 24 : 18;
    private const string Trash = "::{645FF040-5081-101B-9F08-00AA002F954E}"; // Recycle Bin
    private readonly App _app; private Native.MonitorInfo _mon; private readonly AppBar _bar; private readonly IntPtr _hwnd;
    private readonly Canvas _stage = new(), _mirrors = new() { IsHitTestVisible = false }; private readonly RectangleGeometry _mirrorClip = new(); private readonly TranslateTransform _slide = new();
    private readonly List<Pill> _pills = new(); /* one, or in the look "Soft" one for each part of the dock */ private readonly Border _tip; private readonly TextBlock _tipText; private readonly Rectangle _strip;
    private readonly DispatcherTimer _hoverTimer, _hideTimer;
    private List<Slot> _slots = new(), _row = new() /* the same, and those that are on their way out */; private bool _flows; private double _roomy; private int _parts;
    private double _size, _mag, _gap, _edgeGap, _width, _depth, _margin, _unit, _amount, _mouse = double.NaN;
    private string _edge = "", _look = ""; private int _day;
    private Pacer? _pacer; private bool _ticking, _hidden, _over, _menuOpen, _saver, _forced; private long _last; private readonly Glass? _glass;
    private Slot? _hover, _press, _drag; private Point _pressAt;

    private bool Side => _edge != "bottom";
    private bool Hides => _app.Settings.DockMode is "autohide" or "smart" or "desktop";
    private bool Yields => _app.Settings.HideMaximized && _app.Settings.DockMode != "reserve"; private bool Yielding => Yields && _app.Fills(_mon.Handle);
    private DockShots? _shots; private HashSet<string> _alerts => _app.Alerts; private readonly DispatcherTimer _showTimer = new(); private int _atX, _atY;

    internal DockWindow(App app, Native.MonitorInfo mon)
    {
        _app = app; _mon = mon; _soft = Looks.On; _edge = app.Settings.DockEdge is "left" or "right" ? app.Settings.DockEdge : "bottom";
        Title = "Pier Dock"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true; AllowDrop = true;
        _tipText = Ui.Label("", 12.5);
        _tip = new Border { Child = _tipText, Padding = _soft ? new Thickness(13, 6, 13, 7) : new Thickness(10, 4, 10, 5), BorderThickness = new Thickness(_soft ? 1 : 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false }.Themed(Border.BackgroundProperty, "Panel").Themed(Border.CornerRadiusProperty, "R7").Themed(Border.BorderBrushProperty, "Line");
        _strip = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Visibility = Hides || Yields ? Visibility.Visible : Visibility.Collapsed }; // catches the pointer at the screen edge
        _strip.HorizontalAlignment = _edge switch { "left" => HorizontalAlignment.Left, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        _strip.VerticalAlignment = Side ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        _mirrors.Clip = _mirrorClip; _stage.RenderTransform = _slide;
        Content = new Grid { Children = { _stage, _strip } };
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd); StartArt(); if (_app.Settings.IdleFade) { if (_art != null) _art.Root.Opacity = 0.45f; else _stage.Opacity = 0.45; } _bar = new AppBar(_hwnd, _mon.Device);
        HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(app.Settings.PreviewDelay) };
        _hoverTimer.Tick += (_, _) => { _hoverTimer.Stop(); ShowPreview(); };
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); if (WantsHidden) Slide(true); };
        _showTimer.Tick += (_, _) => { _showTimer.Stop(); if (_over && _hidden) Slide(false); };
        if (Glass.For(app.Settings)) _glass = Glass.TryCreate(_hwnd);
        _holdTimer.Tick += (_, _) => { _holdTimer.Stop(); if (_hold?.Win is { } one) _app.Lift(one); else if (_hold?.App is { } a && Reach(_hold) is { Count: > 0 } wins) _app.Lift(wins.FirstOrDefault(w => !w.Minimized) ?? wins[0]); };
        _app.Status.Minute += CheckTime;
        Rebuild(); Place();
    }

    // A mouse can move many times between two frames, and WPF works through every single message. While the dock is drawn anyway, only the last place before a frame counts.
    private double _passed = double.NaN;
    private bool Passes(IntPtr w, IntPtr l)
    {
        if (!_ticking || !_over || _keys || w != IntPtr.Zero /* a button or key is held */ || _press != null || _drag != null) return false;
        long at = (long)l; if (!Inside(new Point((short)at / _mon.Scale, (short)(at >> 16) / _mon.Scale))) return false; _passed = (Side ? (short)(at >> 16) : (short)at) / _mon.Scale; _due = true; return true;
    }
    private void Follow() { if (double.IsNaN(_passed)) return; double at = _passed; _passed = double.NaN; if (!_over || _keys || _drag != null) return; _mouse = at; SetHover(At(at)); }
    private IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == AppBar.Message)
        {
            if ((int)w == 1) Dispatcher.BeginInvoke(Place);
            else if ((int)w == 2) SetVisible(l == IntPtr.Zero);
        }
        else if (msg == 0x200) handled = Passes(w, l);
        else if (msg is 0x201 or 0x202 or 0x207 or 0x208 or 0x20A) { _ctrl = ((long)w & 8) != 0; _shift = ((long)w & 4) != 0; } // a click or the wheel; the message itself tells, because the dock doesn't have the keyboard then
        return IntPtr.Zero;
    }

    public void SetVisible(bool on) { if (on && !IsVisible && !_forced) { Show(); Place(); _shots?.Show(!_hidden); UpdateMarks(); CheckTime(); } else if (!on && IsVisible) { LeaveKeys(false); _app.Preview.Dismiss(); Hide(); _glass?.Show(false); _shots?.Show(false); } }
    public void ToggleByUser() { _forced = IsVisible; SetVisible(!_forced); }
    internal IntPtr Monitor => _mon.Handle;

    // ---- content -------------------------------------------------------------------------------------------

    /// <summary>Rebuilds the row, reusing the visuals of icons that are still there.</summary>
    public void Rebuild()
    {
        if (_drag != null) return;
        var s = _app.Settings; string look = $"{s.IconSize} {(Plain ? 1 : s.Magnify)} {Mirrors}"; bool fresh = look != _look;
        _look = look; _size = s.IconSize; _mag = Plain ? 1 : s.Magnify; _gap = s.Spacing; _edgeGap = s.EdgeGap;
        var had = _row; bool lively = !fresh && _slots.Count > 0 && IsVisible && !_hidden && Looks.Lively(s); var before = fresh ? new() : _row; if (fresh) _roomy = 0; if (!lively) Settle(); int split = 0;
        var old = before.Where(x => x.App != null).ToList(); var small = Small(); var each = Each(small);
        var list = new List<Slot>(); if (s.Launchpad) list.Add(_slots.Find(x => !fresh && x.Kind == Kind.Launchpad) ?? Make(Kind.Launchpad, null)); if (_soft) Divide();
        foreach (var id in s.Pins) if (Catalog.Find(id) is { } a) Put(a, true);
        var extra = Extra().ToList();
        if (extra.Count > 0) { if (!_soft) Divide(); else if (list.Count > 0 && !list[^1].Split) list.Add(before.Find(x => x.Kind == Kind.Separator && !x.Split && x.App == null) ?? Make(Kind.Separator, null)); foreach (var a in extra) Put(a, false); }
        Divide();
        foreach (var w in small) { var x = before.Find(o => o.Win?.Handle == w.Handle) ?? Make(Kind.Window, null); x.Win = w; x.Label = w.Title; list.Add(x); }
        if (small.Count > 0) { _shots ??= new DockShots(_hwnd, _mon); _shots.Keep(small.Select(w => w.Handle)); _shots.Show(IsVisible && !_hidden); } else { _shots?.Dispose(); _shots = null; }
        list.Add(!fresh && _slots.Count > 0 ? _slots[^1] : Make(Kind.Trash, null));
        void Divide() { if (list.Count > 0 && !list[^1].Split) list.Add((_soft ? before.Where(x => x.Split).ElementAtOrDefault(split++) : null) ?? Make(Kind.Separator, null, _soft)); }
        void Put(AppEntry a, bool pinned) { var own = each.Where(w => w.App == a).ToList(); if (own.Count == 0) list.Add(Take(a, pinned, null)); else foreach (var w in own) list.Add(Take(a, pinned, w)); }
        Slot Take(AppEntry a, bool pinned, Win? one)
        {
            var x = old.Find(o => o.App!.Id == a.Id && o.One?.Handle == one?.Handle) ?? old.Find(o => o.App!.Id == a.Id && !each.Exists(w => w.Handle == o.One?.Handle)); if (x != null) old.Remove(x); else x = Make(a.Id.StartsWith("sep:") ? Kind.Separator : Kind.App, a);
            if (x.Label == x.App?.Name) x.Label = a.Name; x.App = a; /* its name or program may have changed */ x.Pinned = pinned; x.One = one; return x;
        }

        var was = _chosen; int at = was == null ? 0 : Stops().IndexOf(was); _slots = list; _row = lively ? Flow(before, list) : new(list); _press = null; SetHover(null);
        _stage.Children.Clear(); _mirrors.Children.Clear(); _parts = 1 + _slots.Count(x => x.Split); if (_art != null) Compose(had); else Draw();
        Arrange(); UpdateDots();
        if (IsVisible) Place(); if (_flows) Wake(); if (_keys) ChooseAgain(was, at);
        void Draw()
        {
            while (_pills.Count < _parts) _pills.Add(new Pill(Round).Themed(Pill.FillProperty, "DockFill").Themed(Pill.EdgeProperty, "DockEdge")); _pills.RemoveRange(_parts, _pills.Count - _parts); _glass?.Panes(_parts);
            foreach (var p in _pills) _stage.Children.Add(p); if (_soft && !Plain) _stage.Children.Add(_glow ??= new Pill(20) { IsHitTestVisible = false, Opacity = 0 }.Themed(Pill.FillProperty, "Hover").Themed(Pill.EdgeProperty, "Line")); _stage.Children.Add(_mirrors);
            foreach (var x in _row) { if (x.Mirror != null) _mirrors.Children.Add(x.Mirror); _stage.Children.Add(x.Visual); if (x.Going) continue; if (x.Mark != null) _stage.Children.Add(x.Mark); if (x.Dot != null) _stage.Children.Add(x.Dot); if (x.Badge != null) _stage.Children.Add(x.Badge); if (x.Stop != null) _stage.Children.Add(x.Stop); }
            _stage.Children.Add(_tip);
        }
    }

    // ---- making room (Settings.Lively) ------------------------------------------------------------------------

    /// <summary>What is new begins without any room, and what is gone keeps its place in the row until it has shrunk away.</summary>
    private List<Slot> Flow(List<Slot> before, List<Slot> now)
    {
        var row = new List<Slot>(now); foreach (var x in now) { if (!before.Contains(x) && !x.Split) x.Room.At = 0; if (x.Going || x.Room.At < 1) { x.Going = false; x.Room.To = 1; _flows = true; } }
        for (int i = 0; i < before.Count; i++)
        {
            var x = before[i]; if (x.Split || x.Room.At < 0.02 || row.Contains(x)) continue; int at = -1; for (int n = i - 1; n >= 0 && at < 0; n--) at = row.IndexOf(before[n]);
            x.Going = _flows = true; x.Room.To = 0; x.BounceAt = 0; row.Insert(at + 1, x);
        }
        return row;
    }
    /// <summary>One step of all of them. True while one is on its way.</summary>
    private bool Flow(double dt)
    {
        if (!_flows) return false; bool rests = true; foreach (var x in _row) { rests &= x.Room.Step(dt, x.Going ? 1 : 0.74, 0.004, x.Going ? 20 : 17); rests &= x.Slip.Step(dt, 1, 0.3, 20); }
        if (!rests) return true; bool any = _row.Exists(x => x.Going); Settle(); if (any) { Arrange(); Place(); } return true;
    }
    /// <summary>All of them at their places, and what was going is gone.</summary>
    private void Settle()
    {
        _flows = false; foreach (var x in _row) { x.Room.To = 1; x.Room.Rest(); x.Slip.To = 0; x.Slip.Rest(); if (x.Going) { x.Going = false; _stage.Children.Remove(x.Visual); if (x.Mirror != null) _mirrors.Children.Remove(x.Mirror); x.Art?.Dispose(); x.Art = null; } } if (_row.Count != _slots.Count) _row = new(_slots);
    }

    /// <summary>Minimized windows to show as pictures. Stage Manager has its own place for them.</summary>
    private List<Win> Small() => !_app.Settings.MinimizedInDock || _app.StageOn(_mon.Handle) != null ? new() : _app.Tracker.Windows.Where(w => w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle).Take(8).ToList();

    /// <summary>Running apps that aren't pinned.</summary>
    private IEnumerable<AppEntry> Extra() => !_app.Settings.ShowRunning ? Enumerable.Empty<AppEntry>()
        : (_app.Settings.DockEach && Small() is { Count: > 0 } small ? Mine().Where(w => !small.Contains(w)) : Mine()).Concat(_app.Tracker.Lost).Select(w => w.App).Distinct().Where(a => !_app.Settings.Pins.Contains(a.Id) && !_app.Settings.HiddenApps.Contains(a.Id));

    /// <summary>The windows this dock is about: all, or only those of its screen. Those on a screen without a dock are shown by the main one.</summary>
    private IEnumerable<Win> Mine() => _app.DocksApart ? _app.Tracker.Windows.Where(Here) : _app.Tracker.Windows;
    private bool Here(Win w) => _app.ScreenOf(w.Handle) is var at && (at == _mon.Handle || _mon.Primary && !_app.DockOn(at));
    /// <summary>The windows with an icon of their own. One that is shown as a picture needs none.</summary>
    private List<Win> Each(List<Win> small) => _app.Settings.DockEach ? Mine().Where(w => w.App.IsProgram && !small.Contains(w)).ToList() : new();
    /// <summary>The windows that an icon stands for.</summary>
    private List<Win> Of(Slot x) => x.One != null ? new() { x.One } : x.App == null ? new() : Mine().Where(w => w.App == x.App).ToList();
    /// <summary>The same, or those on the other screens if there is none here.</summary>
    private List<Win> Reach(Slot x) => Of(x) is { Count: > 0 } here ? here : _app.Tracker.Windows.Where(w => w.App == x.App).ToList();
    private string Caption(Slot x)
    {
        string name = x.One?.Title is { Length: > 0 } title ? title : x.Label; if (x.App is not { IsProgram: true } && x.Win == null) return name;
        return _app.Settings.HangNotices && Halted(x).Count > 0 ? name + "  ·  " + L.T("Not responding") : Asks(x) ? name + "  ·  " + L.T("A dialog is waiting") : Behind(x) ? name + "  ·  " + L.T("Runs without a window") : name;
    }
    /// <summary>It runs on without a window.</summary>
    private bool Behind(Slot x) => x.App != null && _app.Still?.Has(x.App.Id) == true;
    /// <summary>One of its dialogs waits behind other windows.</summary>
    private bool Asks(Slot x) { var all = _app.Tracker.Asking; return all.Count > 0 && Of(x).Any(w => all.Contains(w.Handle)); }
    /// <summary>The windows of it that don't answer, one for each program. Asked only when its name or its menu is about to be shown.</summary>
    private List<Win> Halted(Slot x) => Frozen.Of(x.Win != null ? new[] { x.Win } : x.One != null ? new[] { x.One } : Of(x).Concat(_app.Tracker.Lost.Where(w => w.App == x.App)));

    private bool Mirrors => _app.Settings.Reflection && !Motion.Simple;
    /// <summary>In "Efficient" the icon under the pointer lights up instead of growing. Then nothing is drawn while the pointer moves within an icon, and the window needs no room for large ones.</summary>
    private static bool Plain => Motion.Simple;
    private Border? _light;
    private void Light(Slot? x)
    {
        if (!Plain || x == null || _keys || _drag != null) { if (_light != null) _light.Visibility = Visibility.Collapsed; return; }
        if (_light == null) _light = new Border { IsHitTestVisible = false }.Themed(Border.BackgroundProperty, "Hover").Themed(Border.CornerRadiusProperty, "R10");
        if (_light.Parent == null) _stage.Children.Insert(_stage.Children.IndexOf(_mirrors) + 1, _light);
        double size = _unit + 6; var p = Map(x.X + _gap / 2 - 3, _edgeGap + Pad + DotRoom - 3, size); _light.Width = _light.Height = size; Canvas.SetLeft(_light, p.X); Canvas.SetTop(_light, p.Y); _light.Visibility = Visibility.Visible;
    }
    /// <summary>Drops loaded icons, after a theme or icon change.</summary>
    public void Reset() { if (_drag != null) { _drag = null; ReleaseMouseCapture(); } /* Rebuild does nothing during a drag, and the dock would stay empty */ _look = ""; _slots.Clear(); Rebuild(); }

    // ---- the look "Soft": a glow that glides to the icon under the pointer, icons that give way under a click, a longer mark under the app in use --------------
    private Pill? _glow; private Slot? _lit; private double _litFor, _glowAt, _glowSize, _glowOn;
    /// <summary>One step of it all. True while something is still on its way.</summary>
    private bool Shine(double dt)
    {
        bool moves = false; double near = 1 - Math.Exp(-dt / 0.045);
        foreach (var x in _slots) { double to = x == _press && _drag == null && Mouse.LeftButton == MouseButtonState.Pressed ? 1 : 0; if (x.Down == to) continue; x.Down += (to - x.Down) * near; if (Math.Abs(to - x.Down) < 0.02) x.Down = to; else moves = true; }
        if (_glow == null && _art?.Glow == null) return moves; var h = _keys || _drag != null ? null : _hover;
        if (h != _lit) { _lit = h; _litFor = 0; } _litFor += dt; bool waits = h != null && _art == null && !Motion.Fine && _litFor < 0.12; // drawing it costs a tenth of a core: without the graphics card it lights up where the pointer stays, and not on every icon on the way
        if (waits) { moves = true; _glowOn *= 0.5; if (_glowOn < 0.1) _glowOn = 0; return moves; } double on = h != null ? 1 : 0;
        if (h != null) { double at = h.X + h.W / 2, size = _unit * h.S; if (_glowOn == 0) { _glowAt = at; _glowSize = size; } _glowAt += (at - _glowAt) * near; _glowSize += (size - _glowSize) * near; if (Math.Abs(at - _glowAt) + Math.Abs(size - _glowSize) < 0.3) { _glowAt = at; _glowSize = size; } else moves = true; }
        _glowOn += (on - _glowOn) * near; if (Math.Abs(on - _glowOn) < 0.02) _glowOn = on; else moves = true; return moves;
    }
    private void PlaceGlow(double floor)
    {
        if (_art?.Glow is { } lit) { lit.V.Opacity = (float)_glowOn; if (_glowOn == 0) return; double wide = _glowSize + 10, k = _mon.Scale; var at = Map(_glowAt - wide / 2, floor - 5, wide); lit.Put(Math.Round(at.X * k), Math.Round(at.Y * k), Math.Round(wide * k), Math.Round(wide * k), (_glowSize * 0.2 + 7) * k); return; }
        if (_glow == null) return; if (_glow.Opacity != _glowOn) _glow.Opacity = _glowOn; if (_glowOn == 0) return;
        const double Out = 5; double size = _glowSize + 2 * Out; var p = Map(_glowAt - size / 2, floor - Out, size); _glow.Place(p.X, p.Y, size, size, _mon.Scale, _glowSize * 0.2 + Out + 2);
    }
    /// <summary>Another app is in use now.</summary>
    internal void Front()
    {
        if (!_soft) return; var used = _app.Tracker.ActiveApp?.Id; var h = _app.Tracker.Foreground;
        foreach (var x in _slots) if (x.Dot is Grid g)
        {
            bool on = x.Dot.Visibility == Visibility.Visible && x.App!.Id == used && (x.One == null || x.One.Handle == h); if (x.Used == on) continue; x.Used = on; if (x.Art != null) { Signs(x); continue; } var bar = (Rectangle)g.Children[0]; bar.SetResourceReference(Shape.FillProperty, on ? "Accent" : "Text");
            var along = Side ? HeightProperty : WidthProperty; double from = (double)bar.GetValue(along), to = on ? 16 : 4; bar.SetValue(along, to); bar.BeginAnimation(along, IsVisible && !_hidden && !Motion.Simple && !_saver ? new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200)) { EasingFunction = new CubicEase(), FillBehavior = FillBehavior.Stop }.Paced() : null);
        }
    }

    private Slot Make(Kind k, AppEntry? app, bool split = false)
    {
        IconEdit? edit = app != null ? _app.Settings.Icons.GetValueOrDefault(app.Id) : null;
        var x = new Slot { Kind = k, App = app, Split = split, Art = _art == null ? null : new Look(k, split, Mirrors && !Side, _mon.Scale), Zoom = Math.Clamp(edit?.Scale ?? 1, 0.4, 1.5), Label = k switch { Kind.Launchpad => "Launchpad", Kind.Trash => L.T("Recycle Bin"), _ => edit?.Name ?? app?.Name ?? "" } };
        if (split) x.Visual = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; // the pointer that passes over it is still in the dock
        else if (k == Kind.Separator) x.Visual = new Rectangle { Width = Side ? _size * 0.75 : 1, Height = Side ? 1 : _size * 0.75 }.Themed(Shape.FillProperty, "SubText");
        else if (k == Kind.Window) x.Visual = new Border { Width = _size, Height = _size };
        else
        {
            x.Image = new Image { Width = _size, Height = _size, Stretch = Stretch.Uniform, RenderTransformOrigin = new Point(0.5, 0.5) };
            RenderOptions.SetBitmapScalingMode(x.Image, BitmapScalingMode.HighQuality); x.Visual = x.Image;
            if (Mirrors && !Side)
            {
                x.Mirror = new Image { Width = _size, Height = _size * Drawn.Seen, Stretch = Stretch.Fill, IsHitTestVisible = false, RenderTransform = new TransformGroup { Children = { x.MirrorScale, x.MirrorMove } } };
            }
            LoadIcon(x, edit?.Image);
        }
        x.Visual.IsHitTestVisible = split; if (k != Kind.Separator) x.Stop = StopFor(x);
        x.Visual.RenderTransformOrigin = new Point(0, 0);
        x.Visual.RenderTransform = new TransformGroup { Children = { x.Scale, x.Move } };
        if (k == Kind.App) x.Badge = new Ellipse { Width = 11, Height = 11, Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)), Stroke = Brushes.White, StrokeThickness = 1.2, RenderTransform = x.BadgeMove, IsHitTestVisible = false, Visibility = _alerts.Contains(app!.Id) ? Visibility.Visible : Visibility.Collapsed };
        if (k == Kind.App && _soft) { var bar = new Rectangle { Width = 4, Height = 4, RadiusX = 2, RadiusY = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(Shape.FillProperty, "Text"); x.Dot = new Grid { Width = Side ? 4 : 16, Height = Side ? 16 : 4, Children = { bar }, RenderTransform = x.DotMove, IsHitTestVisible = false }; }
        else if (k == Kind.App) x.Dot = new Ellipse { Width = 4, Height = 4, RenderTransform = x.DotMove, IsHitTestVisible = false }.Themed(Shape.FillProperty, "Text");
        return x;
    }

    private async void LoadIcon(Slot x, string? image)
    {
        ImageSource? img;
        if (image == null && x.Kind == Kind.Launchpad) img = Drawn.Launchpad();
        else if (image == null && x.App is { BuiltIn: true } b) img = Drawn.For(b.Id);
        else
        {
            int px = (int)Math.Ceiling(_size * _mag * _mon.Scale); string path = x.App?.ShellPath ?? Trash; bool tile = _app.Settings.Tiles && x.App is { IsFolder: false };
            img = await Icons.GetAsync(path, x.Label, px, image);
            if (tile && img is System.Windows.Media.Imaging.BitmapSource raw) img = Drawn.OnTile(raw, px);
        }
        if (x.Image == null || img == null) return; if (_art != null) { Picture(x, img); return; }
        x.Image.Source = img; if (x.Mirror != null) x.Mirror.Source = Drawn.Soft(img); // a tiny copy, stretched: soft and nearly free
    }
    private void CheckTime()
    {
        foreach (var x in _slots) if (x.App?.Id == "sys:clock" && IsVisible && !_hidden) LoadIcon(x, _app.Settings.Icons.GetValueOrDefault("sys:clock")?.Image);
        if (_day == DateTime.Now.Day) return;
        _day = DateTime.Now.Day; foreach (var x in _slots) if (x.App?.Id == "sys:calendar") LoadIcon(x, _app.Settings.Icons.GetValueOrDefault("sys:calendar")?.Image);
    }

    internal void UpdateDots()
    {
        var running = _app.Settings.Dots ? Mine().Select(w => w.App.Id).ToHashSet() : new();
        foreach (var x in _slots) if (x.Dot != null) { bool open = running.Contains(x.App!.Id), behind = !open && Behind(x); x.Dot.Visibility = open || behind ? Visibility.Visible : Visibility.Collapsed; x.Dot.Opacity = behind ? 0.42 : 1; Signs(x); }
        Front(); UpdateMarks();
    }

    /// <summary>Progress and small icons that programs gave the taskbar. Nothing is drawn while the dock is out of sight.</summary>
    public void UpdateMarks()
    {
        if (_hidden || !IsVisible) return;
        foreach (var x in _slots) if (x.Kind == Kind.App)
        {
            var now = _app.MarkOf(x.App!.Id, x.One?.Handle ?? IntPtr.Zero); bool asks = Asks(x), waits = _app.AwaitsApp(x.App.Id, x.One?.Handle ?? IntPtr.Zero); if (now == default && !asks && !waits) { if (x.Mark != null) { _stage.Children.Remove(x.Mark); x.Mark = null; Marked(x); } continue; }
            if (_art != null) { bool first = x.Mark == null; x.Mark ??= new MarkView(_size, Transform.Identity); if (!x.Mark.Set(now, asks, waits) && !first) continue; Marked(x); if (!_ticking) LayoutIcons(); continue; }
            if (x.Mark == null) _stage.Children.Insert(_stage.Children.IndexOf(x.Visual) + 1, x.Mark = new MarkView(_size, x.Visual.RenderTransform)); x.Mark.Set(now, asks, waits);
        }
    }

    public void OnWindowsChanged()
    {
        if (_slots.Where(x => x.App != null && !x.Pinned).Select(x => x.App!.Id).Distinct().SequenceEqual(Extra().Select(a => a.Id)) && Same() && _slots.Where(x => x.Win != null).Select(x => x.Win!.Handle).SequenceEqual(Small().Select(w => w.Handle))) UpdateDots(); else Rebuild();
        Evaluate();
    }

    /// <summary>With an icon for each window: are they still the same windows?</summary>
    private bool Same()
    {
        var now = _slots.Where(x => x.One != null).Select(x => x.One!.Handle).ToHashSet(); if (!_app.Settings.DockEach) return now.Count == 0;
        return now.SetEquals(Each(Small()).Where(w => _slots.Exists(s => s.App?.Id == w.App.Id)).Select(w => w.Handle));
    }

    private readonly Dictionary<string, long> _called = new();
    /// <summary>An app wants attention. At most once in 10 seconds each, so one that keeps flashing doesn't keep the dock animating.</summary>
    public void Bounce(Win win)
    {
        var app = win.App; Alert(app.Id, true); if (_app.DocksApart && !Here(win)) return;
        long now = Environment.TickCount64; if (_called.TryGetValue(app.Id, out var t) && now - t < 10000) return; _called[app.Id] = now;
        if (_app.Settings.Bounce && (_slots.Find(s => s.One?.Handle == win.Handle) ?? _slots.Find(s => s.App == app)) is { } x) { x.BounceAt = Stopwatch.GetTimestamp(); Wake(); }
    }

    /// <summary>A red badge that stays until the app is opened.</summary>
    public void Alert(string? id, bool on)
    {
        if (id == null) return; if (on) _alerts.Add(id); else if (!_alerts.Remove(id) && !_slots.Any(x => x.App?.Id == id && x.Badge?.Visibility == Visibility.Visible)) return; // another dock may have been first
        foreach (var x in _slots) if (x.App?.Id == id && x.Badge != null) { x.Badge.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Signs(x); }
    }

    // ---- geometry ------------------------------------------------------------------------------------------

    private void Arrange()
    {
        // Shrink icons rather than run off the screen when many apps are open.
        double sep = _gap + 5, k = _mon.Scale, max = (Side ? _mon.Bounds.Height : _mon.Bounds.Width) / k - (Side ? 120 : 40);
        int icons = _slots.Count(x => x.Kind != Kind.Separator);
        int splits = _slots.Count(x => x.Split); double split = 2 * Pad + Apart, fixedPart = 2 * Pad + (_slots.Count - icons - splits) * sep + splits * split + icons * _gap;
        _unit = Math.Min(_size, Math.Max(16, (max - fixedPart) / icons));
        _margin = (_mag - 1) * _unit * 2.6 + (Side ? 20 : 90); // room for magnified icons and long labels at the ends
        double most = (Side ? _mon.Bounds.Height : _mon.Bounds.Width) / k; _margin = Math.Min(_margin, Math.Max(0, (most - fixedPart - icons * _unit) / 2)); // Windows cuts off a window longer than the screen, and with it the end of the dock
        double at = _margin + Pad, had = _width;
        foreach (var x in _row) x.RestW = x.Full = x.Split ? split : x.Kind == Kind.Separator ? sep : _unit + _gap;
        if (_soft) // room to spare: another icon then changes nothing about the window, which would show for a frame with the old picture at the new place
        {
            double run = _row.Sum(x => x.Full) + 2 * Pad, want = run + 2 * _margin, step = 3 * (_unit + _gap); if (want > _roomy || want < _roomy - 3 * step) _roomy = Math.Max(want, Math.Min(want + step, most)); _margin = (_roomy - run) / 2; at = _margin + Pad;
        }
        foreach (var x in _row) { x.RestX = at; at += x.RestW; }
        _width = at + Pad + _margin; if (_soft && had > 0 && !double.IsNaN(_mouse)) _mouse += (_width - had) / 2; /* the middle stays where it is */ _depth = _unit * _mag + DotRoom + 2 * Pad + _edgeGap + (Side ? 240 : 34);
        _stage.Width = Side ? _depth : _width; _stage.Height = Side ? _width : _depth;
        foreach (var x in _slots) if (x.Split) { double thick = _unit + DotRoom + 2 * Pad; x.Visual.Width = Side ? thick : Apart + 2; x.Visual.Height = Side ? Apart + 2 : thick; } double length = _width - 2 * _margin; _strip.Width = Side ? 2 : length; _strip.Height = Side ? length : 2;
        LayoutIcons();
    }

    public void Place()
    {
        if (_closed || _leaving) return; // asked for just before the dock was closed: it would take the room from the new one
        var fresh = Native.Monitors().FirstOrDefault(m => m.Handle == _mon.Handle); if (fresh == null) return; // unplugged; a rebuild follows
        _mon = fresh; double k = _mon.Scale; uint side = _edge switch { "left" => 0u, "right" => 2u, _ => 3u };
        Native.RECT area;
        if (_app.Settings.DockMode == "reserve") area = _bar.Reserve(side, _mon.Bounds, (int)Math.Round((_unit + DotRoom + 2 * Pad + _edgeGap) * k));
        else { _bar.Release(); area = _app.Settings.HideTaskbar ? _mon.Bounds : _mon.Work; } // floats, but never over a visible taskbar
        int w = (int)Math.Ceiling((Side ? _depth : _width) * k), h = (int)Math.Ceiling((Side ? _width : _depth) * k);
        int x = _edge switch { "left" => area.Left, "right" => area.Right - w, _ => _mon.Bounds.Left + (_mon.Bounds.Width - w) / 2 };
        int y = Side ? _mon.Work.Top + (_mon.Work.Height - h) / 2 : area.Bottom - h;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE);
        _atX = x; _atY = y; DrawShots(); _glass?.Place(x, y, w, h); if (_hidden || !IsVisible) _glass?.Show(false);
        Evaluate();
    }

    private Point Map(double along, double depth, double size) => _edge switch { "left" => new(depth, along), "right" => new(_depth - depth - size, along), _ => new(along, _depth - depth - size) };

    private void LayoutIcons()
    {
        if (_flows) { double to = (_width - _row.Sum(x => x.Full * Math.Max(0, x.Room.At))) / 2; foreach (var x in _row) { x.RestW = x.Full * Math.Max(0, x.Room.At); x.RestX = to; to += x.RestW; } } // the whole dock stays in the middle
        double range = _unit * 2.6, grow = (_mag - 1) * _amount, total = 0;
        double lo = _row[0].RestX, hi = _row[^1].RestX + _row[^1].RestW, m = double.IsNaN(_mouse) ? (lo + hi) / 2 : Math.Clamp(_mouse, lo, hi), at = 0;
        foreach (var x in _row)
        {
            double d = Math.Abs(x.RestX + x.RestW / 2 - m), room = Math.Max(0, x.Room.At), c = d >= range ? 0 : Math.Cos(d / range * Math.PI / 2);
            x.S = x.Kind == Kind.Separator ? 1 : (1 + grow * c * c) * room;
            x.W = x.Kind == Kind.Separator ? x.RestW : _unit * x.S + _gap * room;
            if (m >= x.RestX) at = total + (x.RestW > 0 ? Math.Min(1, (m - x.RestX) / x.RestW) : 1) * x.W;
            total += x.W;
        }
        double left = m - at, floor = _edgeGap + Pad + DotRoom, fit = _unit / _size; // the point under the pointer stays put
        double pillAt = left - Pad, thick = _unit + DotRoom + 2 * Pad, from = pillAt, k = _mon.Scale; int part = 0; long now = Stopwatch.GetTimestamp();
        foreach (var x in _row)
        {
            x.X = left; left += x.W; double seen = x.X + x.Slip.At;
            if (x.Split) { Pill(x.X + Pad); from = left - Pad; var g = Map(x.X + Pad - 1, _edgeGap, thick); x.Move.X = g.X; x.Move.Y = g.Y; continue; }
            if (x.Kind == Kind.Separator)
            {
                var s = Map(seen + x.W / 2, floor + _unit * 0.125, _unit * 0.75); x.Move.X = s.X; x.Move.Y = s.Y;
                if (Side) x.Scale.ScaleX = fit; else x.Scale.ScaleY = fit;
                if (x.Art?.Line is { } line) { double run = _unit * 0.75; line.Offset = new((float)Math.Round(s.X * k), (float)Math.Round(s.Y * k), 0); line.Size = new((float)Math.Round((Side ? run : 1) * k), (float)Math.Round((Side ? 1 : run) * k)); }
                continue;
            }
            double lift = 0;
            if (x.BounceAt != 0)
            {
                double t = (now - x.BounceAt) / (double)Stopwatch.Frequency / 0.8;
                if (t >= 1) x.BounceAt = 0; else lift = Math.Abs(Math.Sin(t * 2 * Math.PI)) * _unit * 0.35 * (1 - t);
            }
            double full = _unit * x.S, px = full * x.Zoom * (1 - 0.09 * x.Down), inset = (full - px) / 2;
            var p = Map((x == _drag ? _mouse - full / 2 : seen + (x.W - full) / 2) + inset, floor + lift + inset, px);
            x.Scale.ScaleX = x.Scale.ScaleY = full > 0 ? px / full * x.S * fit : 0; x.Move.X = p.X; x.Move.Y = p.Y;
            if (x.Mirror != null) { x.MirrorScale.ScaleX = x.Scale.ScaleX; x.MirrorScale.ScaleY = -x.Scale.ScaleY; x.MirrorMove.X = p.X; x.MirrorMove.Y = p.Y + 2 * px + 2 * lift - (1 - Drawn.Seen) * px; }
            if (x.Badge != null) { x.BadgeMove.X = p.X + px - 11; x.BadgeMove.Y = p.Y + 1; }
            var dot = _soft ? Map(seen + x.W / 2 - 8, floor - 8, 4) : Map(seen + x.W / 2 - 2, floor - 7, 4); x.DotMove.X = dot.X; x.DotMove.Y = dot.Y; if (x.Art != null) Put(x, p, px, lift);
        }
        PlaceFrame(floor); PlaceGlow(floor); double length = left + Pad - pillAt; var o = Map(pillAt, _edgeGap, thick); Pill(left + Pad);
        _art?.Cut(o.X * k, o.Y * k, (Side ? thick : length) * k, (Side ? length : thick - 1) * k); Touch(); if (_mirrors.Children.Count > 0) _mirrorClip.Rect = new Rect(o.X, o.Y, length, thick - 1);
        DrawShots();
        PlaceTip(floor);
        void Pill(double to) { if (part >= _parts) return; double run = to - from; var o = Map(from, _edgeGap, thick); double wide = Side ? thick : run, high = Side ? run : thick; if (_art != null) _art.Pills[part].Put(Math.Round(o.X * k), Math.Round(o.Y * k), Math.Round(wide * k), Math.Round(high * k), Round * k); else _pills[part].Place(o.X, o.Y, wide, high, k); _glass?.Shape(o.X * k, o.Y * k, wide * k, high * k, Math.Min(Round, Math.Min(wide, high) / 2) * k, part); part++; }
    }
    private void PlaceTip(double floor)
    {
        if (_hover != null && _tip.Visibility == Visibility.Visible)
        {
            double mid = _hover.X + _hover.W / 2, tw = _tip.ActualWidth, th = _tip.ActualHeight, d = floor + _unit * _hover.S + 8;
            if (_art != null) { if (Side) PutTip(_edge == "left" ? d : _depth - d - tw, mid - th / 2); else PutTip(Math.Clamp(mid - tw / 2, 0, Math.Max(0, _width - tw)), _depth - d - th + 4); return; }
            if (Side) { Canvas.SetLeft(_tip, _edge == "left" ? d : _depth - d - tw); Canvas.SetTop(_tip, mid - th / 2); }
            else { Canvas.SetLeft(_tip, Math.Clamp(mid - tw / 2, 0, Math.Max(0, _width - tw))); Canvas.SetTop(_tip, _depth - d - th + 4); }
        }
    }

    private void DrawShots()
    {
        if (_shots == null) return; double k = _mon.Scale;
        foreach (var x in _slots) if (x.Win != null) _shots.Draw(x.Win.Handle, _atX + x.Move.X * k, _atY + x.Move.Y * k, _unit * x.S * k);
    }

    /// <summary>Screen position, in pixels, of an app's icon. Used by the minimize animation.</summary>
    internal Native.RECT? IconRect(Win w)
    {
        var x = _slots.FirstOrDefault(s => s.Win?.Handle == w.Handle || s.One?.Handle == w.Handle) ?? (_app.Settings.MinimizedInDock ? _slots[^1] : _slots.FirstOrDefault(s => s.App == w.App)) ?? _slots[^1]; return IconAt(x);
    }
    private Native.RECT? IconAt(Slot x)
    {
        Native.GetWindowRect(_hwnd, out var r); double k = _mon.Scale, full = Math.Max(1, x.S); /* one that only just came is still growing */
        var p = Map(x.X + (x.W - _unit * full) / 2, _edgeGap + Pad + DotRoom, _unit * full); int s = (int)(_unit * full * k), l = r.Left + (int)(p.X * k), t = r.Top + (int)(p.Y * k);
        return IsVisible ? new Native.RECT { Left = l, Top = t, Right = l + s, Bottom = t + s } : null;
    }
    internal string Edge => _edge;

    // ---- animation and hiding ------------------------------------------------------------------------------

    private bool _closed, _due; private int _calm; private Spring _grown;
    private void Wake()
    {
        _due = true; if (_ticking || _closed) return; // closing a dock under the pointer still sends it a "mouse left"
        _ticking = true; _last = Stopwatch.GetTimestamp(); _pacer ??= new Pacer(Tick); _pacer.Limit = Motion.Rate(); _pacer.Start();
    }
    private void Tick()
    {
        long now = Stopwatch.GetTimestamp(); double dt = (now - _last) / (double)Stopwatch.Frequency;
        _last = now; Follow();
        if (Glide(dt) | Flow(dt) | Lengthen(dt)) _due = true; if (_soft && Shine(dt)) _due = true; double goal = (_over || _keys) && _drag == null && _mag > 1 && !_saver ? 1 : 0;
        bool settled; if (_soft) { _grown.To = goal; settled = _grown.Step(Math.Min(dt, 0.05), goal > 0 ? 0.62 : 0.85, 0.004, 19); _amount = _grown.At; } // the icons grow a little too far and come back
        else { _amount += (goal - _amount) * (1 - Math.Exp(-dt / 0.055)); settled = Math.Abs(goal - _amount) < 0.004; }
        bool still = settled && _amount == goal && !_due && !_slots.Exists(x => x.BounceAt != 0);
        if (settled) _amount = goal;
        _due = false; if (!still) { _calm = 0; LayoutIcons(); return; }
        if (++_calm > 12) { _ticking = false; _calm = 0; _pacer!.Stop(); } // not at once: while the pointer moves, that would mean a new thread for nearly every step
    }

    private bool WantsHidden => !_over && !_keys && !_menuOpen && !_app.Preview.IsShown && (Yielding || Hides && _app.Settings.DockMode switch { "autohide" => true, "desktop" => _app.Tracker.Windows.Any(w => !w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle), _ => Covered() });

    /// <summary>Smart hiding: is any window on this screen under the dock?</summary>
    private bool Covered()
    {
        double k = _mon.Scale; Native.GetWindowRect(_hwnd, out var r); int m = (int)(_margin * k), d = (int)((_unit + DotRoom + 2 * Pad + _edgeGap) * k);
        if (_edge == "bottom") { r.Left += m; r.Right -= m; r.Top = r.Bottom - d; } else { r.Top += m; r.Bottom -= m; if (_edge == "left") r.Right = r.Left + d; else r.Left = r.Right - d; }
        return _app.Tracker.Windows.Any(w => !w.Minimized && Native.GetWindowRect(w.Handle, out var x) && x.Left < r.Right && x.Right > r.Left && x.Top < r.Bottom && x.Bottom > r.Top);
    }

    // The dock that follows the user (Settings.DockWhere) isn't moved, as the screens may have other scales: a new one slides in there, while the old one slides out and closes.
    private bool _leaving;
    /// <summary>In use, so it should stay where it is for now.</summary>
    internal bool Busy => _keys || _menuOpen || _drag != null || _app.Preview.IsShown || (_over || IsMouseOver) && Ui.Pointed(Ui.Live(this));
    internal void Arrive(DockWindow old)
    {
        if (!Motion.Simple) { _hidden = true; _slide.BeginAnimation(Side ? TranslateTransform.XProperty : TranslateTransform.YProperty, null); if (Side) _slide.X = Far; else _slide.Y = Far; if (_art != null) { Shift(_art.Root); Shift(_glass?.Root); } void Shift(Windows.UI.Composition.Visual? v) { if (v != null) v.Offset = Side ? new((float)(Far * _mon.Scale), 0, 0) : new(0, (float)(Far * _mon.Scale), 0); } }
        if (old._forced) { _forced = true; return; } Show(); Place(); // which slides it in, unless it hides by itself
    }
    internal void Depart(Action done)
    {
        _leaving = true; IsHitTestVisible = false; _hideTimer.Stop(); _showTimer.Stop(); _hoverTimer.Stop(); if (!IsVisible || _hidden || Motion.Simple) { done(); return; }
        Slide(true); var end = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; end.Tick += (_, _) => { end.Stop(); done(); }; end.Start();
    }

    /// <summary>Decides again whether to hide. Called when windows move, open, close or change focus.</summary>
    public void Evaluate()
    {
        if (_leaving) return;
        if (!Hides && !Yielding) { _hideTimer.Stop(); if (_hidden) Slide(false); return; }
        if (WantsHidden) { if (!_hidden) _hideTimer.Start(); } else { _hideTimer.Stop(); Slide(false); }
    }

    private double Far => (_unit * _mag + DotRoom + 2 * Pad + _edgeGap + 8) * (_edge == "left" ? -1 : 1);
    private void Slide(bool hide)
    {
        if (_hidden == hide) return;
        _hidden = hide;
        if (hide) { SetHover(null); if (_art == null) _glass?.Show(false); _shots?.Show(false); } else { UpdateMarks(); CheckTime(); }
        bool springs = _soft && !hide && !Motion.Simple; var move = new DoubleAnimation(hide ? Far : 0, TimeSpan.FromMilliseconds(springs ? 280 : 180)) { EasingFunction = springs ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 } : new QuadraticEase() };
        if (_art != null) { Glide(hide, move); return; }
        if (!hide) move.Completed += (_, _) => { if (!_hidden && IsVisible) { _glass?.Show(true); _shots?.Show(true); } };
        _slide.BeginAnimation(Side ? TranslateTransform.XProperty : TranslateTransform.YProperty, move.Paced());
    }
    private void Fade(bool active) { if (!_app.Settings.IdleFade) return; if (_art != null) Paint.Go(_art.Root, "Opacity", active ? 1 : 0.45, 0.2, t => t); else _stage.BeginAnimation(OpacityProperty, new DoubleAnimation(active ? 1 : 0.45, TimeSpan.FromMilliseconds(200)).Paced()); }

    // ---- mouse ---------------------------------------------------------------------------------------------

    private double Along(Point p) => Side ? p.Y : p.X;
    private double Depth(Point p) => _edge switch { "left" => p.X, "right" => _depth - p.X, _ => _depth - p.Y };
    /// <summary>The pointer is on something see-through now, beside an icon that has grown.</summary>
    private void Out() { _showTimer.Stop(); _over = false; SetHover(null); _app.Preview.DismissSoon(); Fade(false); Wake(); Touch(); Evaluate(); }
    private Slot? At(double x) => _slots.FirstOrDefault(s => x >= s.X && x < s.X + s.W && s.Kind != Kind.Separator);
    private Slot? SeparatorAt(double x) => _slots.FirstOrDefault(s => x >= s.X && x < s.X + s.W && s.Kind == Kind.Separator && s.App != null);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        if (Rests()) return;
        _over = true; _hideTimer.Stop(); Fade(true);
        var power = Power.Read(); _saver = power.Saver; // battery saver: no magnify animation
        if (_hidden) Reveal();
        UpdateTrash();
        _mouse = Along(e.GetPosition(_stage)); Wake();
    }
    private void Reveal()
    {
        double wait = Yielding ? Math.Max(200, _app.Settings.ShowDelay) : _app.Settings.ShowDelay; /* brushing the edge while working doesn't count */ if (wait < 1) Slide(false); else { _showTimer.Interval = TimeSpan.FromMilliseconds(wait); _showTimer.Start(); }
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_drag != null || _keys) return;
        Out();
    }
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) { LeaveKeys(true); base.OnPreviewMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Rests()) return;
        var p = e.GetPosition(_stage); if (_drag == null && !_hidden && _art != null) { if (!Inside(p)) { if (_over) Out(); return; } if (!_over) { OnMouseEnter(e); return; } } _mouse = Along(p);
        if (_press != null && _drag == null && e.LeftButton == MouseButtonState.Pressed && (p - _pressAt).Length > 6 && _press.Pinned && !_app.Settings.LockIcons)
        { _drag = _press; Light(null); _app.Preview.Dismiss(); CaptureMouse(); }
        if (_drag != null) DragTo(p); else SetHover(At(_mouse));
        if (!Plain || _drag != null) Wake();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _pressAt = e.GetPosition(_stage); _press = At(Along(_pressAt)); if (_press == null && e.ClickCount == 2) Do(_app.Settings.DockDouble); if (_soft) Wake(); }
    /// <summary>What the user chose for a click on the empty part of the dock.</summary>
    private void Do(string act) { if (act.Length > 0) Dispatcher.BeginInvoke(() => { if (act == "launchpad") _app.ToggleLaunchpad(_mon); else Actions.Run(act); }); } // after the click: an action may close this window
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_stage); var hit = _press; _press = null; if (_soft) Wake();
        if (_drag != null)
        {
            var d = _drag; _drag = null; ReleaseMouseCapture(); if (Looks.Lively(_app.Settings)) { d.Slip.At = _mouse - (d.X + d.W / 2); d.Slip.V = 0; _flows = true; }
            var pins = _slots.Where(x => x.Pinned && (x == d || x.App != d.App)).Select(x => x.App!.Id).Distinct().ToList(); // where the dragged one is, the other windows of its app follow
            if (Depth(p) > _unit * 2.2 + _edgeGap) pins.Remove(d.App!.Id); // dragged well away from the dock: unpin
            // Pins for apps that aren't installed right now stay in the list.
            _app.SetPins(pins.Concat(_app.Settings.Pins.Where(i => Catalog.Find(i) == null)).ToList());
            _over = IsMouseOver; Wake(); return;
        }
        if (hit != null && hit == At(Along(p))) Click(hit);
        if (Ui.ByTouch(e)) Dispatcher.BeginInvoke(() => OnMouseLeave(e)); // a lifted finger leaves no pointer behind
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_drag == null) return;
        _drag = null; _over = IsMouseOver; Rebuild(); Wake(); // interrupted: put things back
    }

    private void DragTo(Point p)
    {
        double u = Along(p); int from = _slots.IndexOf(_drag!), to = _slots.FindIndex(x => x.Pinned && u >= x.X && u < x.X + x.W);
        if (to < 0 || to == from) return;
        bool lively = Looks.Lively(_app.Settings); if (_row.Exists(x => x.Going)) { Settle(); Arrange(); }
        double x0 = _slots[0].RestX; _slots.RemoveAt(from); _slots.Insert(to, _drag!); _row = new(_slots);
        foreach (var x in _slots) { if (lively && x != _drag && x.RestX != x0) { x.Slip.At += x.RestX - x0; _flows = true; } x.RestX = x0; x0 += x.RestW; } // the others slide aside
    }

    // Files dragged from Explorer: onto an app opens them with it, anywhere else pins them.
    protected override void OnDragOver(DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop); e.Effects = files ? DragDropEffects.Link : DragDropEffects.None; e.Handled = true;
        if (_hidden) { _over = true; if (!_showTimer.IsEnabled) Reveal(); return; } /* nobody can see yet what is there */ _hideTimer.Stop(); var under = At(Along(e.GetPosition(_stage))); if (under != _hold) { _hold = under; _holdTimer.Stop(); if (under != null) _holdTimer.Start(); } // held over an open app: its window comes up, to drop things there
        if (files) { _over = true; _mouse = Along(e.GetPosition(_stage)); SetHover(At(_mouse)); _hoverTimer.Stop(); Wake(); }
    }
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(700) }; private Slot? _hold;
    protected override void OnDragLeave(DragEventArgs e) { _showTimer.Stop(); _holdTimer.Stop(); _hold = null; _over = false; SetHover(null); Wake(); Evaluate(); }
    protected override void OnDrop(DragEventArgs e)
    {
        bool unseen = _hidden; _showTimer.Stop(); _holdTimer.Stop(); _hold = null; _over = false; SetHover(null); Wake(); Evaluate(); if (unseen) { e.Effects = DragDropEffects.None; e.Handled = true; return; } // or the shelf takes it for used
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) DropFiles(files, At(Along(e.GetPosition(_stage))));
    }
    private void DropFiles(string[] files, Slot? on)
    {
        bool pinnable = files.All(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase));
        if (on?.App is { Exe: { } exe, IsProgram: true } && !pinnable) { _app.Starting(on.App, _mon.Handle); Shell.Open(exe, string.Join(" ", files.Select(f => $"\"{f.TrimEnd('\\')}\""))); return; }
        _app.SetPins(_app.Settings.Pins.Concat(files.Select(f => Catalog.Current(AppEntry.ExePrefix + f))).Distinct().ToList());
    }

    private void SetHover(Slot? x)
    {
        if (x == _hover) return;
        _hover = x; _hoverTimer.Stop(); Light(x);
        if (x == null) { _tip.Visibility = Visibility.Collapsed; return; }
        _tipText.Text = Caption(x); _tip.Visibility = _app.Settings.Labels ? Visibility.Visible : Visibility.Collapsed; _tip.UpdateLayout(); if (Plain && !_ticking) PlaceTip(_edgeGap + Pad + DotRoom);
        if (_app.Settings.Previews && Of(x).Count > 0) { if (_app.Preview.IsShown) ShowPreview(); else _hoverTimer.Start(); }
        else _app.Preview.DismissSoon();
    }

    /// <summary>Screen point just past an icon, where popups attach.</summary>
    private (int X, int Y) Anchor(Slot x)
    {
        Native.GetWindowRect(_hwnd, out var r); double k = _mon.Scale, mid = x.X + x.W / 2, d = _edgeGap + Pad + DotRoom + _unit * (_saver ? 1 : _mag) + 10;
        return _edge switch { "left" => (r.Left + (int)(d * k), r.Top + (int)(mid * k)), "right" => (r.Right - (int)(d * k), r.Top + (int)(mid * k)), _ => (r.Left + (int)(mid * k), r.Bottom - (int)(d * k)) };
    }

    private void ShowPreview()
    {
        if (_hover?.App == null || _menuOpen || _drag != null) return;
        var wins = Of(_hover);
        if (wins.Count == 0) return;
        _tip.Visibility = Visibility.Collapsed;
        var (x, y) = Anchor(_hover); _app.Preview.ShowFor(wins, x, y, _mon, _edge, _app.Settings.PreviewSize, IconAt(_hover) ?? new Native.RECT { Left = x, Top = y, Right = x + 1, Bottom = y + 1 });
    }

    private void Click(Slot x)
    {
        _hoverTimer.Stop(); _app.Preview.Dismiss();
        if (x.Kind == Kind.Launchpad) { _app.ToggleLaunchpad(_mon); return; }
        if (x.Kind == Kind.Trash) { Shell.Open("shell:RecycleBinFolder"); return; }
        if (x.Win != null) { _app.Restore(x.Win); return; }
        if (x.App!.IsFolder) { OpenFolder(x); return; }
        if (_ctrl && !_shift && _app.Settings.Stage && x.App.IsProgram) { _app.Beside(x.App, () => Launch(x), _app.DocksApart || x.One != null ? Of(x) : null); return; }
        var wins = Of(x); if (wins.Count == 0 && _app.Settings.DockElsewhere == "go") wins = Reach(x); if (_shift && !_ctrl || wins.Count == 0 && !_app.Tracker.Lost.Any(w => w.App == x.App)) Launch(x); else _app.Use(x.App, wins);
    }
    private void Launch(Slot x) { if (!x.App!.BuiltIn && _app.Settings.Bounce) { x.BounceAt = Stopwatch.GetTimestamp(); Wake(); } _app.Starting(x.App, _mon.Handle); x.App.Launch(); }

    // The middle button opens a new window, or what the user chose for it (IconMiddle); the wheel steps through the windows of the app under the pointer, and with Ctrl it changes the app's volume.
    private Slot? _middle; private int _wheel; private long _wheelAt;
    protected override void OnMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton != MouseButton.Middle) return; _middle = At(Along(e.GetPosition(_stage))); if (_middle == null && _drag == null) Do(_app.Settings.DockMiddle); }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return; var x = _middle; _middle = null; if (x == null || x.App == null && x.Win == null || x.Kind is not (Kind.App or Kind.Window) || _drag != null || x != At(Along(e.GetPosition(_stage)))) return;
        string how = _shift ? "" : _app.Settings.IconMiddle; if (x.Kind == Kind.Window) { if (how == "close" && x.Win != null) _app.Close(new[] { x.Win }); return; }
        _hoverTimer.Stop(); _app.Preview.Dismiss(); var wins = how.Length == 0 || !x.App!.IsProgram ? new() : Of(x); if (wins.Count == 0) { Launch(x); return; }
        if (how == "close") { var use = _app.Tracker.ByUse(); _app.Close(new[] { wins.MinBy(w => use.FindIndex(u => u.Handle == w.Handle) is var i && i < 0 ? int.MaxValue : i)! }); return; } // one at a time, the one used last
        var open = wins.Where(w => !w.Minimized).ToList(); if (open.Count == 0) { _app.Restore(wins[0]); return; } foreach (var w in open) { _app.Going(w.Handle); w.Minimize(); }
    }
    private bool _ctrl, _shift; private Audio.AppVolume? _sound; private AppEntry? _soundOf; private double _soundLevel; private long _soundAt; private DispatcherTimer? _soundTip;
    private void Volume(Slot x, int delta)
    {
        _hoverTimer.Stop(); _app.Preview.Dismiss(); long now = Environment.TickCount64;
        if (_soundOf != x.App || now - _soundAt > 2000) { _soundOf = x.App; _sound = Sound(x.App!); _soundLevel = _sound?.Level ?? 0; } _soundAt = now;
        if (_sound != null) { _soundLevel = Math.Clamp(_soundLevel + delta / 2400.0, 0, 1); _sound.Level = _soundLevel; if (delta > 0 && _sound.Muted) _sound.Muted = false; } // 5% for each notch
        SetHover(x); _hoverTimer.Stop(); _tipText.Text = _sound == null ? L.T("{0}: no sound to change", x.App!.Name) : $"{x.App!.Name}: {Math.Round(_soundLevel * 100)}%"; _tip.Visibility = Visibility.Visible; _tip.UpdateLayout(); Wake();
        if (_soundTip == null) { _soundTip = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; _soundTip.Tick += (_, _) => { _soundTip.Stop(); if (_hover == null) return; _tipText.Text = Caption(_hover); if (!_app.Settings.Labels) _tip.Visibility = Visibility.Collapsed; _tip.UpdateLayout(); Wake(); }; }
        _soundTip.Stop(); _soundTip.Start();
    }
    private Audio.AppVolume? Sound(AppEntry a) => _app.Status.Audio.Apps().Find(v => v.App?.Id == a.Id);
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_ctrl) { _wheel = 0; if (_drag == null && At(Along(e.GetPosition(_stage))) is { Kind: Kind.App, App.IsProgram: true } on) Volume(on, e.Delta); return; }
        if (_app.Settings.DockWheel && _drag == null && _app.Status.Audio.Available && At(Along(e.GetPosition(_stage))) == null) { _wheel = 0; _app.Status.Audio.Level += 0.02 * e.Delta / 120; return; }
        if (Math.Sign(e.Delta) != Math.Sign(_wheel)) _wheel = 0; _wheel += e.Delta; if (Math.Abs(_wheel) < 120) return; int by = _wheel < 0 ? 1 : -1; _wheel = 0; // a touchpad sends many small steps
        if (Environment.TickCount64 - _wheelAt < 200 || _drag != null || At(Along(e.GetPosition(_stage))) is not { Kind: Kind.App, App: { } a }) return;
        _wheelAt = Environment.TickCount64; _hoverTimer.Stop(); _app.Preview.Dismiss(); _app.Step(a, by, Mine().Where(w => w.App == a).ToList());
    }

    private bool _reading;
    private async void OpenFolder(Slot x)
    {
        string id = x.App!.Id, path = x.App.ShellPath, view = _app.Settings.FolderView.GetValueOrDefault(id, "grid"); var (ax, ay) = Anchor(x);
        if (view == "open") { Shell.Open(path); return; }
        string sort = _app.Settings.FolderSort.GetValueOrDefault(id, view == "fan" ? "date" : "name");
        if (_reading) return; _reading = true; var files = await System.Threading.Tasks.Task.Run(() => FolderWindow.Files(path, sort)); _reading = false; if (_closed) return; // the folder may be on a drive that is busy or asleep
        if (view == "list") { var m = FolderMenu(path, files); _menuOpen = true; m.Closed += (_, _) => { _menuOpen = false; Evaluate(); }; Ui.Open(this, m); return; }
        if (view == "fan") new FanWindow(x.App, files, ax, ay, _mon, _edge).Show();
        else new FolderWindow(x.App, files, ax, ay, _mon, _edge).Show();
    }
    private static ContextMenu FolderMenu(string path, List<FileSystemInfo> files)
    {
        var m = new ContextMenu(); foreach (var f in files.Take(30)) m.Items.Add(Ui.Item(f.Name, () => Shell.Open(f.FullName))); if (files.Count > 0) m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Open in Explorer", () => Shell.Open(path)));
        return m;
    }
    /// <summary>A submenu where one of several choices is ticked.</summary>
    private static MenuItem Choose(string title, (string Key, string Name)[] all, string now, Action<string> set) { var m = new MenuItem { Header = L.T(title) }; foreach (var (key, name) in all) m.Items.Add(Ui.Item(name, () => set(key), true, key == now)); return m; }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        double at = Along(e.GetPosition(_stage)); _hoverTimer.Stop(); _app.Preview.Dismiss(); var m = BuildMenu(At(at), SeparatorAt(at));
        _menuOpen = true; m.Closed += (_, _) => { _menuOpen = false; Evaluate(); };
        Ui.Open(this, m);
    }

    private ContextMenu BuildMenu(Slot? x, Slot? separator)
    {
        var m = new ContextMenu(); void Add(object o) => m.Items.Add(o);
        if (x != null && _app.Settings.HangNotices && (x.Win != null || x.App is { IsProgram: true }) && Halted(x) is { Count: > 0 } halted)
        {
            Add(new MenuItem { Header = L.T("Not responding"), IsEnabled = false });
            foreach (var w in halted) { string t = w.Title; Add(Ui.Item(halted.Count == 1 ? "End this app…" : L.T("End this app…") + "  " + (t.Length > 40 ? t[..37] + "…" : t), () => Frozen.End(_app, w))); }
            Add(new Separator());
        }
        if (x?.Win is { } one) { Add(Ui.Item("Open", () => _app.Restore(one))); Add(Ui.Item("Close", one.Close)); }
        else if (x?.App is { } a)
        {
            var wins = Of(x);
            foreach (var w in wins) { string t = w.Title; Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => _app.Restore(w))); }
            if (wins.Count > 0) Add(new Separator());
            if (Behind(x)) { Add(new MenuItem { Header = L.T("Runs without a window"), IsEnabled = false }); Add(Ui.Item("Stop running…", () => _app.Still?.Stop(a.Id))); Add(new Separator()); }
            var recent = _app.Settings.RecentFiles && a.IsProgram ? Actions.Recent(a.Id.StartsWith(AppEntry.ExePrefix) ? a.Exe! : a.Id, 8) : new();
            if (recent.Count > 0) { var sub = new MenuItem { Header = L.T("Recent files") }; foreach (var (n, p) in recent) sub.Items.Add(Ui.Item(n, () => Shell.Open(p))); Add(sub); }
            Add(Ui.Item(wins.Count > 0 ? "Open new" : "Open", () => { _app.Starting(a, _mon.Handle); a.Launch(); })); if (_app.Settings.Stage && a.IsProgram) Add(Ui.Item("Open beside the current app", () => _app.Beside(a, () => Launch(x), _app.DocksApart || x.One != null ? Of(x) : null)));
            if (a.IsProgram && Private(a.Exe) is { } flag) Add(Ui.Item("New private window", () => { _app.Starting(a, _mon.Handle); Shell.Open(a.Exe!, flag); }));
            if (a.IsFolder)
            {
                string view = _app.Settings.FolderView.GetValueOrDefault(a.Id, "grid");
                Add(Choose("Show contents as", new[] { ("grid", "Grid"), ("fan", "Fan"), ("list", "List"), ("open", "Open directly") }, view, v => { _app.Settings.FolderView[a.Id] = v; _app.Settings.Save(); }));
                Add(Choose("Sort by", new[] { ("name", "Name"), ("date", "Newest first"), ("size", "Largest first") }, _app.Settings.FolderSort.GetValueOrDefault(a.Id, view == "fan" ? "date" : "name"), v => { _app.Settings.FolderSort[a.Id] = v; _app.Settings.Save(); }));
            }
            if (a.IsProgram && a.Exe != null)
            {
                Add(Ui.Item("Run as administrator", () => Shell.Open(a.Exe, "", true)));
                Add(Ui.Item("Show in Explorer", () => Shell.Open("explorer.exe", $"/select,\"{a.Exe}\"")));
            }
            Add(Ui.Item("Keep in dock", () => _app.TogglePin(a.Id), true, x.Pinned));
            if (!x.Pinned) Add(Ui.Item("Never show this app here", () => { _app.Settings.HiddenApps.Add(a.Id); _app.Settings.Save(); _app.RebuildDocks(); }));
            if (_app.Settings.Stage && _app.Settings.StageGroups.Any(g => g.Contains(a.Id))) Add(Ui.Item("Leave Stage Manager group", () => StageManager.Leave(_app, a.Id)));
            if (a.IsProgram && _app.Settings.Minimize != "windows") Add(Ui.Item("Minimize without animation", () => { if (!_app.Settings.NoAnimation.Remove(a.Id)) _app.Settings.NoAnimation.Add(a.Id); _app.Settings.Save(); }, true, _app.Settings.NoAnimation.Contains(a.Id)));
            if (a.IsProgram && Sound(a) is { } sound) Add(Ui.Item("Mute", () => sound.Muted = !sound.Muted, true, sound.Muted));
            if (wins.Count == 1) Add(Ui.Item("Tell me when it's done", () => _app.Waits.Toggle(wins[0]), true, _app.Awaits(wins[0].Handle)));
            else if (wins.Count > 1) { var tell = new MenuItem { Header = L.T("Tell me when it's done") }; foreach (var w in wins) { string t = w.Title; tell.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => _app.Waits.Toggle(w), true, _app.Awaits(w.Handle))); } Add(tell); }
            Add(Ui.Item("Edit icon…", () => new IconWindow(_app, a).Show()));
            if (wins.Count == 1) Add(Ui.Item("Keep on top", () => OnTop.Toggle(_app, wins[0]), true, OnTop.Is(wins[0].Handle)));
            else if (wins.Count > 1) { var top = new MenuItem { Header = L.T("Keep on top") }; foreach (var w in wins) { string t = w.Title; top.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => OnTop.Toggle(_app, w), true, OnTop.Is(w.Handle))); } Add(top); }
            if (_app.Settings.Stage && wins.Count == 1) Add(Ui.Item("Keep in every stage", () => _app.Stay.Toggle(wins[0]), true, _app.Stay.Has(wins[0].Handle)));
            else if (_app.Settings.Stage && wins.Count > 1) { var stay = new MenuItem { Header = L.T("Keep in every stage") }; foreach (var w in wins) { string t = w.Title; stay.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => _app.Stay.Toggle(w), true, _app.Stay.Has(w.Handle))); } Add(stay); }
            if (wins.Count == 1) Add(Ui.Item("Pin a small picture of it", () => _app.Pinned.Toggle(wins[0]), true, _app.Pinned.Has(wins[0].Handle)));
            else if (wins.Count > 1) { var pin = new MenuItem { Header = L.T("Pin a small picture of it") }; foreach (var w in wins) { string t = w.Title; pin.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => _app.Pinned.Toggle(w), true, _app.Pinned.Has(w.Handle))); } Add(pin); }
            if (wins.Count > 0)
            {
                Add(new Separator()); if (wins.Count > 1) Add(Ui.Item("Show all windows of this app", () => Overview.Toggle(_app, "tasksapp", _mon, wins)));
                Add(Ui.Item(wins.Count > 1 ? "Minimize all" : "Minimize", () => wins.ForEach(w => { _app.Going(w.Handle); w.Minimize(); })));
                Add(Ui.Item(wins.Count > 1 ? L.T("Close {0} windows", wins.Count) : "Close", () => _app.Close(wins)));
            }
        }
        else if (x?.Kind == Kind.Trash)
        {
            Add(Ui.Item("Open", () => Shell.Open("shell:RecycleBinFolder")));
            var empty = Ui.Item("Empty Recycle Bin…", async () => { await Shell.Aside(() => Native.SHEmptyRecycleBinW(IntPtr.Zero, null, 0)); UpdateTrash(); }, _trash != 0); Add(empty); Able(); // Windows asks to confirm
            async void Able() => empty.IsEnabled = await System.Threading.Tasks.Task.Run(TrashCount) > 0;
        }
        else
        {
            if (separator?.App is { } sep) Add(Ui.Item("Remove this separator", () => _app.TogglePin(sep.Id)));
            var add = new MenuItem { Header = L.T("Add") };
            add.Items.Add(Ui.Item("App or file…", () => { var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true }; if (d.ShowDialog() == true) DropFiles(d.FileNames, null); }));
            add.Items.Add(Ui.Item("Folder…", () => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog() == true) DropFiles(new[] { d.FolderName }, null); }));
            string downloads = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), stack = AppEntry.ExePrefix + downloads;
            if (System.IO.Directory.Exists(downloads)) add.Items.Add(Ui.Item("Downloads, fanned out", () => { _app.Settings.FolderView[stack] = "fan"; _app.TogglePin(stack); }, true, _app.Settings.Pins.Contains(stack)));
            add.Items.Add(Ui.Item("Command or link…", () => new CommandWindow(_app).Show()));
            add.Items.Add(Ui.Item("Separator", () => _app.TogglePin("sep:" + Guid.NewGuid().ToString("N")[..8]))); add.Items.Add(new Separator());
            foreach (var id in new[] { "calendar", "clock", "start", "tasks", "desktop", "clipboard" }) { string pin = "sys:" + id; add.Items.Add(Ui.Item(Actions.Names[id], () => _app.TogglePin(pin), true, _app.Settings.Pins.Contains(pin))); }
            Add(add);
            var mode = new MenuItem { Header = L.T("Dock behaviour") };
            foreach (var (key, name) in SettingsWindow.DockModes) mode.Items.Add(Ui.Item(name, () => { _app.Settings.DockMode = key; _app.ApplySettings(); }, true, _app.Settings.DockMode == key));
            Add(mode);
            var layouts = new MenuItem { Header = L.T("Window layouts") }; Layouts.Fill(layouts, _app); Add(layouts);
            Add(Ui.Item("Lock icons", () => { _app.Settings.LockIcons ^= true; _app.Settings.Save(); }, true, _app.Settings.LockIcons));
            Add(Ui.Item(_app.Settings.HideTaskbar ? "Show Windows taskbar" : "Hide Windows taskbar", () => Actions.Run("taskbar")));
            Add(new Separator()); Add(Ui.Item("Settings…", _app.ShowSettings)); Add(Ui.Item("Quit Pier", _app.Shutdown));
        }
        return m;
    }

    private static string? Private(string? exe) => System.IO.Path.GetFileNameWithoutExtension(exe)?.ToLowerInvariant() switch { "chrome" or "brave" or "vivaldi" => "--incognito", "msedge" => "--inprivate", "firefox" => "-private-window", _ => null };

    private static long TrashCount()
    {
        var i = new Native.SHQUERYRBINFO { Size = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
        return Native.SHQueryRecycleBinW(null, ref i) == 0 ? i.Items : 0;
    }
    private long _trash = -1;
    private bool _counting;
    /// <summary>Counted on another thread: Windows looks at every drive for it, and one that is busy copying takes its time.</summary>
    private async void UpdateTrash()
    {
        if (_counting) return; _counting = true; long n = Math.Min(1, await System.Threading.Tasks.Task.Run(TrashCount)); _counting = false;
        if (_closed || n == _trash) return;
        if (_trash >= 0 && _slots.Find(s => s.Kind == Kind.Trash) is { } x) { Icons.Forget(Trash); LoadIcon(x, null); }
        _trash = n;
    }

    /// <summary>For snapshots: pretend the pointer is over the dock at a fraction of its width.</summary>
    internal void Pose(double at, double dt = 1) { _over = true; _amount = 1; _mouse = _margin + at * (_width - 2 * _margin); LayoutIcons(); SetHover(At(_mouse)); _hoverTimer.Stop(); if (_soft) { Shine(dt); if (dt == 1) Shine(1); } LayoutIcons(); }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true; LeaveKeys(false); _pacer?.Stop();
        _showTimer.Stop(); _shots?.Dispose(); foreach (var x in _row) { x.Art?.Dispose(); x.Art = null; } _art?.Dispose(); _art = null; _glass?.Dispose(); _app.Status.Minute -= CheckTime; _hoverTimer.Stop(); _hideTimer.Stop(); _bar.Release(); base.OnClosed(e);
    }
}

/// <summary>Icons Pier draws itself.</summary>
internal static class Drawn
{
    public static ImageSource For(string id) => id == "sys:calendar" ? Calendar() : id == "sys:clock" ? Clock() : id.StartsWith("cmd:") ? Tile("\uE756") : Tile(id switch { "sys:start" => "", "sys:tasks" => "\uE7C4", "sys:clipboard" => "\uF0E3", _ => "\uE7F4" });

    private static ImageSource Draw(Action<DrawingContext> f) { var g = new DrawingGroup(); using (var dc = g.Open()) { dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 100, 100)); f(dc); } g.Freeze(); var i = new DrawingImage(g); i.Freeze(); return i; }
    private static FormattedText Text(string s, double size, Brush b, FontFamily f, FontWeight w) => new(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(f, FontStyles.Normal, w, FontStretches.Normal), size, b, 1);
    private static void Centre(DrawingContext dc, FormattedText t, double y) => dc.DrawText(t, new Point(50 - t.Width / 2, y));

    public static ImageSource Launchpad() => Draw(dc =>
    {
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x8E, 0x9A, 0xAB), Color.FromRgb(0x5A, 0x64, 0x74), 90), null, new Rect(5, 5, 90, 90), 20, 20);
        string[] c = { "#FF5F57", "#FEBC2E", "#28C840", "#4C9BFF", "#B57BFF", "#FF7AB6", "#40D0C8", "#FF9F43", "#F2F2F2" };
        for (int i = 0; i < 9; i++) dc.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[i])), null, new Rect(20 + i % 3 * 22, 20 + i / 3 * 22, 16, 16), 4, 4);
    });
    private static ImageSource Calendar() => Draw(dc =>
    {
        var font = new FontFamily("Segoe UI"); dc.DrawRoundedRectangle(Brushes.White, null, new Rect(5, 5, 90, 90), 20, 20);
        Centre(dc, Text(DateTime.Now.ToString("MMM").ToUpper(), 19, new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), font, FontWeights.SemiBold), 10);
        Centre(dc, Text(DateTime.Now.Day.ToString(), 50, new SolidColorBrush(Color.FromRgb(0x22, 0x24, 0x28)), font, FontWeights.Light), 24);
    });
    private static ImageSource Clock() => Draw(dc =>
    {
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2B, 0x2F)), null, new Rect(5, 5, 90, 90), 20, 20); dc.DrawEllipse(Brushes.White, null, new Point(50, 50), 39, 39);
        void Hand(double turn, double from, double to, double w, Color c) { double a = turn * 2 * Math.PI; var d = new Vector(Math.Sin(a), -Math.Cos(a)); dc.DrawLine(new Pen(new SolidColorBrush(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(50, 50) + d * from, new Point(50, 50) + d * to); }
        var ink = Color.FromRgb(0x22, 0x24, 0x28); for (int i = 0; i < 12; i++) Hand(i / 12.0, i % 3 == 0 ? 30 : 33, 35, i % 3 == 0 ? 3 : 1.6, ink);
        var n = DateTime.Now; Hand((n.Hour % 12 + n.Minute / 60.0) / 12, 0, 20, 4.5, ink); Hand(n.Minute / 60.0, 0, 30, 3, ink); dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)), null, new Point(50, 50), 3, 3);
    });

    /// <summary>Gives an icon the same rounded-square outline as the others. Icons that already fill a square are only trimmed.</summary>
    public static ImageSource OnTile(System.Windows.Media.Imaging.BitmapSource s, int px)
    {
        int w = s.PixelWidth, h = s.PixelHeight; if (w < 8 || h < 8 || s.Format.BitsPerPixel != 32) return s;
        var b = new byte[w * h * 4]; s.CopyPixels(b, w * 4, 0); int l = w, t = h, r = -1, d = -1, solid = 0;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { if (b[(y * w + x) * 4 + 3] < 40) continue; solid++; if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > d) d = y; }
        if (r < 0) return s;
        double bw = r - l + 1, bh = d - t + 1, fill = solid / (bw * bh); bool square = fill > 0.9 && bw / bh is > 0.93 and < 1.07;
        var v = new DrawingVisual(); double m = px * 0.05, side = px - 2 * m; var tile = new Rect(m, m, side, side); double radius = side * 0.225;
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            var part = new System.Windows.Media.Imaging.CroppedBitmap(s, new Int32Rect(l, t, (int)bw, (int)bh));
            dc.PushClip(new RectangleGeometry(tile, radius, radius)); dc.DrawRectangle((Brush)Application.Current.Resources["Tile"], null, tile);
            double room = square ? side : side * 0.78, f = room / Math.Max(bw, bh), iw = bw * f, ih = bh * f; dc.DrawImage(part, new Rect(px / 2.0 - iw / 2, px / 2.0 - ih / 2, iw, ih));
        }
        return Render(v, px);
    }
    /// <summary>A very small copy, used for the blurred reflection. It is drawn flipped, so it fades out upwards here. The fade is part of the picture, because an OpacityMask
    /// needs a surface of its own for every icon in every frame; that was most of the work of moving along the dock.</summary>
    /// <summary>How much of an icon its reflection shows. The rest isn't drawn at all: even without a colour it would cost as much.</summary>
    public const double Seen = 0.28;
    public static ImageSource Soft(ImageSource s)
    {
        const int n = 14, rows = 24; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality); using (var dc = v.RenderOpen()) dc.DrawImage(s, new Rect(0, 0, n, n));
        var from = new byte[n * n * 4]; Render(v, n).CopyPixels(from, n * 4, 0); var to = new byte[n * rows * 4];
        for (int y = 0; y < rows; y++)
        {
            double at = 1 - Seen * (1 - (y + 0.5) / rows), strength = Math.Clamp((at - 1 + Seen) / Seen, 0, 1) * 0x70 / 255, row = Math.Clamp(at * n - 0.5, 0, n - 1); int up = (int)row, down = Math.Min(up + 1, n - 1); double part = row - up;
            for (int i = 0; i < n * 4; i++) to[y * n * 4 + i] = (byte)Math.Round((from[up * n * 4 + i] * (1 - part) + from[down * n * 4 + i] * part) * strength);
        }
        var o = System.Windows.Media.Imaging.BitmapSource.Create(n, rows, 96, 96, PixelFormats.Pbgra32, null, to, n * 4); o.Freeze(); return o;
    }
    private static System.Windows.Media.Imaging.BitmapSource Render(Visual v, int px) { var o = new System.Windows.Media.Imaging.RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32); o.Render(v); o.Freeze(); return o; }

    private static ImageSource Tile(string glyph) => Draw(dc =>
    {
        dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0x4C, 0x9B, 0xFF), Color.FromRgb(0x1F, 0x5F, 0xD0), 90), null, new Rect(5, 5, 90, 90), 20, 20);
        if (glyph.Length == 0) { for (int i = 0; i < 4; i++) dc.DrawRectangle(Brushes.White, null, new Rect(28 + i % 2 * 23, 28 + i / 2 * 23, 21, 21)); return; }
        var t = Text(glyph, 48, Brushes.White, Ui.Glyphs, FontWeights.Normal); Centre(dc, t, 50 - t.Height / 2);
    });
}

/// <summary>The dock's background. Its shape is changed in place, which needs neither layout nor drawing again.</summary>
internal sealed class Pill : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Pill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register("Edge", typeof(Brush), typeof(Pill), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly RectangleGeometry _inner = new(), _outer = new();
    private double _radius; public Pill(double radius) => Turn(radius);
    private void Turn(double radius) { if (_radius == radius) return; _radius = radius; _inner.RadiusX = _inner.RadiusY = radius - 1; _outer.RadiusX = _outer.RadiusY = radius - 0.5; }
    public void Place(double x, double y, double w, double h, double scale, double radius = 0)
    {
        if (radius > 0) Turn(radius);
        double Snap(double v) => Math.Round(v * scale) / scale; double l = Snap(x), t = Snap(y), wide = Math.Max(2, Snap(w)), high = Math.Max(2, Snap(h)); // whole pixels keep the edge sharp
        _inner.Rect = new Rect(l + 1, t + 1, wide - 2, high - 2); _outer.Rect = new Rect(l + 0.5, t + 0.5, wide - 1, high - 1);
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (Looks.On) { dc.DrawGeometry((Brush?)GetValue(FillProperty), new Pen((Brush?)GetValue(EdgeProperty), 1), _outer); return; } // both at once is cheaper, and there are several of them
        dc.DrawGeometry((Brush?)GetValue(FillProperty), null, _inner); dc.DrawGeometry(null, new Pen((Brush?)GetValue(EdgeProperty), 1), _outer);
    }
}
