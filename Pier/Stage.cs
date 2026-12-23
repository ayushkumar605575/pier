using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>An invisible, click-through layer over a whole monitor on which Windows draws live window pictures.</summary>
internal static class Layer
{
    public static HwndSource Create(Native.MonitorInfo m, string name)
    {
        // Windows keeps no picture of it (0x200000), and WPF's own is given back (ClickThrough): only live pictures of other windows appear here, and Windows draws those.
        var s = new HwndSource(new HwndSourceParameters(name)
        {
            PositionX = m.Bounds.Left, PositionY = m.Bounds.Top, Width = m.Bounds.Width, Height = m.Bounds.Height - 1 /* covering all of it would make Windows think a full-screen app is open */, WindowStyle = unchecked((int)0x80000000),
            ExtendedWindowStyle = (int)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000)
        });
        ClickThrough(s); return s;
    }

    /// <summary>
    /// Lets every click pass to the windows underneath. That takes two styles together, and WPF removes one of them
    /// (WS_EX_LAYERED) from any window it doesn't blend itself, so each style change is corrected before it happens.
    /// Only for windows that Windows draws (live pictures, glass, shade): the picture WPF keeps for its own drawing is given back.
    /// </summary>
    public static void ClickThrough(HwndSource s)
    {
        const int Through = 0x80020; // WS_EX_LAYERED | WS_EX_TRANSPARENT
        s.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) =>
        {
            if (m == 0x7C /* WM_STYLECHANGING */ && (int)(long)w == Native.GWL_EXSTYLE) { System.Runtime.InteropServices.Marshal.WriteInt32(l, 4, System.Runtime.InteropServices.Marshal.ReadInt32(l, 4) | Through); done = true; }
            return IntPtr.Zero;
        });
        Native.SetWindowLongPtrW(s.Handle, Native.GWL_EXSTYLE, new IntPtr((long)Native.GetWindowLongPtrW(s.Handle, Native.GWL_EXSTYLE) | Through));
        s.CompositionTarget?.Dispose();
        Native.SetLayeredWindowAttributes(s.Handle, 0, 255, 2);
    }
}

/// <summary>
/// Stage Manager. The active app has the screen; the others stand at the side as live pictures turned in perspective.
/// Each picture is cut into narrow columns that Windows' compositor scales, which gives the 3D look without Pier ever
/// reading a window's pixels. The frame callback runs only during movement, and a hidden strip holds no pictures at all.
/// </summary>
internal sealed class StageManager : IDisposable
{
    private const int Columns = 22, Few = 3 /* columns while moving: Windows draws each one separately, and 22 per picture is too much for smooth movement */, Most = 6, Deep = 2; private const double Turn = 0.72; // radians
    private sealed class Pane { public Win Win = null!; public IntPtr[] Thumbs = Array.Empty<IntPtr>(); public Native.SIZE Size, Source; public Rect From, To, Now; public int Used; }
    private sealed class Card
    {
        public string Key = ""; public List<AppEntry> Apps = new(); public AppEntry App => Apps[0]; public Vector Pull; public List<Pane> Panes = new(); public double FromTilt, ToTilt, Tilt, Lift; public bool Hover, Flying, Soft, Bare, Dirty = true; public long Start; public double Seconds; public Action? Done;
        public Border Hit = null!; public StackPanel Icon = null!; public Border Label = null!;
    }

