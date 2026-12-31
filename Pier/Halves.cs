using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// After Pier has put a window into one half of a screen, the other half shows the remaining windows of that screen as live pictures, and the chosen one goes there. Windows draws the pictures.
/// It opens only after the user placed a window by key, menu or dragging, and exists only until a choice, Esc or a click elsewhere.
/// </summary>
internal sealed class Halves : Window
{
    private sealed class Tile { public Win Win = null!; public int Which; public IntPtr Thumb; public Size Real; public Rect At; public Border Box = null!; public TextBlock Name = null!; }
    private static Halves? _now;
    private readonly App _app; private readonly IntPtr _for, _hwnd; private readonly Native.MonitorInfo _mon; private readonly string _place; private readonly int _step; private readonly Native.RECT _area; private readonly List<Tile> _tiles; private readonly Canvas _names = new();
    private readonly bool _soft = Looks.On; private readonly Halo? _glow; private readonly Rims? _rings; private readonly Color _high, _ink; private readonly double _inset; private readonly IntPtr _shots;
    private readonly Pacer _pacer; private readonly Stopwatch _clock = new(); private IntPtr _desk; private Native.RECT _part; private double _length = 1; private Tile? _at, _chosen; private Action? _landed; private bool _ready, _done;

    /// <summary>The place across from a half, and its share: beside two thirds there is one third left.</summary>
    internal static (string Place, int Step)? Across(string place, int step) => place switch { "left" => ("right", Rest(step)), "right" => ("left", Rest(step)), "top" => ("bottom", Rest(step)), "bottom" => ("top", Rest(step)), _ => null };
    private static int Rest(int step) => step == 0 ? 0 : 3 - step;

    /// <summary>The window the choice belongs to. A key that places it again is meant for it, although Pier has the keyboard.</summary>
    public static IntPtr Beside => _now?._for ?? IntPtr.Zero;
    /// <summary>Closes it at once.</summary>
    /// <param name="back">The window that was placed gets the keyboard back.</param>
    public static void Leave(bool back = false) => _now?.End(back);

    /// <summary>Offers the other half, unless a window stands there already or there is none to choose.</summary>
    public static void Offer(App app, IntPtr h, string place, int step, Native.MonitorInfo mon)
    {
        Leave(); if (Across(place, step) is not var (other, rest) || app.Snap.Half(other, rest) is not var (x, y, w, t)) return; var area = Snapper.Area(x, y, w, t, mon.Work, app.Snap.Gap(mon)); int near = (int)(24 * mon.Scale);
        var all = app.Tracker.ByUse().Where(o => o.Handle != h && app.ScreenOf(o.Handle) == mon.Handle && Native.IsWindowVisible(o.Handle) && Places.Sizable(o.Handle) && !OnTop.Is(o.Handle) && !app.Stay.Has(o.Handle) && !app.Dropped(o.Handle)).Take(12).ToList();
        if (all.Find(o => !o.Minimized && Close(Snapper.Frame(o.Handle), area, near)) is { } there) { app.Pairs?.Join(h, place, there.Handle); return; } if (all.Count == 0 || !app.Settings.SnapAsk) return; app.Preview.Dismiss(); new Halves(app, h, other, rest, area, mon, all).Open();
    }
    private static bool Close(Native.RECT a, Native.RECT b, int by) => Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by;

