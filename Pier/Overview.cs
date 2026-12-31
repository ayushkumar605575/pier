using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// All open windows at a glance: each flies from its place into a grid of live pictures, and the chosen one flies back. One pane covers each screen that has windows; the first has the keyboard
/// until another is clicked. Windows draws the pictures, also during the flight, so WPF draws only the names, and only when they change. Nothing exists while it is closed.
/// </summary>
internal sealed class Overview
{
    /// <summary>One window. The places are in pixels of its pane.</summary>
    private sealed class Tile
    {
        public Win Win = null!; public Pane On = null!; public IntPtr Thumb; public Size Real; public Rect From, To, Now; public double FromFade, ToFade = 1, Fade; public bool Gone, Seen = true;
        public Border Box = null!, Shut = null!; public Border? Pill; public TextBlock Name = null!; public string Words = "";
    }
    private sealed class Pane : Window
    {
        public readonly Native.MonitorInfo Mon; public readonly IntPtr Hwnd; public readonly Canvas Names = new() { Visibility = Visibility.Hidden }; public readonly List<Tile> Tiles = new(); public IntPtr Desk; public bool Shutting; private Native.RECT _part; public Halo? Glow; public Rims? Rings;
        public double K => Mon.Scale;
        public Pane(Native.MonitorInfo mon, bool keys)
        {
            Mon = mon; Title = "Pier Overview"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = keys; Topmost = true; UseLayoutRounding = true; Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C));
            AutomationProperties.SetName(this, L.T("Show all windows")); var root = new Grid(); if (LaunchpadWindow.Wallpaper() is { } wall) root.Children.Add(new Image { Source = wall, Stretch = Stretch.UniformToFill }); root.Children.Add(Names); Content = root;
            Hwnd = Ui.Handle(this); Native.MakeOverlay(Hwnd, false); Ui.Put(Hwnd, mon.Bounds.Left, mon.Bounds.Top, mon.Bounds.Width, mon.Bounds.Height);
            // The desktop itself, as it is, below the pictures: it fades into the dark background and back, so nothing flashes.
            var desk = Native.FindWindowW("Progman", null); if (Native.GetWindowRect(desk, out var r) && Native.DwmRegisterThumbnail(Hwnd, desk, out Desk) == 0) _part = new Native.RECT { Left = mon.Bounds.Left - r.Left, Top = mon.Bounds.Top - r.Top, Right = mon.Bounds.Right - r.Left, Bottom = mon.Bounds.Bottom - r.Top }; else Desk = IntPtr.Zero;
        }
        public void Desktop(double fade)
        {
            if (Desk == IntPtr.Zero) return; var p = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Dest = new Native.RECT { Right = Mon.Bounds.Width, Bottom = Mon.Bounds.Height }, Source = _part, Opacity = (byte)(255 * fade), Visible = fade > 0 }; Native.DwmUpdateThumbnailProperties(Desk, ref p);
        }
    }

    private static Overview? _now;
    private readonly App _app; private readonly List<Pane> _panes = new(); private readonly List<Tile> _tiles; private readonly IntPtr _before = Native.GetForegroundWindow(); private readonly Pacer _pacer; private readonly Stopwatch _clock = new();
    private readonly TextBlock _line = new() { FontSize = 13, Foreground = White(0.7), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; private string _text = ""; private Tile? _at; private bool _closing, _ended, _ready; private double _length, _desk = 1, _deskFrom = 1, _deskTo; private Native.POINT _pointer; private Action? _landed;
    private readonly bool _soft = Looks.On; private readonly Color _high, _ink;
    private bool Finds => _app.Settings.SwitchFind; private bool Acts => _app.Settings.SwitchActs; private Pane Main => _panes[0];
    private static Brush White(double strength) => new SolidColorBrush(Color.FromArgb((byte)(strength * 255), 255, 255, 255));

    /// <summary>Opens it, or closes the one that is open.</summary>
    /// <param name="action">The action it was opened by: its key also closes it.</param>
    /// <param name="only">Only these windows, all on the screen in use.</param>
    /// <param name="screen">Only the windows of this screen.</param>
    public static void Toggle(App app, string action, Native.MonitorInfo use, List<Win>? only = null, IntPtr screen = default)
    {
        if (_now is { } open) { open.Finish(null); return; }
        var mons = Native.Monitors(); var at = mons.Find(m => m.Handle == use.Handle) ?? mons.First(m => m.Primary); var all = app.Tracker.ByUse(); if (only != null) all.RemoveAll(w => !only.Contains(w)); if (screen != IntPtr.Zero) all.RemoveAll(w => app.ScreenOf(w.Handle) != screen);
        all.RemoveAll(w => app.Dropped(w.Handle) || w.Minimized && only == null && !app.Settings.OverviewSmall && !app.PutAside(w.Handle));
        if (all.Count == 0) { Osd.Message("\uE737", L.T(screen == IntPtr.Zero ? "No windows are open" : "No windows are open on this screen"), null); return; }
        bool apart = only == null && app.Settings.OverviewApart; app.Preview.Dismiss(); _now = new Overview(app, at, apart ? w => mons.Find(m => m.Handle == app.ScreenOf(w.Handle)) ?? at : _ => at, all); _now.Open(action);
    }
    /// <summary>At once and without movement: the screens have changed, or Pier is quitting.</summary>
    public static void Leave() => _now?.Finish(null, false, true);
    /// <summary>For --snapshot, which can't show the live pictures: only Windows draws those.</summary>
    internal static (Window Window, Action Close) Demo(App app) { var at = Native.Monitors().First(m => m.Primary); var o = new Overview(app, at, _ => at, app.Tracker.ByUse()); o.Main.ShowActivated = false; o.Main.Show(); o.Land(); o.Pick(o._tiles[0]); return (o.Main, () => o.Finish(null, false, true)); }

    private Overview(App app, Native.MonitorInfo use, Func<Win, Native.MonitorInfo> home, List<Win> all)
    {
        _app = app; _pacer = new Pacer(Frame); if (_soft) { _high = Looks.High(app.Settings); _ink = Looks.Night("Panel", _high); } Native.GetCursorPos(out _pointer); var homes = all.Select(home).ToList(); var first = homes.Find(m => m.Handle == use.Handle) ?? homes[0]; // the keyboard goes to the screen in use, if it has windows
        foreach (var m in homes.OrderByDescending(m => m == first).DistinctBy(m => m.Handle)) _panes.Add(new Pane(m, _panes.Count == 0));
        if (_soft) foreach (var p in _panes) p.Names.Children.Add(p.Glow = new Halo(_high, Looks.R(16).TopLeft, !Motion.Simple));
        _tiles = all.Select((w, i) => Make(w, _panes.Find(p => p.Mon.Handle == homes[i].Handle)!)).ToList();
        // What was registered last lies on top. So the pictures come in the order in which the windows lie, from the back to the front: they start exactly like the screen before.
        var stack = new List<IntPtr>(); Native.EnumWindows((h, _) => { stack.Add(h); return true; }, IntPtr.Zero); foreach (var t in _tiles.OrderBy(t => t.Win.Minimized ? 0 : 1).ThenByDescending(t => stack.IndexOf(t.Win.Handle))) Register(t);
        foreach (var p in _panes) { p.PreviewMouseMove += (_, _) => Moved(); p.MouseLeftButtonUp += (_, _) => Finish(null); p.MouseRightButtonUp += (_, _) => Finish(null); p.Closing += (_, _) => { p.Shutting = true; Finish(null, false, true); }; }
        Main.Names.Children.Add(_line); _line.Width = Math.Max(200, Main.Mon.Bounds.Width / Main.K - 160); Canvas.SetLeft(_line, 80); Canvas.SetTop(_line, Main.Mon.Bounds.Height / Main.K - 46); AutomationProperties.SetLiveSetting(_line, AutomationLiveSetting.Polite); Tell();
        Seek(); foreach (var t in _tiles) Start(t);
    }
    private void Open(string action)
    {
        _app.BindKeys(action); // the arrow keys may belong to other shortcuts; those wait until this is closed
        foreach (var p in _panes)
        {
            p.PreviewKeyDown += (_, e) => { e.Handled = true; Press(e, e.Key == Key.System ? e.SystemKey : e.Key); }; p.Deactivated += (_, _) => p.Dispatcher.BeginInvoke(Left);
            p.TextInput += (_, e) => { if (!Finds || _closing || e.Text.Length == 0 || char.IsControl(e.Text[0])) return; e.Handled = true; Find(_text + e.Text); };
        }
        var m = Main; _app.Tracker.Changed += Look; Draw(0); foreach (var p in Enumerable.Reverse(_panes)) p.Show(); // the pictures already stand where the windows are
        Native.TakeKeyboard(m.Hwnd); m.Activate(); m.Focus(); _ready = true; Pick(_tiles.Find(t => t.Win.Handle == _app.Tracker.Main(_before)) ?? _tiles[0]); Run(0.26, Land);
    }
    /// <summary>The user went on to another window. A click on another pane takes the keyboard from this one, too, and isn't that.</summary>
    private void Left() { if (_ready && !_closing && Native.GetForegroundWindow() is var h && _panes.TrueForAll(p => p.Hwnd != h)) Finish(null, false, true); }
    /// <summary>The pictures have arrived, and their names appear.</summary>
    private void Land() { foreach (var p in _panes) p.Names.Visibility = Visibility.Visible; Ring(); }
    /// <summary>Round frames around the pictures, in the look "Soft": only while they stand still.</summary>
    private void Ring()
    {
        if (!_soft || _closing) return; foreach (var p in _panes)
        {
            if (p.Rings == null) { p.Rings = Rims.Over(p.Hwnd, p.Mon.Bounds, p.K, false); if (p.Rings == null) return; p.Rings.Fade(false); p.Rings.Show(); }
            foreach (var t in p.Tiles) Ring(t); p.Rings.Fade(true);
        }
    }
    private void Ring(Tile t) { int i = t.On.Tiles.IndexOf(t); if (t.Seen && t.Thumb != IntPtr.Zero) t.On.Rings?.Put(i, Math.Round(t.To.X), Math.Round(t.To.Y), Math.Round(t.To.Right) - Math.Round(t.To.X), Math.Round(t.To.Bottom) - Math.Round(t.To.Y), t == _at ? _high : _ink); else t.On.Rings?.Hide(i); }

    private Tile Make(Win win, Pane on)
    {
        var t = new Tile { Win = win, On = on }; string title = win.Title; t.Words = title + ", " + win.App.Name;
        var icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0) }; Load(icon, win.App, on.K); t.Name = new TextBlock { Text = title, FontSize = 12.5, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        t.Shut = Ui.Button(new TextBlock { Text = "\uE711", FontFamily = Ui.Glyphs, FontSize = 10, Foreground = Brushes.White }, () => Shut(t), new Thickness(6)); t.Shut.ToolTip = L.T("Close"); t.Shut.Visibility = Visibility.Hidden; t.Shut.VerticalAlignment = VerticalAlignment.Center;
        var row = new Grid { Height = Label - 6, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { icon, t.Name, t.Shut } }; Grid.SetColumn(t.Name, 1); Grid.SetColumn(t.Shut, 2);
        FrameworkElement line = row; if (_soft) { row.Children.Clear(); t.Shut.Visibility = Visibility.Collapsed; t.Shut.Margin = new Thickness(5, 0, -7, 0); DockPanel.SetDock(t.Shut, Dock.Right); line = t.Pill = Looks.Named(_app.Settings, new DockPanel { Children = { icon, t.Shut, t.Name } }); line.Height = Label - 5; line.VerticalAlignment = VerticalAlignment.Bottom; line.Margin = new Thickness(0, 0, 0, 5); }
        t.Box = Ui.Button(line, () => { _clicked = true; Finish(t); }, new Thickness(0), _soft ? 22 : 9); t.Box.BorderThickness = new Thickness(2.5); t.Box.BorderBrush = Brushes.Transparent; AutomationProperties.SetName(t.Box, t.Words);
        t.Box.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Shut(t); } }; t.Box.MouseRightButtonUp += (_, e) => e.Handled = true;
        on.Names.Children.Add(t.Box); on.Tiles.Add(t); if (win.Minimized && !_app.PutAside(win.Handle)) Faint(t); return t;
    }
    private static async void Load(Image im, AppEntry a, double k) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(im.Width * k));
    /// <summary>A minimized window: its name is paler. Those that Stage Manager put aside aren't meant.</summary>
    private static void Faint(Tile t) { t.Name.Opacity = 0.55; AutomationProperties.SetName(t.Box, t.Words + ", " + L.T("minimized")); }
    private void Register(Tile t)
    {
        if (Native.DwmRegisterThumbnail(t.On.Hwnd, t.Win.Handle, out t.Thumb) != 0) t.Thumb = IntPtr.Zero; Native.SIZE s = default; if (t.Thumb != IntPtr.Zero) Native.DwmQueryThumbnailSourceSize(t.Thumb, out s);
        if (s.W < 1 || s.H < 1) { var r = _app.Place(t.Win.Handle); s = new Native.SIZE { W = Math.Max(160, r.Width), H = Math.Max(100, r.Height) }; } t.Real = new Size(s.W, s.H);
    }
    /// <summary>Where the window is on the screen, in pixels of the pane, or null if it can't be seen there.</summary>
    private static Rect? Place(Tile t) { var f = Snapper.Frame(t.Win.Handle); return t.Win.Minimized || f.Left < -30000 || f.Width < 1 || f.Height < 1 ? null : Px(f, t.On); }
    private static Rect Px(Native.RECT r, Pane on) => new(r.Left - on.Mon.Bounds.Left, r.Top - on.Mon.Bounds.Top, Math.Max(1, r.Width), Math.Max(1, r.Height));
    private static Rect Smaller(Rect r) { r.Inflate(-r.Width * 0.06, -r.Height * 0.06); return r; }
    private static void Start(Tile t) { var from = Place(t); t.From = t.Now = from ?? Smaller(t.To); t.FromFade = t.Fade = from == null ? 0 : 1; }

    // ---- where the pictures stand -----------------------------------------------------------------------------

    private const double Label = 32, Gap = 26, Narrow = 130, Wide = 2.4 /* a window wider than this gets a lower picture instead */;
    /// <summary>
    /// Rows with the largest pictures that fit, in the order given, and the room for each name below. All pictures of the overview have the same height, except for windows that are lower themselves:
    /// none is shown larger than it is. All in pixels. Without Windows calls, so that it can be tried on its own.
    /// </summary>
    internal static List<(Rect Picture, double Slot)> Arrange(IReadOnlyList<Size> sizes, Rect room, double k)
    {
        int n = sizes.Count; var best = new List<(Rect, double)>(); if (n == 0) return best; double narrow = Math.Clamp(Math.Sqrt(room.Width * room.Height / n) * 0.7, 36 * k, Narrow * k) /* closer together with very many windows */, gap = Math.Min(Gap * k, narrow / 5), label = Label * k, most = -1; var wide = sizes.Select(s => s.Width / s.Height).ToArray(); double total = wide.Sum(w => Math.Clamp(w, 0.5, Wide));
        Size Picture(int i, double h) { double w = Math.Min(Math.Min(h, sizes[i].Height) * wide[i], h * Wide); return new Size(w, w / wide[i]); }
        for (int rows = 1; rows <= n; rows++)
        {
            var lines = new List<List<int>>(); double sum = 0; int was = -1; for (int i = 0; i < n; i++) { double w = Math.Clamp(wide[i], 0.5, Wide); int at = Math.Min(rows - 1, (int)((sum + w / 2) / total * rows)); sum += w; if (at != was) { lines.Add(new()); was = at; } lines[^1].Add(i); }
            double low = 1, high = Math.Min(room.Height * 0.8, (room.Height - gap * (lines.Count - 1)) / lines.Count - label); if (high <= low) break;
            bool Fits(double h) => lines.All(l => l.Sum(i => Math.Max(narrow, Picture(i, h).Width)) + gap * (l.Count - 1) <= room.Width); if (!Fits(low)) continue;
            if (Fits(high)) low = high; else for (int s = 0; s < 24; s++) { double mid = (low + high) / 2; if (Fits(mid)) low = mid; else high = mid; }
            double area = Enumerable.Range(0, n).Sum(i => { var p = Picture(i, low); return p.Width * p.Height; }); if (area <= most) continue; most = area; best = new(new (Rect, double)[n]);
            double all = lines.Sum(l => l.Max(i => Picture(i, low).Height) + label) + gap * (lines.Count - 1), y = room.Top + Math.Max(0, (room.Height - all) / 2);
            foreach (var l in lines)
            {
                double tall = l.Max(i => Picture(i, low).Height), x = room.Left + (room.Width - l.Sum(i => Math.Max(narrow, Picture(i, low).Width)) - gap * (l.Count - 1)) / 2;
                foreach (int i in l) { var p = Picture(i, low); double slot = Math.Max(narrow, p.Width); best[i] = (new Rect(x + (slot - p.Width) / 2, y + tall - p.Height, p.Width, p.Height), slot); x += slot + gap; }
                y += tall + label + gap;
            }
        }
        return best;
    }
    /// <summary>Gives each window that is shown its place: all of them, or those that contain the words typed.</summary>
    private void Seek()
    {
        foreach (var p in _panes)
        {
            foreach (var t in p.Tiles) { t.Seen = !t.Gone && KeySwitcher.Matches(t.Words, _text); t.Box.Visibility = t.Seen ? Visibility.Visible : Visibility.Collapsed; }
            double k = p.K; var shown = p.Tiles.Where(t => t.Seen).ToList(); var spots = Arrange(shown.Select(t => t.Real).ToList(), new Rect(48 * k, 56 * k, p.Mon.Bounds.Width - 96 * k, p.Mon.Bounds.Height - 116 * k), k); if (spots.Count < shown.Count) continue; // a screen too small for any
            for (int i = 0; i < shown.Count; i++)
            {
                var (t, (pic, slot)) = (shown[i], spots[i]); t.From = t.Now; t.FromFade = t.Fade; t.To = pic; t.ToFade = 1; if (t.Fade == 0) t.From = Smaller(pic); double x = pic.Left + pic.Width / 2 - slot / 2;
                t.Box.Width = slot / k + 14; t.Box.Height = pic.Height / k + Label + 9; Canvas.SetLeft(t.Box, x / k - 7); Canvas.SetTop(t.Box, pic.Top / k - 7); if (_soft) { t.Box.Width += 6; t.Box.Height += 12; Canvas.SetLeft(t.Box, x / k - 10); Canvas.SetTop(t.Box, pic.Top / k - 10); }
            }
            foreach (var t in p.Tiles.Where(t => !t.Seen)) { t.From = t.To = t.Now; t.FromFade = t.ToFade = t.Fade = 0; }
        }
        if (_at is not { Seen: true }) Pick(_tiles.Find(t => t.Seen)); else _at.On.Glow?.Under(_at.Box);
    }

    // ---- movement ---------------------------------------------------------------------------------------------

    private void Run(double seconds, Action? landed)
    {
        foreach (var p in _panes) p.Rings?.Fade(false); _landed = landed; _length = seconds * Motion.Length / _app.Settings.AnimationSpeed; if (Power.Read().Saver) { Arrive(); return; } _clock.Restart(); _pacer.Limit = Motion.Rate(); _pacer.Start();
    }
    private void Frame() { double t = _clock.Elapsed.TotalSeconds / _length; if (t >= 1) Arrive(); else Draw(1 - Math.Pow(1 - t, 3)); }
    private void Arrive() { _pacer.Stop(); Draw(1); foreach (var t in _tiles) { t.From = t.To; t.FromFade = t.ToFade; } _deskFrom = _deskTo; var next = _landed; _landed = null; next?.Invoke(); if (next == null) Ring(); }
    private void Draw(double t)
    {
        if (_ended) return; _desk = _deskFrom + (_deskTo - _deskFrom) * t; foreach (var p in _panes) p.Desktop(_desk);
        foreach (var x in _tiles)
        {
            if (x.Thumb == IntPtr.Zero) continue; x.Now = new Rect(x.From.X + (x.To.X - x.From.X) * t, x.From.Y + (x.To.Y - x.From.Y) * t, x.From.Width + (x.To.Width - x.From.Width) * t, x.From.Height + (x.To.Height - x.From.Height) * t); x.Fade = x.FromFade + (x.ToFade - x.FromFade) * t;
            var p = new Native.THUMBPROPS { Flags = 1 | 4 | 8, Opacity = (byte)Math.Round(255 * x.Fade), Visible = x.Fade > 0 && !x.Gone, Dest = new Native.RECT { Left = (int)Math.Round(x.Now.Left), Top = (int)Math.Round(x.Now.Top), Right = (int)Math.Round(x.Now.Right), Bottom = (int)Math.Round(x.Now.Bottom) } }; Native.DwmUpdateThumbnailProperties(x.Thumb, ref p);
        }
    }

    // ---- choosing ---------------------------------------------------------------------------------------------

    private bool _clicked; // then the pointer is where the user wants it
    private void Pick(Tile? t)
    {
        if (t == _at || _closing) return; if (_soft) { var was = _at; _at = t; foreach (var p in _panes) p.Glow?.Under(t?.On == p ? t.Box : null, _landed == null && _ready ? p.Rings : null); if (was != null) Light(was, false); if (t != null) Light(t, true); return; }
        if (_at != null) { _at.Box.BorderBrush = Brushes.Transparent; _at.Shut.Visibility = Visibility.Hidden; } _at = t; if (t == null) return; t.Box.SetResourceReference(Border.BorderBrushProperty, "Accent"); t.Shut.Visibility = Visibility.Visible;
    }
    private void Light(Tile t, bool on)
    {
        var ink = new SolidColorBrush(on ? (Color)ColorConverter.ConvertFromString(Looks.Ink(_high)) : Colors.White); t.Name.Foreground = ink; ((TextBlock)t.Shut.Child).Foreground = ink; t.Shut.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (_landed == null && _ready) Ring(t);
        var p = _ink; p.A = 0xB4; t.Pill!.Background = new SolidColorBrush(on ? _high : p);
    }
    /// <summary>The window under the pointer is the chosen one, but only once the pointer has moved: pictures that come to rest under it don't count.</summary>
    private void Moved() { if (!Native.GetCursorPos(out var p) || Math.Abs(p.X - _pointer.X) + Math.Abs(p.Y - _pointer.Y) < 3) return; _pointer = p; if (_tiles.Find(t => t.Seen && t.Box.IsMouseOver) is { } over) Pick(over); }
    /// <summary>The nearest one in this direction, also on the other screen.</summary>
    private void Go(int x, int y)
    {
        if (_at == null) return; static Point Mid(Tile t) => new(t.On.Mon.Bounds.Left + t.To.X + t.To.Width / 2, t.On.Mon.Bounds.Top + t.To.Y + t.To.Height / 2); var from = Mid(_at); double Way(Tile t) { var d = Mid(t) - from; double along = d.X * x + d.Y * y, aside = Math.Abs(d.X * y) + Math.Abs(d.Y * x); return along <= 1 || aside > along * 3 ? double.MaxValue : along + 2 * aside; }
        if (_tiles.Where(t => t.Seen && t != _at).MinBy(Way) is { } next && Way(next) < double.MaxValue) Pick(next);
    }
    private void Step(int by) { var all = _panes.SelectMany(p => p.Tiles).Where(t => t.Seen).ToList(); if (all.Count > 0) Pick(all[((_at == null ? 0 : all.IndexOf(_at) + by) % all.Count + all.Count) % all.Count]); }
    private void Press(KeyEventArgs e, Key k)
    {
        if (_closing) return; if (Acts && Ui.Held == ModifierKeys.Control && k is Key.W or Key.M) { if (_at == null) return; if (k == Key.W) Shut(_at); else Shrink(_at); return; }
        switch (k)
        {
            case Key.Right: Go(1, 0); break; case Key.Left: Go(-1, 0); break; case Key.Down: Go(0, 1); break; case Key.Up: Go(0, -1); break; case Key.Tab: Step(Ui.Held.HasFlag(ModifierKeys.Shift) ? -1 : 1); break;
            case Key.Home: Pick(_panes.SelectMany(p => p.Tiles).FirstOrDefault(t => t.Seen)); break; case Key.End: Pick(_panes.SelectMany(p => p.Tiles).LastOrDefault(t => t.Seen)); break; case Key.Enter: if (_at != null) Finish(_at); break;
            case Key.Escape: if (_text.Length > 0) Find(""); else Finish(null); break; case Key.Back: if (_text.Length > 0) Find(_text[..^1]); break; case Key.Space when _text.Length == 0: break;
            default: e.Handled = !Finds || e.Key == Key.System; break; // the rest comes as text
        }
    }
    private void Find(string text) { if (text.Length > 60) return; _text = text; Seek(); Tell(); Run(0.18, _landed); }
    private void Tell()
    {
        string find = Finds ? L.T("Type to find a window") : "", acts = Acts ? L.T("Ctrl+W closes it, Ctrl+M minimizes it") : ""; _line.Text = _text.Length == 0 ? find + (find.Length > 0 && acts.Length > 0 ? "   ·   " : "") + acts : _text + (_tiles.Any(t => t.Seen) ? "" : "   ·   " + L.T("No window found")); _line.FontSize = _text.Length > 0 ? 18 : 13; _line.Foreground = White(_text.Length > 0 ? 1 : 0.7);
    }
    /// <summary>A window with a question for the user comes to the front, and this closes then.</summary>
    private void Shut(Tile t) { if (_closing) return; if (_app.StageOn(_app.ScreenOf(t.Win.Handle)) is { } stage && stage.HasCard(t.Win.Handle)) stage.Shut(t.Win); else _app.Close(new[] { t.Win }); }
    private void Shrink(Tile t) { if (t.Win.Minimized) return; _app.Going(t.Win.Handle); t.Win.PutAside(); Faint(t); }
    /// <summary>Takes away the windows that were closed; the others move up.</summary>
    private void Look()
    {
        if (_closing) return; bool any = false; foreach (var t in _tiles) if (!t.Gone && (!Native.IsWindow(t.Win.Handle) || !Native.IsWindowVisible(t.Win.Handle))) { t.Gone = any = true; if (t.Thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(t.Thumb); t.Thumb = IntPtr.Zero; }
        if (!any) return; if (_tiles.All(t => t.Gone)) { Finish(null); return; } Seek(); Tell(); Run(0.18, _landed);
    }

    /// <summary>The windows go back to their places, and the chosen one comes to the front.</summary>
    /// <param name="back">Without a choice: the window used before gets the keyboard again.</param>
    /// <param name="now">Without movement.</param>
    private async void Finish(Tile? chosen, bool back = true, bool now = false)
    {
        if (_closing) { if (now) End(); return; } _closing = true; _app.Tracker.Changed -= Look; _pacer.Stop(); foreach (var p in _panes) p.Names.Visibility = Visibility.Hidden; if (now) { End(); return; }
        var stage = chosen != null && _app.StageOn(_app.ScreenOf(chosen.Win.Handle)) is { } s && s.HasCard(chosen.Win.Handle) ? s : null; var at = chosen == null ? default : _app.Place(chosen.Win.Handle);
        foreach (var t in _tiles)
        {
            t.From = t.Now; t.FromFade = t.Fade; var place = t == chosen && t.Win.Minimized ? Px(at, t.On) : Place(t); t.To = place ?? Smaller(t.Now); // what Stage Manager sends to the side now is no longer there afterwards
            t.ToFade = place == null || stage != null && t != chosen && t.On == chosen!.On ? 0 : 1; if (t.Fade == 0) t.From = t.To;
        }
        _deskFrom = _desk; _deskTo = 1; if (chosen != null) Lift(chosen);
        if (chosen != null && Native.IsWindow(chosen.Win.Handle)) { if (!_clicked) _app.Along.ByKey(); if (stage != null) stage.Choose(chosen.Win); else chosen.Win.Activate(); } // while Pier still has the keyboard, and may hand it on. It happens below the pane, unseen
        else if (back && Native.IsWindow(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before);
        var done = new System.Threading.Tasks.TaskCompletionSource(); Run(0.2, done.SetResult); await done.Task; if (stage != null) { await System.Threading.Tasks.Task.WhenAny(_app.StagesIdle(), System.Threading.Tasks.Task.Delay(700)); } // until the window has really arrived
        End();
    }
    /// <summary>Its picture above the others: the one registered last is on top.</summary>
    private void Lift(Tile t) { var old = t.Thumb; if (old == IntPtr.Zero || Native.DwmRegisterThumbnail(t.On.Hwnd, t.Win.Handle, out var top) != 0) return; t.Thumb = top; Draw(0); Native.DwmUnregisterThumbnail(old); }
    private void End()
    {
        if (_ended) return; _ended = true; if (_now == this) _now = null; _pacer.Stop(); foreach (var t in _tiles) if (t.Thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(t.Thumb);
        foreach (var p in _panes) { p.Rings?.Dispose(); if (p.Desk != IntPtr.Zero) Native.DwmUnregisterThumbnail(p.Desk); Close(p); } _app.BindKeys(); _app.Used();
    }
    private static async void Close(Pane p)
    {
        if (p.Shutting) return; p.Content = null; Native.SetWindowPos(p.Hwnd, IntPtr.Zero, 0, 0, 1, 1, 0x16); await Ui.Drain(p); if (!p.Shutting) p.Close(); // without this one picture of the screen (20 MB) mostly stays, also when the processor draws
    }
}