    private readonly App _app; private Native.MonitorInfo _mon; private readonly HwndSource _layer; private readonly Window _input; private readonly IntPtr _hwnd; private readonly Canvas _canvas = new(); private readonly Rectangle _edge;
    private readonly List<Card> _cards = new(); private readonly List<string> _recent = new(); private readonly HashSet<IntPtr> _put = new();
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(380) }, _enter = new() { Interval = TimeSpan.FromMilliseconds(200) }, _peek = new() { Interval = TimeSpan.FromMilliseconds(1100) };
    private Pacer? _pacer; private string? _front; private Card? _press, _drag; private Point _pressAt; private bool _ticking, _shown = true, _inside, _busy, _peeking, _closed, _menu; private long _last, _off; private Native.POINT _was;

    private bool Right => _app.Settings.StageSide == "right";
    private double K => _mon.Scale; private double Wide => _app.Settings.StageSize * K; private double High => Wide * 0.625; private double Margin => 18 * K; private double Strip => Wide + 2 * Margin;
    internal IntPtr Monitor => _mon.Handle; internal int CardCount => _cards.Count; internal bool Moving => _ticking; internal bool Shown => _shown; internal int LivePictures => _cards.Sum(c => c.Panes.Sum(p => p.Thumbs.Length));

    public StageManager(App app, Native.MonitorInfo mon)
    {
        _app = app; _mon = mon; _layer = Layer.Create(mon, "Pier Stage");
        _input = new Window { Title = "Pier Stage Strip", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Content = _canvas };
        var faint = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); faint.Freeze(); double h = mon.Bounds.Height / K, w = Strip / K;
        _edge = new Rectangle { Width = 2, Height = h, Fill = faint }; Canvas.SetLeft(_edge, Right ? w - 2 : 0);
        _canvas.Children.Add(_edge); // apart from it only the pictures can be clicked: everything between them belongs to the window behind
        _hwnd = Ui.Handle(_input); Native.MakeOverlay(_hwnd);
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, Right ? mon.Bounds.Right - (int)Strip : mon.Bounds.Left, mon.Bounds.Top, (int)Strip, mon.Bounds.Height, Native.SWP_NOACTIVATE);
        _input.Show(); Native.SetWindowPos(_layer.Handle, _hwnd, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x40);
        _input.MouseEnter += (_, _) => { _leave.Stop(); if (!_shown && Yielding) _enter.Start(); else { _inside = true; Reveal(); } };
        _enter.Tick += (_, _) => { _enter.Stop(); if (_input.IsMouseOver) { _inside = true; Reveal(); } }; // brushing the edge while working doesn't count
        _input.MouseLeave += (_, _) => { _enter.Stop(); _off = Environment.TickCount64; Native.GetCursorPos(out _was); _leave.Start(); };
        _leave.Tick += (_, _) => { _leave.Stop(); if (_menu) return; if (Crossing()) { _leave.Start(); return; } _inside = _input.IsMouseOver; Reveal(); };
        _peek.Tick += (_, _) => { _peek.Stop(); _peeking = false; Reveal(); };
        Update();
    }

    public void Show(bool on) { if (on && !_input.IsVisible) { _input.Show(); Native.ShowWindow(_layer.Handle, 8); Update(); } else if (!on && _input.IsVisible) { _input.Hide(); Native.ShowWindow(_layer.Handle, 0); } }

    // ---- which apps stand where -----------------------------------------------------------------------------

    private const int GroupMost = 4;
    private static string Name(List<string> group) => "group:" + string.Join("|", group);
    /// <summary>What an app is filed under: its group if it has one, otherwise itself.</summary>
    private string Key(AppEntry a) => _app.Settings.StageGroups.Find(g => g.Contains(a.Id)) is { } g ? Name(g) : a.Id;
    private List<string> Ids(string key) => _app.Settings.StageGroups.Find(g => Name(g) == key) ?? new() { key };
    /// <summary>The windows a card shows: one of each app first, then second windows.</summary>
    private static List<Win> Pick(IEnumerable<Win> wins)
    {
        var apps = wins.GroupBy(w => w.App).ToList(); return apps.SelectMany(g => g.Select((w, i) => (w, i))).OrderBy(x => x.i).Take(Math.Max(Deep, Math.Min(apps.Count, GroupMost))).Select(x => x.w).ToList();
    }
    private bool Merge(IEnumerable<string> a, IEnumerable<string> b)
    {
        var all = a.Concat(b).Distinct().ToList(); if (all.Count > GroupMost) { Osd.Message("\uE783", L.T("A group can hold up to {0} apps", GroupMost), null); return false; }
        _app.Settings.StageGroups.RemoveAll(g => g.Any(all.Contains)); _app.Settings.StageGroups.Add(all); _app.Settings.Save(); return true;
    }
    /// <summary>Makes a group of the apps of a window layout, so that they share the screen.</summary>
    public static void Together(App app, IEnumerable<string> ids)
    {
        var all = ids.Take(GroupMost).ToList(); var s = app.Settings; if (all.Count < 2 || s.StageGroups.Any(g => g.Count == all.Count && all.All(g.Contains))) return;
        foreach (var g in s.StageGroups) g.RemoveAll(all.Contains); s.StageGroups.RemoveAll(g => g.Count < 2); s.StageGroups.Add(all); s.Save();
    }
    /// <summary>Takes one app out of its group.</summary>
    public static void Leave(App app, string id) { foreach (var g in app.Settings.StageGroups) g.Remove(id); app.Settings.StageGroups.RemoveAll(g => g.Count < 2); app.Settings.Save(); app.UpdateStages(); }

    private List<Win> Here() => _app.Tracker.Windows.Where(w => Native.IsWindowVisible(w.Handle) /* the list is a moment behind: one just closed must not get a picture */ && !_app.Settings.StageExcluded.Contains(w.App.Id) && !OnTop.Has(_app.Settings, w.Handle) && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle).ToList();

    // While a window is just being minimized, Windows makes a new request for its picture wait up to a third of a second. The few that a
    // flight needs are therefore held ready, unseen, for the front app's windows.
    private readonly Dictionary<IntPtr, IntPtr[]> _ready = new();
    private void Ready(IEnumerable<Win> front)
    {
        var want = Pick(front).Select(w => w.Handle).ToHashSet(); foreach (var h in _ready.Keys.Where(h => !want.Contains(h)).ToList()) { foreach (var t in _ready[h]) Native.DwmUnregisterThumbnail(t); _ready.Remove(h); }
        foreach (var h in want) if (!_ready.ContainsKey(h) && Pictures(h, Few) is { Length: Few } p) _ready[h] = p;
    }
    private IntPtr[] Pictures(IntPtr h, int count) { var list = new List<IntPtr>(count); for (int k = 0; k < count; k++) if (Native.DwmRegisterThumbnail(_layer.Handle, h, out var t) == 0) list.Add(t); return list.ToArray(); }

    /// <summary>Would this window, if minimized now, fly to the strip?</summary>
    public bool Flies(IntPtr h) => _front != null && !_put.Contains(h) && Here().Where(w => Key(w.App) == _front && !w.Minimized).Select(w => w.Handle).SequenceEqual(new[] { h });
    /// <summary>
    /// The user minimized a window. If it was the last one of the front app, it flies to the strip: Windows shows no animation of its own
    /// when only the desktop is left. If it does after all, the flight's slow start covers it.
    /// </summary>
    public async void Left(IntPtr h)
    {
        if (_front == null || _put.Contains(h)) return;
        for (int i = 0; i < 12 && !Native.IsIconic(h); i++) await System.Threading.Tasks.Task.Delay(8); // it is announced just before it happens
        if (_busy || _closed || _drag != null || _front == null || !Native.IsIconic(h)) return;
        var mine = Here().Where(w => Key(w.App) == _front).ToList(); if (mine.All(w => w.Handle != h) || mine.Any(w => !w.Minimized)) return;
        var c = NewCard(_front, mine.Select(w => w.App).Distinct().ToList()); c.Soft = true; c.Panes = Pick(mine).Select(w => new Pane { Win = w, Now = Local(_app.Place(w.Handle)) }).ToList();
        foreach (var p in c.Panes) if (_ready.Remove(p.Win.Handle, out var held)) { p.Thumbs = held; p.Size = p.Source = Measure(p.Win); }
        _cards.Insert(0, c); while (_cards.Count > Most) Remove(_cards[^1]); _front = null; Peek(); Settle();
    }

    /// <summary>Called when windows open, close, or the active app changes.</summary>
    public void Update()
    {
        if (_busy || _closed || _drag != null) return;
        var here = Here(); var real = Native.GetForegroundWindow(); var active = here.Find(w => w.Handle == real)?.App ?? _app.Tracker.ActiveApp; var before = _front; // what is really in front is never put aside
        if (active != null && here.Any(w => w.App == active && !w.Minimized)) _front = Key(active);
        else if (_front != null && !here.Any(w => Key(w.App) == _front && !w.Minimized)) _front = null;
        if (_front != null) { _recent.Remove(_front); _recent.Insert(0, _front); }

        var starts = _cards.SelectMany(c => c.Panes).ToDictionary(p => p.Win.Handle, p => p.Now); // regrouped windows move from where their picture is
        foreach (var w in here) if (!starts.ContainsKey(w.Handle) && !w.Minimized) starts[w.Handle] = Local(_app.Place(w.Handle)); // newly set-aside ones fly from the screen
        if (_front != null) _app.Quietly(() =>
        {
            foreach (var w in here) if (Key(w.App) != _front && !w.Minimized) { _app.Hush(); _put.Add(w.Handle); w.PutAside(); }
            if (_front == before) return;
            bool any = false; foreach (var w in here) if (Key(w.App) == _front && w.Minimized && _put.Remove(w.Handle)) { any = true; _app.Hush(); Native.ShowWindowAsync(w.Handle, 4); } // the rest of the group comes along
            if (any) Native.SetWindowPos(_app.Tracker.Foreground, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        });
        _put.RemoveWhere(h => !Native.IsWindow(h));

        var groups = here.Where(w => Key(w.App) != _front).GroupBy(w => Key(w.App)).OrderBy(g => { int i = _recent.IndexOf(g.Key); return i < 0 ? int.MaxValue : i; }).Take(Most).ToList();
        foreach (var c in _cards.Where(c => groups.All(g => g.Key != c.Key)).ToList()) Remove(c);
        foreach (var g in groups)
        {
            var c = _cards.FirstOrDefault(x => x.Key == g.Key); var wins = Pick(g); var apps = g.Select(w => w.App).Distinct().ToList();
            if (c != null && !c.Apps.SequenceEqual(apps)) { Remove(c); c = null; }
            if (c != null && !c.Panes.Select(p => p.Win.Handle).SequenceEqual(wins.Select(w => w.Handle))) { Release(c); c.Panes = wins.Select(w => new Pane { Win = w, Now = starts.GetValueOrDefault(w.Handle, c.Panes[0].Now) }).ToList(); }
            if (c == null) { c = NewCard(g.Key, apps); c.Panes = wins.Select(w => new Pane { Win = w, Now = starts.GetValueOrDefault(w.Handle) }).ToList(); _cards.Add(c); }
        }
        _cards.Sort((a, b) => groups.FindIndex(g => g.Key == a.Key) - groups.FindIndex(g => g.Key == b.Key));
        if (_front != before && before != null && _cards.Count > 0) Peek();
        Settle(); Ready(here.Where(w => Key(w.App) == _front && !w.Minimized));
    }

    /// <summary>Shows the strip for a moment after a switch, so the window is seen arriving.</summary>
    private void Peek() { _peeking = true; _peek.Stop(); _peek.Start(); }

    /// <summary>Decides whether the strip has room, and sends every card to its place.</summary>
    public void Reveal() { if (!_busy && !_closed && _drag == null) Settle(); }
    private void Settle()
    {
        _shown = _inside || !Yielding && (_peeking || _app.Settings.StageStrip == "always" || !Covered() && !(_app.Settings.StageHideEmpty && Empty));
        for (int i = 0; i < _cards.Count; i++) Send(_cards[i], i, _cards.Count, _shown);
    }
    /// <summary>On the way from the edge or from one picture to the next: the strip stays open for a moment, as long as the pointer moves and stays within it.</summary>
    private bool Crossing()
    {
        if (!_inside || _input.IsMouseOver || _cards.Count == 0 || Environment.TickCount64 - _off > 1500 || !Native.GetCursorPos(out var p)) return false; int l = Right ? _mon.Bounds.Right - (int)Strip : _mon.Bounds.Left;
        bool moved = p.X != _was.X || p.Y != _was.Y; _was = p; return moved && p.X >= l && p.X < l + Strip && p.Y >= _mon.Bounds.Top && p.Y < _mon.Bounds.Bottom;
    }
    private bool Yielding => _app.Settings.HideMaximized && _app.Tracker.MaximizedOn(_mon.Handle) || _app.Focus.Dimming;
    /// <summary>Every window on this screen is minimized: only the desktop is left.</summary>
    private bool Empty => !_app.Tracker.Windows.Any(w => !w.Minimized && Native.IsWindowVisible(w.Handle) && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle);
    private bool Covered()
    {
        int l = Right ? _mon.Bounds.Right - (int)Strip : _mon.Bounds.Left, r = l + (int)Strip;
        return _front != null && _app.Tracker.Windows.Any(w => Key(w.App) == _front && !w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle && Native.GetWindowRect(w.Handle, out var x) && x.Left < r - Margin && x.Right > l + Margin);
    }

    private void Send(Card c, int slot, int count, bool visible)
    {
        double step = High + 40 * K, top = (_mon.Bounds.Height - (count * step - 40 * K)) / 2 + slot * step, outer = Right ? _mon.Bounds.Width - Margin - Wide : Margin, away = visible ? 0 : (Right ? 1 : -1) * (Strip + 30 * K); bool moved = false;
        for (int i = 0; i < c.Panes.Count; i++)
        {
            var p = c.Panes[i]; if (p.Size.W == 0) p.Size = Measure(p.Win);
            double f = Math.Min(Wide / p.Size.W, High / p.Size.H) * (1 - 0.07 * i), w = p.Size.W * f, h = p.Size.H * f;
            var to = new Rect((Right ? outer + Wide - w - i * (c.Apps.Count > 1 ? 13 : 9) * K : outer + i * (c.Apps.Count > 1 ? 13 : 9) * K) + away, top + (High - h) / 2 - i * (c.Apps.Count > 1 ? 13 : 9) * K, w, h);
            if (p.Now.Width < 1) p.Now = new Rect(to.X + (Right ? 1 : -1) * Strip, to.Y, w, h); // no known start: slide in from the edge
            if (p.To != to) { p.From = p.Now; p.To = to; moved = true; }
        }
        if (visible) Register(c);
        if (!moved && c.ToTilt == 1) return;
        Go(c, 1, 0.42, visible ? null : () => Release(c));
    }
    private Native.SIZE Measure(Win w) { var r = _app.Place(w.Handle); return new Native.SIZE { W = Math.Max(1, r.Width), H = Math.Max(1, r.Height) }; }
    private void Go(Card c, double tilt, double seconds, Action? done)
    {
        c.FromTilt = c.Tilt; c.ToTilt = tilt; c.Start = Stopwatch.GetTimestamp(); c.Seconds = Power.Read().Saver ? 0.001 : seconds / _app.Settings.AnimationSpeed; c.Done = done; Wake();
    }

    // ---- switching --------------------------------------------------------------------------------------------

    /// <summary>The chosen card flies out to its place while the current one shrinks into the strip, or stays if the card is joining it.</summary>
    private void Switch(Card c, bool join = false)
    {
        if (_busy || c.Flying) return;
        _busy = true; c.Flying = true; c.Hover = false; Register(c); var old = join ? null : _front; var here = Here(); var mine = here.Where(w => old != null && Key(w.App) == old && !w.Minimized).ToList(); var starts = mine.ToDictionary(w => w.Handle, w => Local(_app.Place(w.Handle)));
        if (!join) _app.Quietly(() => { foreach (var w in here) if (!c.Apps.Contains(w.App) && !w.Minimized) { _app.Hush(); _put.Add(w.Handle); w.PutAside(); } });
        int at = _cards.IndexOf(c); _cards.Remove(c);
        if (old != null && mine.Count > 0)
        {
            var back = NewCard(old, mine.Select(w => w.App).Distinct().ToList()); back.Panes = Pick(mine).Select(w => new Pane { Win = w, Now = starts[w.Handle] }).ToList(); _cards.Insert(Math.Min(at, _cards.Count), back);
            while (_cards.Count > Most) Remove(_cards[^1]);
        }
        _front = Key(c.App); _recent.Remove(_front); _recent.Insert(0, _front); if (old != null) { _recent.Remove(old); _recent.Insert(1, old); }
        for (int i = 0; i < _cards.Count; i++) Send(_cards[i], i, _cards.Count, true);
        _flying = c; foreach (var p in c.Panes) { p.From = p.Now; p.To = Local(_app.Place(p.Win.Handle)); }
        Go(c, 0, 0.36, () =>
        {
            _app.Hush(); _app.Quietly(() => { foreach (var w in here.Where(w => c.Apps.Contains(w.App)).Reverse()) { _put.Remove(w.Handle); w.Activate(); } });
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) }; // the real window is up before its picture goes
            t.Tick += (_, _) => { t.Stop(); _flying = null; Remove(c); _busy = false; Peek(); if (!_closed) { _app.Tracker.UpdateForeground(); Settle(); } }; t.Start();
        });
    }
    /// <summary>The desktop was clicked: put the front app aside as well.</summary>
    public void Clear()
    {
        if (_busy || _closed || _front == null) return; var mine = Here().Where(w => Key(w.App) == _front && !w.Minimized).ToList(); if (mine.Count == 0) return;
        _app.Hush(); _app.Quietly(() => { foreach (var w in mine) { _put.Add(w.Handle); w.PutAside(); } });
        var starts = Pick(mine).Select(w => new Pane { Win = w, Now = Local(_app.Place(w.Handle)) }).ToList(); var c = NewCard(_front, mine.Select(w => w.App).Distinct().ToList()); c.Panes = starts; _cards.Insert(0, c); while (_cards.Count > Most) Remove(_cards[^1]);
        _front = null; Peek(); Settle();
    }
    private Card? _flying;
    /// <summary>Brings out the app at the top of the strip; repeated use walks through all of them.</summary>
    public void Next() { if (_cards.Count > 0) Switch(_cards[^1]); }

    internal bool HasFront => _front != null;
    /// <summary>What the keyboard switcher offers: the front app, then the strip from top to bottom.</summary>
    internal List<Switcher.Choice> Choices()
    {
        var here = Here(); var keys = _cards.Select(c => c.Key).ToList(); if (_front != null) keys.Insert(0, _front);
        return keys.Select(k => { var wins = here.Where(w => Key(w.App) == k).ToList(); return new Switcher.Choice(k, wins.Select(w => w.App).Distinct().ToList(), Pick(wins)); }).Where(c => c.Wins.Count > 0).ToList();
    }
    internal async void Choose(string key)
    {
        for (int i = 0; i < 25 && _busy; i++) await System.Threading.Tasks.Task.Delay(30); // the last switch is just landing
        if (_closed) return; if (_cards.Find(c => c.Key == key) is { } card) Switch(card); else if (key == _front) Here().FirstOrDefault(w => Key(w.App) == key && !w.Minimized)?.Activate();
    }

    // ---- cards ------------------------------------------------------------------------------------------------

    private Card NewCard(string key, List<AppEntry> apps)
    {
        string title = string.Join(" + ", apps.Select(a => a.Name)); var c = new Card { Key = key, Apps = apps, Icon = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false } }; var name = Ui.Label(title, 11.5); name.MaxWidth = _app.Settings.StageSize + (apps.Count > 1 ? 60 : -40);
        for (int i = 0; i < apps.Count; i++) { var im = new Image { Width = 34, Height = 34, Margin = new Thickness(i == 0 ? 0 : -10, 0, 0, 0) }; c.Icon.Children.Add(im); LoadIcon(im, apps[i]); }
        c.Label = new Border { Child = name, Padding = new Thickness(8, 2, 8, 3), CornerRadius = new CornerRadius(8), Opacity = 0, IsHitTestVisible = false }.Themed(Border.BackgroundProperty, "Panel");
        c.Hit = new Border { Background = _edge.Fill };
        System.Windows.Automation.AutomationProperties.SetName(c.Hit, title);
        c.Hit.MouseEnter += (_, _) => { c.Hover = true; Wake(); }; c.Hit.MouseLeave += (_, _) => { c.Hover = false; Wake(); };
        c.Hit.MouseLeftButtonDown += (_, e) => { e.Handled = true; _press = c; _pressAt = e.GetPosition(_canvas); c.Hit.CaptureMouse(); };
        c.Hit.MouseMove += (_, e) => { if (_press == c && !_busy) Pull(c, e.GetPosition(_canvas)); };
        c.Hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; bool dragged = _drag == c, click = _press == c; _press = _drag = null; c.Hit.ReleaseMouseCapture(); if (dragged) Drop(c, e.GetPosition(_canvas)); else if (click) Switch(c); };
        c.Hit.LostMouseCapture += (_, _) => { if (_drag != c) return; _press = _drag = null; Return(c); };
        c.Hit.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true; var m = new ContextMenu(); foreach (var p in c.Panes) { var w = p.Win; string t = w.Title; m.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => Switch(c))); }
            m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Close", () => _app.Close(Here().Where(w => c.Apps.Contains(w.App)))));
            if (c.Apps.Count > 1) m.Items.Add(Ui.Item("Ungroup", () => { _app.Settings.StageGroups.RemoveAll(g => Name(g) == c.Key); _app.Settings.Save(); Update(); }));
            else m.Items.Add(Ui.Item("Keep out of Stage Manager", () => { _app.Settings.StageExcluded.Add(c.App.Id); _app.Settings.Save(); foreach (var p in c.Panes) Native.ShowWindowAsync(p.Win.Handle, 4); Update(); }));
            _menu = true; m.Closed += (_, _) => { _menu = false; _leave.Start(); }; Ui.Open(_input, m);
        };
        _canvas.Children.Add(c.Hit); _canvas.Children.Add(c.Icon); _canvas.Children.Add(c.Label); return c;
    }
    private async void LoadIcon(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(34 * K));

    // ---- grouping by dragging ---------------------------------------------------------------------------------

    /// <summary>The picture follows the pointer; the one it would join lights up.</summary>
    private void Pull(Card c, Point at)
    {
        if (_drag == null) { if ((at - _pressAt).Length < 8) return; _drag = c; Release(c); Register(c); } // registered again, so it is drawn above the others
        c.Pull = (at - _pressAt) * K; c.Dirty = true; var over = Under(c, at); foreach (var x in _cards) x.Hover = x == over; Wake();
    }
    private Card? Under(Card c, Point at) => _cards.FirstOrDefault(x => x != c && x.Panes.Count > 0 && at.Y * K >= x.Panes[0].To.Top - 10 * K && at.Y * K <= x.Panes[0].To.Bottom + 10 * K && at.X >= -20 && at.X <= Strip / K + 20);
    private void Drop(Card c, Point at)
    {
        var over = Under(c, at); foreach (var x in _cards) x.Hover = false; foreach (var p in c.Panes) p.Now = Rect.Offset(p.Now, c.Pull); c.Pull = default;
        bool inward = Right ? at.X < -60 : at.X > Strip / K + 60;
        if (over != null && Merge(Ids(over.Key), Ids(c.Key))) { _recent.Remove(over.Key); _recent.Insert(0, Key(c.App)); Update(); }
        else if (over == null && inward && _front != null && Merge(Ids(_front), Ids(c.Key))) { foreach (var p in c.Panes) p.From = p.Now; Switch(c, true); }
        else Return(c);
    }
    private void Return(Card c) { foreach (var p in c.Panes) { p.Now = Rect.Offset(p.Now, c.Pull); p.From = p.Now; } c.Pull = default; Go(c, 1, 0.36, null); _leave.Start(); }
    internal void Hold(int card, Point at) { _press = _cards[card]; _pressAt = at; }
    private void Register(Card c)
    {
        for (int i = c.Panes.Count - 1; i >= 0; i--) // back to front
        {
            var p = c.Panes[i]; if (p.Thumbs.Length > 0) continue;
            p.Thumbs = Pictures(p.Win.Handle, Columns);
            p.Used = 0; p.Source = p.Size.W > 0 ? p.Size : Measure(p.Win); if (p.Thumbs.Length > 0) { Native.DwmQueryThumbnailSourceSize(p.Thumbs[0], out var s); if (s.W > 0 && s.H > 0) p.Source = s; }
        }
        c.Dirty = true;
    }
    private static void Release(Card c) { foreach (var p in c.Panes) { foreach (var t in p.Thumbs) Native.DwmUnregisterThumbnail(t); p.Thumbs = Array.Empty<IntPtr>(); } }
    private void Remove(Card c) { Release(c); _cards.Remove(c); _canvas.Children.Remove(c.Hit); _canvas.Children.Remove(c.Icon); _canvas.Children.Remove(c.Label); }
    private Rect Local(Native.RECT r) => new(r.Left - _mon.Bounds.Left, r.Top - _mon.Bounds.Top, Math.Max(1, r.Width), Math.Max(1, r.Height));

    // ---- drawing ----------------------------------------------------------------------------------------------

    private void Wake() { if (_ticking || _closed) return; _ticking = true; _last = Stopwatch.GetTimestamp(); (_pacer ??= new Pacer(Tick)).Start(); }
    private void Tick()
    {
        long now = Stopwatch.GetTimestamp(); double dt = (now - _last) / (double)Stopwatch.Frequency; _last = now; bool moving = false;
        if (dt > 0.05) { long lost = now - (long)((dt - 0.011) * Stopwatch.Frequency); foreach (var c in _flying != null ? _cards.Append(_flying) : _cards) c.Start += now - Math.Max(lost, Math.Min(now, c.Start)); dt = 0.011; } // Windows can stop drawing for a quarter of a second: go on from there, don't jump
        foreach (var c in _flying != null ? _cards.Append(_flying).ToList() : _cards.ToList())
        {
            double t = c.Seconds <= 0 ? 1 : (now - c.Start) / (double)Stopwatch.Frequency / c.Seconds, goal = c.Hover && !c.Flying ? 1 : 0;
            bool done = t >= 1, lifted = Math.Abs(goal - c.Lift) < 0.004; c.Lift = lifted ? goal : c.Lift + (goal - c.Lift) * (1 - Math.Exp(-dt / 0.06));
            if (c.Dirty || !done || !lifted || c.Done != null || c.Tilt != c.ToTilt || c.Panes.Any(p => p.Now != p.To))
            {
                if (done && c.Soft) { c.Soft = false; if (c.Done == null) { Release(c); Register(c); } } /* landed: now all of its columns */ double f = done ? 1 : c.Flying || c.Soft ? Smooth(t) : Spring(t); c.Tilt = done ? c.ToTilt : Math.Clamp(c.FromTilt + (c.ToTilt - c.FromTilt) * Smooth(Math.Min(1, t * 1.15)), 0, 1);
                foreach (var p in c.Panes) p.Now = done ? p.To : new Rect(Mix(p.From.X, p.To.X, f), Mix(p.From.Y, p.To.Y, f), Math.Max(1, Mix(p.From.Width, p.To.Width, f)), Math.Max(1, Mix(p.From.Height, p.To.Height, f)));
                bool still = done && lifted && c.Pull == default; Draw(c, still && !c.Flying ? Columns : Few); c.Dirty = false; moving |= !done || !lifted;
                if (done && c.Done is { } act) { c.Done = null; act(); }
            }
        }
        if (!moving) { _ticking = false; _pacer!.Stop(); if (_cards.Any(c => c.Dirty)) Wake(); }
    }
    private static double Mix(double a, double b, double t) => a + (b - a) * t;
    private static double Smooth(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    private static double Spring(double t) => 1 - Math.Exp(-6.5 * t) * Math.Cos(5.2 * t) * (1 - t); // arrives, dips slightly past, settles

    private void Draw(Card c, int fine)
    {
        double turn = c.Tilt * Turn * (1 - 0.62 * c.Lift) * (1 - Math.Min(1, c.Pull.Length / Strip)), grow = 1 + 0.1 * c.Lift * c.Tilt, sin = Math.Sin(turn), cos = Math.Cos(turn); double? inner = null; // how far the pictures reach towards the middle of the screen
        for (int n = 0; n < c.Panes.Count; n++)
        {
            var p = c.Panes[n]; double w = p.Now.Width * grow, h = p.Now.Height * grow, mid = p.Now.Y + p.Now.Height / 2 + c.Pull.Y, x0 = (Right ? p.Now.Right : p.Now.X) + c.Pull.X, far = w * 2.1; int cols = Math.Min(p.Thumbs.Length, fine); if (cols == 0) continue;
            if (p.Used != cols) { var off0 = new Native.THUMBPROPS { Flags = 8, Visible = false }; for (int i = cols; i < p.Thumbs.Length; i++) Native.DwmUpdateThumbnailProperties(p.Thumbs[i], ref off0); p.Used = cols; }
            int last = (int)Math.Round(x0);
            for (int i = 0; i < cols; i++)
            {
                // The outer edge is nearest the viewer; the picture recedes towards the middle of the screen.
                double u0 = (double)i / cols, u1 = (double)(i + 1) / cols, d1 = far / (far + w * u1 * sin), dm = far / (far + w * (u0 + u1) / 2 * sin), half = h * dm / 2; int next = (int)Math.Round(x0 + (Right ? -1 : 1) * w * u1 * cos * d1);
                double a = Right ? 1 - u1 : u0;
                var q = new Native.THUMBPROPS
                {
                    Flags = 1 | 2 | 4 | 8, Opacity = 255, Visible = next != last,
                    Dest = new Native.RECT { Left = Math.Min(last, next), Right = Math.Max(last, next), Top = (int)Math.Round(mid - half), Bottom = (int)Math.Round(mid + half) },
                    Source = new Native.RECT { Left = (int)Math.Round(a * p.Source.W), Right = (int)Math.Round((a + 1.0 / cols) * p.Source.W), Top = 0, Bottom = p.Source.H }
                };
                Native.DwmUpdateThumbnailProperties(p.Thumbs[i], ref q); last = next;
            }
            inner = inner is { } most ? Right ? Math.Min(most, last) : Math.Max(most, last) : last;
        }
        // The strip window is redrawn whole, so nothing in it moves along with a picture: icons go at the start and come back at the end.
        if (fine == Few && c.Lift == 0) { if (!c.Bare) { c.Bare = true; c.Icon.Opacity = c.Label.Opacity = 0; if (c.Flying) c.Hit.Visibility = Visibility.Collapsed; } return; }
        if (c.Bare) { c.Bare = false; c.Icon.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }); }
        // Icon, name and click area, in the strip window's own coordinates.
        var m = Rect.Offset(c.Panes[0].Now, c.Pull); double off = Right ? _mon.Bounds.Width - Strip : 0, x = (m.X - off) / K, y = m.Y / K, ww = m.Width / K, hh = m.Height / K; double seen = c.Flying ? Math.Max(0, c.Tilt * 2 - 1) : c.Tilt;
        c.Hit.Visibility = c.Flying ? Visibility.Collapsed : Visibility.Visible; double from = Right ? ((inner ?? m.X) - off) / K : x, to = Right ? x + ww : ((inner ?? m.Right) - off) / K; c.Hit.Width = Math.Max(1, to - from) + 8; c.Hit.Height = hh + 20; Canvas.SetLeft(c.Hit, from - 4); Canvas.SetTop(c.Hit, y - 4);
        c.Icon.Opacity = seen; Canvas.SetLeft(c.Icon, Right ? x + ww - 28 - 24 * (c.Apps.Count - 1) : x - 6); Canvas.SetTop(c.Icon, y + hh - 20 + 4 * c.Lift);
        c.Label.Opacity = c.Lift * seen; Canvas.SetLeft(c.Label, Right ? x + 4 : x + 32 + 24 * (c.Apps.Count - 1)); Canvas.SetTop(c.Label, y + hh + 2 + 4 * c.Lift);
    }
    internal void Point(int card) { for (int i = 0; i < _cards.Count; i++) _cards[i].Hover = i == card; Wake(); }

    /// <summary>Stops, and brings back every window that Stage Manager itself had put aside.</summary>
    public void Dispose()
    {
        if (_closed) return; _closed = true; _pacer?.Stop();
        _leave.Stop(); _enter.Stop(); _peek.Stop(); if (_flying != null) Release(_flying); foreach (var c in _cards.ToList()) Remove(c); Ready(Array.Empty<Win>()); _input.Close(); _layer.Dispose();
    }
    /// <summary>Shows everything set aside again, then the front app, unless Pier's own Settings window is being used.</summary>
    public void BringBack(bool front = true) { foreach (var h in _put) if (Native.IsWindow(h) && Native.IsIconic(h)) Native.ShowWindowAsync(h, 4); _put.Clear(); if (front && _front != null) _app.Tracker.Windows.FirstOrDefault(w => Key(w.App) == _front && !w.Minimized)?.Activate(); }
    internal IEnumerable<IntPtr> PutAside => _put;
    internal void Adopt(IEnumerable<IntPtr> windows) { foreach (var h in windows) _put.Add(h); }
}