    private Halves(App app, IntPtr h, string place, int step, Native.RECT area, Native.MonitorInfo mon, List<Win> all)
    {
        _app = app; _for = h; _place = place; _step = step; _area = area; _mon = mon; _pacer = new Pacer(Frame); double k = mon.Scale;
        Title = "Pier Halves"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C)); AutomationProperties.SetName(this, L.T("Choose a window for the other half"));
        var head = Ui.Label("Choose a window for the other half", 13); head.Foreground = new SolidColorBrush(Color.FromArgb(0xC8, 255, 255, 255)); head.TextAlignment = TextAlignment.Center; head.TextWrapping = TextWrapping.Wrap; head.Width = Math.Max(40, area.Width / k - 32); Canvas.SetLeft(head, 16); Canvas.SetTop(head, 16); _names.Children.Add(head); Content = _names;
        if (_soft) // a sheet of glass within the half, and the pictures in a window of their own above it
        {
            Content = null; _inset = 10; AllowsTransparency = true; _high = Looks.High(app.Settings); _ink = Looks.Night("Panel", _high); Background = Brushes.Transparent; head.FontWeight = FontWeights.SemiBold; head.FontSize = 14; head.Foreground = Brushes.White; Canvas.SetTop(head, 30); _names.Children.Add(_glow = new Halo(_high, Looks.R(16).TopLeft, !Motion.Simple));
            var sheet = new Border { Margin = new Thickness(_inset), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Looks.Night("DockEdge", _high)), CornerRadius = new CornerRadius(26) }.Glassy(); sheet.Background = new SolidColorBrush(Glass.For(app.Settings) ? Looks.Night("Sheet", _high) : _ink); Content = new Grid { Children = { sheet, _names } };
        }
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd, false); int round = _soft ? 1 : 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4); Ui.Put(_hwnd, area.Left, area.Top, area.Width, area.Height); _shots = _hwnd; if (_soft && (_rings = Rims.Over(_hwnd, area, k, true)) != null) { _shots = _rings.Pictures; _rings.Fade(false); }
        var desk = Native.FindWindowW("Progman", null); if (!_soft && Native.GetWindowRect(desk, out var r) && Native.DwmRegisterThumbnail(_hwnd, desk, out _desk) == 0) _part = new Native.RECT { Left = area.Left - r.Left, Top = area.Top - r.Top, Right = area.Right - r.Left, Bottom = area.Bottom - r.Top }; else _desk = IntPtr.Zero;
        _tiles = all.Select(Make).ToList(); Arrange(); PreviewKeyDown += OnKey; MouseLeftButtonUp += (_, _) => End(true); MouseRightButtonUp += (_, _) => End(true); Closing += (_, _) => End(false);
    }
    private Tile Make(Win win)
    {
        var t = new Tile { Win = win, Which = _names.Children.Count }; string title = win.Title; Native.SIZE s = default; if (Native.DwmRegisterThumbnail(_shots, win.Handle, out t.Thumb) != 0) t.Thumb = IntPtr.Zero; else Native.DwmQueryThumbnailSourceSize(t.Thumb, out s);
        if (s.W < 1 || s.H < 1) { var r = _app.Place(win.Handle); s = new Native.SIZE { W = Math.Max(160, r.Width), H = Math.Max(100, r.Height) }; } t.Real = new Size(s.W, s.H);
        var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0) }; Load(icon, win.App, _mon.Scale); var name = new TextBlock { Text = title, FontSize = 12.5, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { Height = Label - 6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 4, 0), Children = { icon, name } }; t.Name = name; if (_soft) { row.HorizontalAlignment = HorizontalAlignment.Center; row.Margin = new Thickness(6, 0, 6, 4); name.Opacity = 0.7; }
        var b = t.Box = Ui.Button(row, () => Choose(t), new Thickness(0), _soft ? 22 : 9); b.BorderThickness = new Thickness(2.5); b.BorderBrush = Brushes.Transparent; b.Focusable = true; b.FocusVisualStyle = null; AutomationProperties.SetName(b, title + ", " + win.App.Name);
        b.GotKeyboardFocus += (_, _) => Pick(t); b.MouseMove += (_, _) => { if (_ready && !Rests()) Pick(t); }; _names.Children.Add(b); return t;
    }
    /// <summary>The pointer is still where it was when this opened: pictures that come up under it look like a movement, and Enter would choose the wrong one.</summary>
    private bool Rests() { if (_moved || Native.GetCursorPos(out var p) && p.X == _rest.X && p.Y == _rest.Y) return !_moved; _moved = true; return false; }
    private Native.POINT _rest; private bool _moved;
    private static async void Load(Image im, AppEntry a, double k) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(im.Width * k));

    private const double Label = 32;
    private void Arrange()
    {
        double k = _mon.Scale; var shown = _tiles.Where(t => t.Thumb != IntPtr.Zero || Native.IsWindow(t.Win.Handle)).ToList(); var spots = Overview.Arrange(shown.Select(t => t.Real).ToList(), _soft ? new Rect((24 + _inset) * k, 72 * k, Math.Max(1, _area.Width - (48 + 2 * _inset) * k), Math.Max(1, _area.Height - (92 + 2 * _inset) * k)) : new Rect(22 * k, 56 * k, Math.Max(1, _area.Width - 44 * k), Math.Max(1, _area.Height - 78 * k)), k); if (spots.Count < shown.Count) return;
        for (int i = 0; i < shown.Count; i++) { var t = shown[i]; var (pic, slot) = spots[i]; t.At = pic; double x = pic.Left + pic.Width / 2 - slot / 2; t.Box.Width = slot / k + 14; t.Box.Height = pic.Height / k + Label + 9; Canvas.SetLeft(t.Box, x / k - 7); Canvas.SetTop(t.Box, pic.Top / k - 7); if (_soft) { t.Box.Width += 6; t.Box.Height += 6; Canvas.SetLeft(t.Box, x / k - 10); Canvas.SetTop(t.Box, pic.Top / k - 10); } }
    }
    private void Open()
    {
        _now = this; Native.GetCursorPos(out _rest); _app.Tracker.Changed += Look; Draw(0); Show(); _rings?.Show(); Native.TakeKeyboard(_hwnd); Activate(); Deactivated += (_, _) => Dispatcher.BeginInvoke(() => { if (_ready && _chosen == null && Native.GetForegroundWindow() != _hwnd) End(false); });
        _tiles[0].Box.Focus(); _ready = true; Run(0.18, null);
    }
    /// <summary>A window came or went. One that has gone leaves its place empty, so that nothing moves under the pointer.</summary>
    private void Look()
    {
        if (_done || _chosen != null) return; if (!Native.IsWindow(_for)) { End(false); return; }
        foreach (var t in _tiles.Where(t => !Native.IsWindow(t.Win.Handle)).ToList()) { if (t.Thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(t.Thumb); _names.Children.Remove(t.Box); _rings?.Hide(t.Which); _tiles.Remove(t); if (_at == t) { _at = null; _glow?.Under(null); } } if (_tiles.Count == 0) End(true); else if (_at == null) _tiles[0].Box.Focus();
    }

    // ---- movement ---------------------------------------------------------------------------------------------

    private void Run(double seconds, Action? landed)
    {
        _landed = landed; _length = seconds * Motion.Length / _app.Settings.AnimationSpeed; if (Power.Read().Saver) { Arrive(); return; } _clock.Restart(); _pacer.Limit = Motion.Rate(); _pacer.Start();
    }
    private void Frame() { double t = _clock.Elapsed.TotalSeconds / _length; if (t >= 1) Arrive(); else Draw(1 - Math.Pow(1 - t, 3)); }
    /// <summary>The round frame of a picture that stands still.</summary>
    private void Ring(Tile t) { if (_rings == null || t.Thumb == IntPtr.Zero) return; double x = Math.Round(t.At.X), y = Math.Round(t.At.Y); _rings.Put(t.Which, x, y, Math.Round(t.At.Right) - x, Math.Round(t.At.Bottom) - y, t == _at ? _high : _ink); }
    private void Arrive() { _pacer.Stop(); Draw(1); if (_rings != null && _chosen == null && !_done) { foreach (var t in _tiles) Ring(t); _rings.Fade(true); } var next = _landed; _landed = null; next?.Invoke(); }
    /// <summary>At first the pictures come up, and after a choice that one grows until it fills the half, while the others go.</summary>
    private void Draw(double t)
    {
        if (_done) return; if (_desk != IntPtr.Zero && (_chosen != null || t is 0 or 1 || !_drawn)) { _drawn = t == 1; var d = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Dest = new Native.RECT { Right = _area.Width, Bottom = _area.Height }, Source = _part, Opacity = 95, Visible = true }; Native.DwmUpdateThumbnailProperties(_desk, ref d); }
        foreach (var x in _tiles)
        {
            if (x.Thumb == IntPtr.Zero) continue; Rect r = x.At; double fade = _chosen == null ? t : x == _chosen ? 1 : 1 - t;
            if (_chosen == null) { double by = 0.05 * (1 - t); r.Inflate(-r.Width * by, -r.Height * by); } else if (x == _chosen) { var to = new Rect(0, 0, _area.Width, _area.Height); r = new Rect(r.X + (to.X - r.X) * t, r.Y + (to.Y - r.Y) * t, r.Width + (to.Width - r.Width) * t, r.Height + (to.Height - r.Height) * t); }
            var p = new Native.THUMBPROPS { Flags = 1 | 4 | 8, Opacity = (byte)Math.Round(255 * fade), Visible = fade > 0, Dest = new Native.RECT { Left = (int)Math.Round(r.Left), Top = (int)Math.Round(r.Top), Right = (int)Math.Round(r.Right), Bottom = (int)Math.Round(r.Bottom) } }; Native.DwmUpdateThumbnailProperties(x.Thumb, ref p);
        }
    }
    private bool _drawn;

    // ---- choosing ---------------------------------------------------------------------------------------------

    private void Pick(Tile t)
    {
        if (_at == t || _chosen != null) return; if (_soft) { var was = _at; _at = t; _glow!.Under(t.Box, _rings); if (was != null) { was.Name.Opacity = 0.7; was.Name.FontWeight = FontWeights.Normal; Ring(was); } t.Name.Opacity = 1; t.Name.FontWeight = FontWeights.SemiBold; Ring(t); return; }
        if (_at != null) _at.Box.BorderBrush = Brushes.Transparent; _at = t; t.Box.SetResourceReference(Border.BorderBrushProperty, "Accent");
    }
    private void OnKey(object s, KeyEventArgs e)
    {
        var k = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true; if (_chosen != null) return;
        switch (k)
        {
            case Key.Escape: End(true); break; case Key.Enter or Key.Space: if (_at != null && !e.IsRepeat) Choose(_at); break;
            case Key.Right: Go(1, 0); break; case Key.Left: Go(-1, 0); break; case Key.Down: Go(0, 1); break; case Key.Up: Go(0, -1); break;
            case Key.Tab: int n = _tiles.Count, i = _at == null ? -1 : _tiles.IndexOf(_at); _tiles[((i + (Ui.Held.HasFlag(ModifierKeys.Shift) ? -1 : 1)) % n + n) % n].Box.Focus(); break;
        }
    }
    private void Go(int x, int y)
    {
        if (_at == null) return; static Point Mid(Tile t) => new(t.At.X + t.At.Width / 2, t.At.Y + t.At.Height / 2); var from = Mid(_at); double Way(Tile t) { var d = Mid(t) - from; double along = d.X * x + d.Y * y, aside = Math.Abs(d.X * y) + Math.Abs(d.Y * x); return along <= 1 || aside > along * 3 ? double.MaxValue : along + 2 * aside; }
        if (_tiles.Where(t => t != _at).MinBy(Way) is { } next && Way(next) < double.MaxValue) next.Box.Focus();
    }
    private async void Choose(Tile t)
    {
        if (_done || _chosen != null || !Native.IsWindow(t.Win.Handle)) return; _chosen = t; _app.Tracker.Changed -= Look; _names.Visibility = Visibility.Hidden; _rings?.Fade(false); var flight = new TaskCompletionSource(); Lift(t); Run(0.18, flight.SetResult);
        var h = t.Win.Handle; _app.Hush(900); bool aside = _app.PutAside(h); if (aside && _app.StageOn(_mon.Handle) is { } stage) await stage.Bring(new List<Win> { t.Win }); else if (t.Win.Minimized) { t.Win.Activate(); for (int i = 0; i < 25 && Native.IsIconic(h); i++) await Task.Delay(20); }
        if (Native.IsWindow(h)) { await _app.Snap.Place(h, _place, _mon, _step); if (!_done) t.Win.Activate(); if (Across(_place, _step) is var (mine, _)) _app.Pairs?.Join(_for, mine, h); } await flight.Task; End(false); // below the picture, unseen
    }
    /// <summary>Its picture above the others: the one registered last is on top.</summary>
    private void Lift(Tile t) { var old = t.Thumb; if (old == IntPtr.Zero || Native.DwmRegisterThumbnail(_shots, t.Win.Handle, out var top) != 0) return; t.Thumb = top; Draw(0); Native.DwmUnregisterThumbnail(old); }

    private async void End(bool back)
    {
        if (_done) return; _done = true; if (_now == this) _now = null; _app.Tracker.Changed -= Look; _pacer.Stop(); _landed = null; if (back && Native.IsWindow(_for) && !Native.IsIconic(_for)) Native.SetForegroundWindow(_for);
        foreach (var t in _tiles) if (t.Thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(t.Thumb); if (_desk != IntPtr.Zero) Native.DwmUnregisterThumbnail(_desk); _rings?.Dispose(); _app.Used();
        Content = null; if (_shutting) return; Native.SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 1, 1, 0x16); await Ui.Drain(this); if (!_shutting) base.Close();
    }
    private bool _shutting; protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _shutting = true; base.OnClosing(e); }
    /// <summary>For --snapshot, which can't show the live pictures.</summary>
    internal static (Window Window, Action Close)? Demo(App app)
    {
        var mon = Native.Monitors().First(m => m.Primary); if (app.Tracker.ByUse() is not { Count: > 0 } all || app.Snap.Half("right", 0) is not var (x, y, w, t)) return null; var o = new Halves(app, all[0].Handle, "right", 0, Snapper.Area(x, y, w, t, mon.Work, app.Snap.Gap(mon)), mon, all) { ShowActivated = false }; o.Show(); o.Pick(o._tiles[0]); return (o, () => o.End(false));
    }
}
