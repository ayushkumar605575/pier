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
/// Stage Manager. The active app has the screen; every other window, and each one that was minimized, stands at the side as a live
/// picture turned in perspective, on the rim of a wheel whose other half is hidden behind the screen edge. Each picture is cut into narrow columns that Windows' compositor scales, which gives the 3D look without
/// Pier ever reading a window's pixels. The frame callback runs only during movement, and only the pictures in sight are live.
/// </summary>
internal sealed class StageManager : IDisposable
{
    private const int Columns = 22, Few = 3 /* columns while moving: Windows draws each one separately, and 22 per picture is too much for smooth movement */, Some = 7 /* while the wheel turns. With 12, Windows showed only half of the frames */, Most = 5; private const double Turn = 0.72 /* radians */, Spoke = 0.42 /* radians from one picture to the next on the wheel */, Bulge = 46 /* how much further the middle one stands out */, Gap = 40, Ends = 68 /* room above and below for the top bar and the arrows */;
    /// <summary>One window at the side.</summary>
    private sealed class Card
    {
        public Win Win = null!; public IntPtr[] Thumbs = Array.Empty<IntPtr>(); public Native.SIZE Size, Source; public Rect From, To, Now; public int Used; public readonly int[] Edges = new int[Columns + 1]; public double At, Goal, Speed, Flat; public bool Rides, Away; // its place on the wheel, counted from the middle. Until it has arrived there it flies from From to To. Flat: it straightens while the wheel turns, because few slanted columns look like stairs
        public Vector Pull; public double FromTilt, ToTilt, Tilt, FromFade = 1, ToFade = 1, Fade = 1, Lift; public bool Hover, Flying, Soft, Bare, Dirty = true; public long Start; public double Seconds; public Action? Done;
        public Border Hit = null!, Label = null!, Shut = null!, Number = null!; public Image Icon = null!; public TextBlock Name = null!, Digit = null!;
        public IEnumerable<UIElement> Parts => new UIElement[] { Hit, Icon, Label, Number, Shut };
    }

    private readonly App _app; private Native.MonitorInfo _mon; private readonly HwndSource _layer; private readonly Window _input; private readonly IntPtr _hwnd; private readonly Canvas _canvas = new(); private readonly Rectangle _edge, _pad;
    private readonly List<Card> _cards = new(), _flying = new(); private readonly HashSet<IntPtr> _put = new(); private HashSet<IntPtr> _out = new(); private readonly Dictionary<IntPtr, long> _coming = new();
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(380) }, _enter = new() { Interval = TimeSpan.FromMilliseconds(200) }, _peek = new() { Interval = TimeSpan.FromMilliseconds(1100) }, _roll = new() { Interval = TimeSpan.FromMilliseconds(450) }, _snap = new() { Interval = TimeSpan.FromMilliseconds(170) };
    private Pacer? _pacer; private string? _front; private Card? _press, _drag; private Point _pressAt, _dragAt; private bool _ticking, _shown = true, _inside, _busy, _peeking, _closed, _menu, _missed, _saver; private long _last, _off; private Native.POINT _was;
    private Halo? _light; private Card? _lit; private double _aim; private readonly (Border Box, TextBlock Text)[] _more = new (Border, TextBlock)[2]; // how far the wheel is turned, in pictures, and the arrows to those out of sight

    private readonly bool Right;
    private double K => _mon.Scale; private double Wide => _app.Settings.StageSize * K; private double High => Wide * 0.625; private double Step => High + Gap * K; private double Margin => 18 * K; private double Strip => Wide + 2 * Margin; private double Span => Strip + Bulge * K;
    /// <summary>How many pictures stand in the strip at once. The others are reached by scrolling.</summary>
    private int Seats => Math.Clamp((int)((_mon.Bounds.Height - 2 * Ends * K + Gap * K) / Step), 1, Most);
    private int Shows => Math.Min(_cards.Count, Seats); private double First => (_mon.Bounds.Height - (Shows * Step - Gap * K)) / 2;
    internal IntPtr Monitor => _mon.Handle; internal int CardCount => _cards.Count; internal bool Moving => _ticking; internal bool Shown => _shown; internal int LivePictures => _cards.Sum(c => c.Thumbs.Length);

    public StageManager(App app, Native.MonitorInfo mon, bool right)
    {
        _app = app; _mon = mon; Right = right; _layer = Layer.Create(mon, "Pier Stage");
        _input = new Window { Title = "Pier Stage Strip", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Content = _canvas };
        var faint = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); faint.Freeze(); double h = mon.Bounds.Height / K, w = Span / K;
        _edge = new Rectangle { Width = 2, Height = h, Fill = faint }; Canvas.SetLeft(_edge, Right ? w - 2 : 0);
        _pad = new Rectangle { Width = w, Fill = faint, Visibility = Visibility.Collapsed };
        _canvas.Children.Add(_edge); _canvas.Children.Add(_pad); // apart from the edge only the pictures can be clicked: everything between them belongs to the window behind, unless there is something to scroll
        Recolour();
        for (int i = 0; i < 2; i++)
        {
            int by = i == 0 ? -1 : 1; var text = Ui.Label("", 11.5); text.Margin = new Thickness(5, 0, 0, 0);
            var box = new Border { Width = 96, Height = 24, CornerRadius = new CornerRadius(12), Visibility = Visibility.Collapsed, Child = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { Ui.Glyph(i == 0 ? "\uE70E" : "\uE70D", 10), text } }, () => Scroll(by * Seats), new Thickness(0), 12) }.Themed(Border.BackgroundProperty, "Panel");
            Panel.SetZIndex(box, 2); _canvas.Children.Add(box); _more[i] = (box, text);
        }
        _hwnd = Ui.Handle(_input); Native.MakeOverlay(_hwnd);
        Ui.Put(_hwnd, Right ? mon.Bounds.Right - (int)Span : mon.Bounds.Left, mon.Bounds.Top, (int)Span, mon.Bounds.Height);
        _input.Show(); Native.SetWindowPos(_layer.Handle, _hwnd, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x40);
        _input.MouseEnter += (_, _) => { _leave.Stop(); if (!_shown && Yielding) _enter.Start(); else { _inside = true; Reveal(); } };
        _enter.Tick += (_, _) => { _enter.Stop(); if (_input.IsMouseOver) { _inside = true; Reveal(); } }; // brushing the edge while working doesn't count
        _input.MouseLeave += (_, _) => { _enter.Stop(); _off = Environment.TickCount64; Native.GetCursorPos(out _was); _leave.Start(); };
        _input.MouseWheel += (_, e) => { e.Handled = true; if (e.Delta % 120 != 0) { _snap.Stop(); _snap.Start(); } Scroll(-e.Delta / 120.0); }; // the wheel follows a touchpad's small steps, then turns on to the nearest picture
        _snap.Tick += (_, _) => { _snap.Stop(); Reveal(); };
        _leave.Tick += (_, _) => { _leave.Stop(); if (_menu) return; if (Crossing()) { _leave.Start(); return; } _inside = _input.IsMouseOver; Reveal(); };
        _peek.Tick += (_, _) => { _peek.Stop(); _peeking = false; Reveal(); };
        _roll.Tick += (_, _) => { if (_drag == null) _roll.Stop(); else if (_dragAt.Y * K < First) Scroll(-1); else if (_dragAt.Y * K > First + Shows * Step - Gap * K) Scroll(1); }; // a picture held beyond the first or last one
        if (Steady && _orders.TryGetValue(mon.Device, out var known)) _order.AddRange(known); Update();
    }

    /// <summary>The light behind the picture pointed at, in the highlight colour.</summary>
    internal void Recolour() { if (!Looks.On) return; if (_light != null) _canvas.Children.Remove(_light); _lit = null; _canvas.Children.Insert(2, _light = new Halo(Looks.High(_app.Settings), Looks.R(16).TopLeft, !Motion.Simple)); }
    public void Show(bool on) { if (on && !_input.IsVisible) { _input.Show(); Native.ShowWindow(_layer.Handle, 8); Update(); } else if (!on && _input.IsVisible) { _input.Hide(); Native.ShowWindow(_layer.Handle, 0); } }

    // ---- which windows stand where --------------------------------------------------------------------------

    private const int GroupMost = 4;
    private static string Name(List<string> group) => "group:" + string.Join("|", group);
    private static bool Grouped(string key) => key.StartsWith("group:", StringComparison.Ordinal);
    /// <summary>Which windows share the screen: those of an app, or of all apps in its group.</summary>
    private string Key(AppEntry a) => _app.Settings.StageGroups.Find(g => g.Contains(a.Id)) is { } g ? Name(g) : a.Id;
    private string Key(Card c) => Key(c.Win.App);
    private List<string> Ids(string key) => _app.Settings.StageGroups.Find(g => Name(g) == key) ?? new() { key };
    private bool Merge(IEnumerable<string> a, IEnumerable<string> b)
    {
        var all = a.Concat(b).Distinct().ToList(); if (all.Count < 2) return false; if (all.Count > GroupMost) { Osd.Message("\uE783", L.T("A group can hold up to {0} apps", GroupMost), null); return false; }
        _app.Settings.StageGroups.RemoveAll(g => g.Any(all.Contains)); _app.Settings.StageGroups.Add(all); _app.Settings.Save(); return true;
    }
    /// <summary>Makes a group of the apps of a window layout, so that they share the screen.</summary>
    public static void Together(App app, IEnumerable<string> ids)
    {
        var all = ids.Take(GroupMost).ToList(); var s = app.Settings; if (all.Count < 2 || s.StageGroups.Any(g => g.Count == all.Count && all.All(g.Contains))) return;
        foreach (var g in s.StageGroups) g.RemoveAll(all.Contains); s.StageGroups.RemoveAll(g => g.Count < 2); s.StageGroups.Add(all); s.Save();
    }
    /// <summary>Takes programs that are gone out of the groups, such as a setup program that ran from the Temp folder. One on a drive that isn't there now stays.</summary>
    public static async void Prune(App app)
    {
        var s = app.Settings; var ids = s.StageGroups.SelectMany(g => g).Where(i => i.StartsWith(AppEntry.ExePrefix, StringComparison.Ordinal)).Distinct().ToList(); if (ids.Count == 0) return;
        var gone = await System.Threading.Tasks.Task.Run(() => ids.Where(i => { string p = i[AppEntry.ExePrefix.Length..]; return !System.IO.File.Exists(p) && System.IO.Directory.Exists(System.IO.Path.GetPathRoot(p)); }).ToHashSet());
        if (gone.Count == 0 || s != app.Settings) return; foreach (var g in s.StageGroups) g.RemoveAll(gone.Contains); s.StageGroups.RemoveAll(g => g.Count < 2); s.Save(); app.UpdateStages();
    }
    /// <summary>Takes one app out of its group.</summary>
    public static void Leave(App app, string id) { foreach (var g in app.Settings.StageGroups) g.Remove(id); app.Settings.StageGroups.RemoveAll(g => g.Count < 2); app.Settings.Save(); app.UpdateStages(); }

    private List<Win> Here() => _app.Tracker.Windows.Where(w => Native.IsWindowVisible(w.Handle) && !WindowTracker.Cloaked(w.Handle) /* the list is a moment behind: one just closed, or left behind on another workspace, must not get a picture */ && Takes(w) && _app.ScreenOf(w.Handle) == _mon.Handle).ToList();
    /// <summary>Does Stage Manager look after this window at all?</summary>
    internal bool Takes(Win w) => !_app.Settings.StageExcluded.Contains(w.App.Id) && !OnTop.Has(_app.Settings, w.Handle) && !_app.Stay.Has(w.Handle) && !_app.Pinned.Has(w.Handle) && !_app.Dropped(w.Handle);
    /// <summary>
    /// Does this window belong to those in front? Besides the app in front these are the windows that were open when the user came to this
    /// workspace: they stay together until one is minimized, or another app is brought in.
    /// </summary>
    private bool InFront(Win w) => _front != null && (Key(w.App) == _front || _app.Tracker.Kept.Contains(w.Handle));
    private List<Win> Kept(List<Win> here) => here.Where(w => !w.Minimized && _app.Tracker.Kept.Contains(w.Handle)).ToList();
    /// <summary>The windows that are open in front, the one used last first.</summary>
    private List<Win> Front(List<Win> here) => _front == null ? new() : ByUse(here.Where(w => InFront(w) && !w.Minimized));
    /// <summary>The one used last first. Windows of one group stand together.</summary>
    private List<Win> ByUse(IEnumerable<Win> wins)
    {
        var use = _app.Tracker.ByUse().Select(w => w.Handle).ToList(); int At(Win w) { int i = use.IndexOf(w.Handle); return i < 0 ? int.MaxValue : i; }
        return wins.GroupBy(w => Key(w.App) is var k && Grouped(k) ? k : w.Handle.ToString()).OrderBy(g => g.Min(At)).SelectMany(g => g.OrderBy(At)).ToList();
    }

    // With keys for the pictures, each one keeps its number: a window that goes to the side takes the place of the one that comes, and one
    // without such a place goes to the end. Windows on other workspaces keep theirs too, and a rebuild hands the order on.
    private readonly List<IntPtr> _order = new(); private static readonly Dictionary<string, List<IntPtr>> _orders = new();
    private bool Steady => _app.Settings.StageKeys.Length > 0 && _app.Settings.StageSteady;
    private bool Numbered => _app.Settings.StageKeys.Length > 0 && _app.Settings.StageNumbers;
    private void Trade(IEnumerable<IntPtr> come, IEnumerable<IntPtr> go)
    {
        var gone = come.ToHashSet(); int at = _order.FindIndex(gone.Contains); _order.RemoveAll(gone.Contains); _order.InsertRange(at < 0 ? _order.Count : at, go.Where(h => !_order.Contains(h)).ToList());
    }
    /// <summary>In the kept order. Windows of one group stand together here, too.</summary>
    private List<Win> InOrder(IEnumerable<Win> wins) => wins.OrderBy(w => _order.IndexOf(w.Handle)).GroupBy(w => Key(w.App) is var k && Grouped(k) ? k : w.Handle.ToString()).SelectMany(g => g).ToList();
    private void Line(IntPtr show)
    {
        var all = InOrder(_cards.Select(c => c.Win)); _cards.Sort((a, b) => all.IndexOf(a.Win) - all.IndexOf(b.Win));
        int i = _cards.FindIndex(c => c.Win.Handle == show); if (i >= 0) _aim = Math.Clamp(_aim, i - Shows + 1, i); // the one that just arrived is in sight
    }
    /// <summary>A key with a number: that picture comes to the front, or beside those in front.</summary>
    internal async void Pick(int at, bool beside)
    {
        for (int i = 0; i < 25 && _busy; i++) await System.Threading.Tasks.Task.Delay(30); // the last switch is just landing
        if (_closed || _busy || _drag != null || at < 0 || at >= _cards.Count) return; if (beside) Beside(_cards[at].Win); else Switch(_cards[at]);
    }

    // While a window is just being minimized, Windows makes a new request for its picture wait up to a third of a second. The few that a
    // flight needs are therefore held ready, unseen, for the windows in front.
    private readonly Dictionary<IntPtr, IntPtr[]> _ready = new();
    private void Ready(IEnumerable<Win> front)
    {
        var want = front.Take(4).Select(w => w.Handle).ToHashSet(); foreach (var h in _ready.Keys.Where(h => !want.Contains(h)).ToList()) { foreach (var t in _ready[h]) Native.DwmUnregisterThumbnail(t); _ready.Remove(h); }
        foreach (var h in want) if (!_ready.ContainsKey(h) && Pictures(h, Few) is { Length: Few } p) _ready[h] = p;
    }
    private IntPtr[] Pictures(IntPtr h, int count) { var list = new List<IntPtr>(count); for (int k = 0; k < count; k++) if (Native.DwmRegisterThumbnail(_layer.Handle, h, out var t) == 0) list.Add(t); return list.ToArray(); }
    /// <summary>A picture for a window that the user just minimized: it starts slowly from the window's place, with the pictures held ready.</summary>
    private Card Fresh(Win w)
    {
        var c = NewCard(w, Local(_app.Place(w.Handle))); c.Soft = true; if (_ready.Remove(w.Handle, out var held)) { c.Thumbs = held; c.Size = c.Source = Measure(w); } return c;
    }

    /// <summary>Would this window, if minimized now, fly to the strip?</summary>
    public bool Flies(IntPtr h) => _front != null && !_put.Contains(h) && Here().Any(w => w.Handle == h && InFront(w) && !w.Minimized);
    /// <summary>
    /// The user minimized a window: it flies to the strip, and the others in front stay. While some stay, Windows shows an animation of its own,
    /// unless Pier knew beforehand (Going) and paused it. If it does, the flight's slow start covers it.
    /// </summary>
    public async void Left(IntPtr h)
    {
        if (_front == null || _put.Contains(h)) return;
        for (int i = 0; i < 12 && !Native.IsIconic(h); i++) await System.Threading.Tasks.Task.Delay(8); // it is announced just before it happens
        if (_busy || _closed || _drag != null || _front == null || !Native.IsIconic(h) || _cards.Any(c => c.Win.Handle == h)) return;
        var here = Here(); if (here.Find(w => w.Handle == h) is not { } win || !InFront(win)) return;
        _app.Tracker.Kept.Remove(h); _coming.Remove(h); _out.Remove(h); _cards.Insert(0, Fresh(win)); _aim = 0; if (Steady) { Trade(Array.Empty<IntPtr>(), new[] { h }); Line(h); } var front = Front(here); if (front.All(w => Key(w.App) != _front)) _front = front.Count == 0 ? null : Key(front[0].App); Peek(); Settle();
    }

    /// <summary>Is this window on its way back? It still counts as minimized for a moment.</summary>
    private bool Coming(IntPtr h) => _coming.TryGetValue(h, out var until) && Environment.TickCount64 < until;
    internal async void Expect(IntPtr h) { _coming[h] = Environment.TickCount64 + 1500; await System.Threading.Tasks.Task.Delay(1600); if (!_closed && _coming.Remove(h)) Update(); } // it never came: back to the strip

    /// <summary>Called when windows open, close, or the active app changes.</summary>
    public void Update()
    {
        if (_busy || _closed || _drag != null) { _missed = true; return; } _missed = false;
        var here = Here(); var real = Native.GetForegroundWindow(); var active = here.Find(w => w.Handle == real)?.App ?? (_app.ScreenOf(_app.Tracker.Foreground) == _mon.Handle ? _app.Tracker.ActiveApp : null); var before = _front; // what is really in front is never put aside. An app used on another screen changes nothing here
        if (active != null && here.Any(w => w.App == active && !w.Minimized)) _front = Key(active);
        else if (_front != null && !here.Any(w => Key(w.App) == _front && !w.Minimized)) _front = null;
        if (_front == null && active == null && _app.ScreenOf(_app.Tracker.Foreground) != _mon.Handle && ByUse(here.Where(w => !w.Minimized && !_put.Contains(w.Handle))) is { Count: > 0 } open) _front = Key(open[0].App); // the user is at another screen: here the app used last stays in front
        foreach (var w in here) if (w.Minimized && !Coming(w.Handle)) _app.Tracker.Kept.Remove(w.Handle);
        if (_front != null) _cleared.Clear(); var kept = Kept(here); bool held = false;
        if (kept.Count > 0)
        {
            _front ??= Key(ByUse(kept)[0].App); held = kept.Any(w => Key(w.App) == _front);
            if (held) _app.Tracker.Kept.UnionWith(here.Where(w => Key(w.App) == _front && !w.Minimized).Select(w => w.Handle)); else { _app.Tracker.Kept.ExceptWith(here.Select(w => w.Handle)); _app.NoGuest(); } // another app was brought in: from now on one at a time
        }

        var starts = here.Where(w => !w.Minimized).ToDictionary(w => w.Handle, w => Local(_app.Place(w.Handle))); // newly set-aside ones fly from the screen
        if (_front != null) _app.Quietly(() =>
        {
            foreach (var w in here) if (!InFront(w) && !w.Minimized) { _app.Hush(); _put.Add(w.Handle); w.PutAside(); }
            if (_front == before || held || !Grouped(_front)) return;
            bool any = false; foreach (var w in here) if (Key(w.App) == _front && w.Minimized && _put.Remove(w.Handle)) { any = true; _app.Hush(); Expect(w.Handle); Native.ShowWindowAsync(w.Handle, 4); } // the rest of the group comes along
            if (any) Native.SetWindowPos(_app.Tracker.Foreground, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        });
        _put.RemoveWhere(h => !Native.IsWindow(h)); foreach (var w in here) if (InFront(w) && !w.Minimized) { _put.Remove(w.Handle); _coming.Remove(w.Handle); }

        var aside = ByUse(here.Where(w => !InFront(w) || w.Minimized && !Coming(w.Handle))); bool arrived = false; IntPtr last = default;
        if (Steady) { _order.RemoveAll(h => !Native.IsWindow(h)); var side = aside.Select(w => w.Handle).ToHashSet(); last = aside.Select(w => w.Handle).FirstOrDefault(h => _out.Contains(h)); Trade(here.Select(w => w.Handle).Where(h => !side.Contains(h)), aside.Select(w => w.Handle)); aside = InOrder(aside); }
        foreach (var c in _cards.Where(c => aside.All(w => w.Handle != c.Win.Handle)).ToList()) Remove(c);
        foreach (var w in aside) if (_cards.All(c => c.Win.Handle != w.Handle)) { arrived |= _out.Contains(w.Handle); _cards.Add(_out.Contains(w.Handle) && w.Minimized && !_put.Contains(w.Handle) ? Fresh(w) : NewCard(w, starts.GetValueOrDefault(w.Handle))); }
        _cards.Sort((a, b) => aside.FindIndex(w => w.Handle == a.Win.Handle) - aside.FindIndex(w => w.Handle == b.Win.Handle));
        if (Steady) Line(last); else if (arrived) _aim = 0; if ((_front != before && !held || arrived) && before != null && _cards.Count > 0) Peek();
        var front = Front(here); _out = front.Select(w => w.Handle).ToHashSet(); Settle(); Ready(front);
    }

    /// <summary>Something changed while a window was flying or being dragged: look again, once Windows has caught up.</summary>
    private async void Catch() { if (!_missed) return; await System.Threading.Tasks.Task.Delay(300); if (_missed) Update(); }

    /// <summary>Shows the strip for a moment after a switch, so the window is seen arriving.</summary>
    private void Peek() { _peeking = true; _peek.Stop(); _peek.Start(); }

    /// <summary>Decides whether the strip has room, and sends every card to its place.</summary>
    public void Reveal() { if (!_busy && !_closed && _drag == null) Settle(); }
    private void Settle()
    {
        _shown = _drag != null || _inside || !Yielding && (_peeking || _app.Settings.StageStrip == "always" || !Covered() && !(_app.Settings.StageHideEmpty && Empty)); Arrange();
    }
    private void Arrange()
    {
        _aim = Math.Clamp(_snap.IsEnabled ? _aim : Math.Round(_aim), 0, _cards.Count - Shows); int first = (int)Math.Round(_aim);
        for (int i = 0; i < _cards.Count; i++) { if (Numbered) _cards[i].Digit.Text = i < 9 ? (i + 1).ToString() : ""; if (_cards[i] != _drag) Send(_cards[i], i - _aim - (Shows - 1) / 2.0); }
        for (int i = 0; i < 2; i++)
        {
            int n = i == 0 ? first : _cards.Count - first - Shows; var (box, text) = _more[i]; bool on = _shown && n > 0; if (on) { text.Text = L.T("{0} more", n); System.Windows.Automation.AutomationProperties.SetName(box, text.Text); }
            Canvas.SetLeft(box, (Strip / K - box.Width) / 2); Canvas.SetTop(box, i == 0 ? First / K - 38 : (First + Shows * Step) / K - Gap + 30);
            if (on != box.IsVisible) { box.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) box.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }.Paced()); }
        }
        bool pad = _shown && _inside && _cards.Count > Seats; _pad.Visibility = pad ? Visibility.Visible : Visibility.Collapsed; if (pad) { _pad.Height = (Shows * Step) / K + 60; Canvas.SetTop(_pad, First / K - 50); } // so that the wheel also turns between two pictures
    }
    /// <summary>Turns the wheel by so many pictures.</summary>
    private void Scroll(double by) { double to = Math.Clamp(_aim + by, 0, _cards.Count - Shows); if (to == _aim || _busy || _closed) return; _aim = to; if (_drag != null) Arrange(); else Settle(); }

    /// <summary>On the way from the edge or from one picture to the next: the strip stays open for a moment, as long as the pointer moves and stays within it.</summary>
    private bool Crossing()
    {
        if (!_inside || _input.IsMouseOver || _cards.Count == 0 || Environment.TickCount64 - _off > 1500 || !Native.GetCursorPos(out var p)) return false; int l = Right ? _mon.Bounds.Right - (int)Span : _mon.Bounds.Left;
        bool moved = p.X != _was.X || p.Y != _was.Y; _was = p; return moved && p.X >= l && p.X < l + Span && p.Y >= _mon.Bounds.Top && p.Y < _mon.Bounds.Bottom;
    }
    private bool Yielding => _app.Settings.HideMaximized && _app.Tracker.MaximizedOn(_mon.Handle) || _app.Focus.Dimming;
    /// <summary>Every window on this screen is minimized: only the desktop is left.</summary>
    private bool Empty => !_app.Tracker.Windows.Any(w => !w.Minimized && Native.IsWindowVisible(w.Handle) && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle);
    private bool Covered()
    {
        int l = Right ? _mon.Bounds.Right - (int)Strip : _mon.Bounds.Left, r = l + (int)Strip;
        return _app.Tracker.Windows.Any(w => (InFront(w) || _app.Stay.Has(w.Handle)) && !w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == _mon.Handle && Native.GetWindowRect(w.Handle, out var x) && x.Left < r - Margin && x.Right > l + Margin);
    }

    // ---- the wheel --------------------------------------------------------------------------------------------

    private double End => (Seats - 1) / 2.0; private static double Angle(double slot) => Math.Clamp(slot * Spoke, -1.4, 1.4);
    /// <summary>Pictures beyond the first and last one fade while they turn out of sight.</summary>
    private double Clear(double slot) => Math.Clamp(1 + End - Math.Abs(slot), 0, 1);
    /// <summary>Where a picture stands on the wheel: the middle one is the largest and furthest from the edge.</summary>
    private Rect Seat(Card c, double slot)
    {
        if (c.Size.W == 0) c.Size = Measure(c.Win); double end = Math.Max(1, End), rim = end * Step / Math.Sin(end * Spoke), a = Angle(slot), rest = Math.Cos(2 * Spoke), size = 0.6 + 0.4 * Math.Cos(a);
        double f = Math.Min(Wide / c.Size.W, High / c.Size.H) * size, w = c.Size.W * f, h = c.Size.H * f, x = Margin + Bulge * K * (Math.Cos(a) - rest) / (1 - rest);
        return new Rect(Right ? _mon.Bounds.Width - x - w : x, _mon.Bounds.Height / 2.0 + rim * Math.Sin(a) - h / 2, w, h);
    }
    /// <summary>Sends a card to its place. One that is on the wheel already turns with it; any other flies there.</summary>
    private void Send(Card c, double slot)
    {
        bool seen = _shown && Clear(slot) > 0; var to = Seat(c, slot); if (!_shown) to.X += (Right ? 1 : -1) * (Span + 30 * K);
        if (c.Now.Width < 1) c.Now = new Rect(to.X + (Right ? 1 : -1) * Strip, to.Y, to.Width, to.Height); // no known start: slide in from the edge
        if (c.Rides && _shown) { if (c.Goal == slot && c.To == to) return; c.Goal = slot; c.To = to; Wake(); return; }
        if (!seen && c.Thumbs.Length == 0) { c.From = c.To = c.Now = to; c.At = c.Goal = slot; c.Speed = 0; c.Rides = _shown; c.Away = !_shown; c.Tilt = c.ToTilt = 1; c.Fade = c.ToFade = Clear(slot); c.Done = null; c.Seconds = 0; Hide(c); return; } // nothing to be seen moving
        if (seen) Register(c); if (!c.Rides && c.Away == !_shown && c.To == to && c.ToTilt == 1) return;
        c.Rides = false; c.Away = !_shown; c.At = c.Goal = slot; c.Speed = 0; c.From = c.Now; c.To = to; c.FromFade = c.Fade; c.ToFade = Clear(slot); Go(c, 1, 0.42, _shown ? () => c.Rides = true : () => { Release(c); Hide(c); });
    }
    /// <summary>One step of a card on the turning wheel. Those out of sight hold no pictures.</summary>
    private bool Ride(Card c, double dt)
    {
        double pull = (Motion.Simple ? 420 : 210) * _app.Settings.AnimationSpeed, force = pull * (c.Goal - c.At) - 2 * Math.Sqrt(pull) * c.Speed; c.Speed += force * dt; c.At += c.Speed * dt; // comes to rest without swinging past
        c.Flat += (c.Speed * c.Speed / (c.Speed * c.Speed + 2) - c.Flat) * (1 - Math.Exp(-dt / 0.04));
        bool there = _saver || Math.Abs(c.Goal - c.At) < 0.003 && Math.Abs(c.Speed) < 0.03 && c.Flat < 0.02; if (there) { c.At = c.Goal; c.Speed = c.Flat = 0; }
        c.Now = there ? c.To : Seat(c, c.At); c.Fade = c.ToFade = Clear(c.At); if (c.Fade > 0) Register(c); else if (c.Thumbs.Length > 0) { Release(c); Hide(c); } return there;
    }
    private static void Hide(Card c) { foreach (var e in c.Parts) e.Visibility = Visibility.Collapsed; }
    private Native.SIZE Measure(Win w) { var r = _app.Place(w.Handle); return new Native.SIZE { W = Math.Max(1, r.Width), H = Math.Max(1, r.Height) }; }
    private void Go(Card c, double tilt, double seconds, Action? done)
    {
        c.FromTilt = c.Tilt; c.ToTilt = tilt; if (!_ticking) _saver = Power.Read().Saver; c.Start = Stopwatch.GetTimestamp(); c.Seconds = _saver ? 0.001 : seconds * Motion.Length / _app.Settings.AnimationSpeed; c.Done = done; Wake();
    }

    // ---- switching --------------------------------------------------------------------------------------------

    /// <summary>
    /// The chosen window flies out to its place, with the rest of its group, while those in front shrink into the strip. They stay if they
    /// belong to the same app or group, or if the window is joining them.
    /// </summary>
    private void Switch(Card c, bool join = false, IEnumerable<Card>? along = null)
    {
        if (_busy || c.Flying) return; if (!join && along == null && Mate(c) is { } mate) { Together(c, mate); return; } _busy = true; string key = Key(c); var here = Here(); bool with = join || key == _front || Kept(here).Any(w => Key(w.App) == key);
        if (!with && Grouped(key)) _flying.AddRange(_cards.Where(x => x != c && Key(x) == key).Reverse()); if (along != null) _flying.AddRange(along); _flying.Add(c); // the chosen one last: it gets the keyboard
        foreach (var x in _flying) { x.Flying = true; x.Hover = false; Register(x); _cards.Remove(x); }
        if (!with) Aside(here.Where(w => Key(w.App) != key && !w.Minimized), Front(here), _flying); else if (Steady) Trade(_flying.Select(x => x.Win.Handle), Array.Empty<IntPtr>());
        _front = key; _shown = true; Arrange();
        foreach (var x in _flying) { x.From = x.Now; x.To = Local(_app.Place(x.Win.Handle)); x.FromFade = x.Fade; x.ToFade = 1; x.Rides = false; Go(x, 0, 0.36, x == c ? Landed : null); }
    }
    /// <summary>The picture of the window that stands beside this one (Pairs.cs), if Pier put that aside as well.</summary>
    private Card? Mate(Card c) => _app.Pairs?.Mate(c.Win.Handle) is { } h && h != IntPtr.Zero && _put.Contains(h) ? _cards.Find(x => x.Win.Handle == h && !x.Flying) : null;
    private void Together(Card c, Card mate)
    {
        var here = Here(); var gone = here.Where(w => !w.Minimized).ToList(); if (gone.Count > 0) Aside(gone, Front(here), new() { mate, c }); _app.Tracker.Kept.ExceptWith(here.Select(w => w.Handle)); _app.Tracker.Kept.Add(c.Win.Handle); _app.Tracker.Kept.Add(mate.Win.Handle); _app.NoGuest(); Switch(c, true, new[] { mate });
    }
    private void Landed()
    {
        _app.Hush(); _app.Quietly(() => { foreach (var x in _flying) { _put.Remove(x.Win.Handle); Expect(x.Win.Handle); x.Win.Activate(); } });
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) }; // the real window is up before its picture goes
        t.Tick += (_, _) => { t.Stop(); if (_flying.Count > 1 && _flying.SkipLast(1).Any(x => x.Win.Handle == Native.GetForegroundWindow())) _flying[^1].Win.Activate(); /* one that runs as administrator takes the keyboard when it opens (Native.ShowWindowAsync) */ _flying.ForEach(Remove); _flying.Clear(); _busy = false; Peek(); if (!_closed) { _app.Tracker.UpdateForeground(); Settle(); Catch(); } }; t.Start();
    }
    /// <summary>Puts windows aside, and gives those that were in front their pictures at the top of the strip.</summary>
    /// <param name="come">The pictures whose windows take their place, if any.</param>
    private void Aside(IEnumerable<Win> wins, List<Win> front, List<Card>? come = null)
    {
        var from = front.Select(w => Local(_app.Place(w.Handle))).ToList(); _app.Quietly(() => { foreach (var w in wins) { _app.Hush(); _app.Tracker.Kept.Remove(w.Handle); _put.Add(w.Handle); w.PutAside(); } });
        for (int i = 0; i < front.Count; i++) _cards.Insert(i, NewCard(front[i], from[i])); if (Steady) { Trade(come?.Select(c => c.Win.Handle) ?? Array.Empty<IntPtr>(), front.Select(w => w.Handle)); Line(front.Count > 0 ? front[0].Handle : default); } else if (front.Count > 0) _aim = 0;
    }
    private List<IntPtr> _cleared = new(); // what Clear put aside, until something else comes to the front
    internal bool Idle => !_busy && !_closed && _drag == null;
    /// <summary>The desktop was clicked: put the front app aside as well. Returns the windows that went.</summary>
    public List<IntPtr> Clear()
    {
        if (!Idle || _front == null) return new(); var mine = Front(Here()); if (mine.Count == 0) return new();
        Aside(mine, mine); _front = null; Peek(); Settle(); return _cleared = mine.Select(w => w.Handle).ToList();
    }
    /// <summary>Brings back together what Clear put aside, the window used last in front.</summary>
    public void Back()
    {
        if (!Idle || _front != null) return; var cards = _cleared.Select(h => _cards.Find(c => c.Win.Handle == h)).OfType<Card>().ToList(); _cleared = new(); if (cards.Count == 0) return;
        _app.Tracker.Kept.UnionWith(cards.Select(c => c.Win.Handle)); Switch(cards[0], true, cards.Skip(1).Reverse());
    }
    /// <summary>These windows come out of the strip and join those in front. Done when they have landed.</summary>
    internal async System.Threading.Tasks.Task Bring(List<Win> wins)
    {
        var cards = wins.Select(w => _cards.Find(c => c.Win.Handle == w.Handle)).OfType<Card>().ToList(); if (!Idle || cards.Count == 0) return; _app.Tracker.Kept.UnionWith(Front(Here()).Concat(wins).Select(w => w.Handle)); _app.NoGuest();
        Switch(cards[0], true, cards.Skip(1).Reverse()); for (int i = 0; i < 100 && (_busy || cards.Any(c => c.Win.Minimized)); i++) await System.Threading.Tasks.Task.Delay(20);
    }
    /// <summary>Some of the windows in front go to the strip, and the others stay.</summary>
    internal void Send(List<IntPtr> windows)
    {
        if (!Idle) return; var front = Front(Here()); var go = front.Where(w => windows.Contains(w.Handle)).ToList(); var stay = front.Except(go).ToList(); if (go.Count == 0) return; bool used = windows.Contains(Native.GetForegroundWindow());
        Aside(go, go); _front = stay.Count > 0 ? Key(stay[0].App) : null; if (used && stay.Count > 0) stay[0].Activate(); Peek(); Settle();
    }
    /// <summary>The apps in front on this screen.</summary>
    internal List<string> FrontApps() => Front(Here()).Select(w => w.App.Id).Distinct().ToList();
    /// <summary>Brings the open windows of these apps to the front together, in place of those that are there now. False if none of them is open on this screen.</summary>
    internal async System.Threading.Tasks.Task<bool> Bring(List<string> apps)
    {
        for (int i = 0; i < 25 && !Idle; i++) await System.Threading.Tasks.Task.Delay(30); if (!Idle) return true;
        var here = Here(); var mine = ByUse(here.Where(w => apps.Contains(w.App.Id, StringComparer.OrdinalIgnoreCase))); if (mine.Count == 0) return false;
        var gone = here.Where(w => !w.Minimized && !mine.Contains(w)).ToList(); if (gone.Count > 0) Aside(gone, Front(here).Where(gone.Contains).ToList());
        _app.Tracker.Kept.ExceptWith(here.Select(w => w.Handle)); _app.Tracker.Kept.UnionWith(mine.Select(w => w.Handle)); _app.NoGuest(); // as after coming to a workspace: together until another app is brought in
        var cards = mine.Select(w => _cards.Find(c => c.Win.Handle == w.Handle)).OfType<Card>().ToList();
        if (cards.Count > 0) Switch(cards[0], true, cards.Skip(1).Reverse()); else { _front = Key(mine[0].App); mine[0].Activate(); Peek(); Settle(); } return true;
    }
    /// <summary>Brings out the window at the end of the strip; repeated use walks through all of them.</summary>
    public void Next() { if (_cards.Count > 0) Switch(Steady && ByUse(_cards.Select(c => c.Win))[^1] is var last ? _cards.Find(c => c.Win == last)! : _cards[^1]); }

    // A window opened beside the others stays with them in Kept, so nothing is saved: they part again once another app is brought in.
    /// <summary>This window joins those in front. For one that was just opened, before anyone looks at it.</summary>
    internal void Join(Win w) { var front = Front(Here().Where(x => x.Handle != w.Handle).ToList()); if (front.Count > 0) { _app.Tracker.Kept.UnionWith(front.Select(x => x.Handle)); _app.Tracker.Kept.Add(w.Handle); } }
    internal bool HasCard(IntPtr h) => _cards.Any(c => c.Win.Handle == h);
    /// <summary>Brings a window out of the strip without sending those in front away.</summary>
    internal async void Beside(Win w)
    {
        for (int i = 0; i < 25 && _busy; i++) await System.Threading.Tasks.Task.Delay(30); if (_closed || _busy || _cards.Find(c => c.Win.Handle == w.Handle) is not { } card) return;
        Join(w); Switch(card, _app.Tracker.Kept.Contains(w.Handle));
    }

    internal bool HasFront => _front != null;
    /// <summary>What the keyboard switcher offers: the windows in front, then the strip from top to bottom. If the strip keeps its order, the one used last comes first here.</summary>
    internal List<Win> Choices() { var side = _cards.Select(c => c.Win).Where(w => Native.IsWindow(w.Handle)); return Front(Here()).Concat(Steady ? ByUse(side) : side).ToList(); }
    internal async void Choose(Win win)
    {
        for (int i = 0; i < 25 && _busy; i++) await System.Threading.Tasks.Task.Delay(30); // the last switch is just landing
        if (_closed || !Native.IsWindow(win.Handle)) return; if (_cards.Find(c => c.Win.Handle == win.Handle) is { } card) Switch(card); else win.Activate();
    }

    /// <summary>Closes a window at the side. If it is still there after a while, or a dialog is open, it has a question for the user: then it comes out.</summary>
    internal async void Shut(Win w)
    {
        _app.Close(new[] { w });
        for (int i = 0; i < 25 && !w.Blocked; i++) { await System.Threading.Tasks.Task.Delay(100); if (_closed || !Native.IsWindow(w.Handle) || !Native.IsWindowVisible(w.Handle)) return; }
        if (w.Minimized) Choose(w);
    }

    // ---- cards ------------------------------------------------------------------------------------------------

    private Card NewCard(Win win, Rect from)
    {
        var c = new Card { Win = win, Now = from, Icon = new Image { Width = 34, Height = 34, IsHitTestVisible = false }, Name = Ui.Label("", 11.5) }; LoadIcon(c.Icon, win.App); c.Name.MaxWidth = _app.Settings.StageSize - 40;
        c.Label = new Border { Child = c.Name, Padding = new Thickness(8, 2, 8, 3), CornerRadius = Looks.R(8), Opacity = 0, IsHitTestVisible = false }.Themed(Border.BackgroundProperty, Looks.On ? "Accent" : "Panel"); if (Looks.On) { c.Label.Padding = new Thickness(11, 3, 11, 4); c.Name.FontWeight = FontWeights.SemiBold; c.Name.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent"); }
        c.Hit = new Border { Background = _edge.Fill }; c.Digit = Ui.Label("", 11.5); c.Digit.FontWeight = FontWeights.SemiBold;
        c.Number = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Opacity = 0, IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = Centred(c.Digit) }.Themed(Border.BackgroundProperty, "Panel");
        c.Shut = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Opacity = 0, Child = Ui.Button(Centred(Ui.Glyph("\uE711", 10)), () => { c.Hover = false; Shut(win); }, new Thickness(0), 12) }.Themed(Border.BackgroundProperty, "Panel");
        Retitle(c); System.Windows.Automation.AutomationProperties.SetName(c.Shut, L.T("Close"));
        foreach (var part in new[] { c.Hit, c.Shut }) { part.MouseEnter += (_, _) => { if (_drag != null) return; Retitle(c); c.Hover = true; Wake(); }; part.MouseLeave += (_, _) => { if (_drag != null) return; c.Hover = false; Wake(); }; }
        c.Hit.MouseLeftButtonDown += (_, e) => { e.Handled = true; _press = c; _pressAt = e.GetPosition(_canvas); c.Hit.CaptureMouse(); };
        c.Hit.MouseMove += (_, e) => { if (_press == c && !_busy) Pull(c, e.GetPosition(_canvas)); };
        c.Hit.MouseLeftButtonUp += (_, e) => { e.Handled = true; bool dragged = _drag == c, click = _press == c; _press = _drag = null; c.Hit.ReleaseMouseCapture(); if (dragged) Drop(c, e.GetPosition(_canvas)); else if (click) Switch(c); };
        c.Hit.LostMouseCapture += (_, _) => { if (_drag != c) return; _press = _drag = null; Return(c); };
        c.Hit.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true; var m = new ContextMenu(); string t = win.Title, key = Key(c); m.Items.Add(Ui.Item(t.Length > 60 ? t[..57] + "…" : t, () => Switch(c)));
            m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Close", () => Shut(win)));
            if (Grouped(key))
            {
                m.Items.Add(Ui.Item("Close all in group", () => Here().Where(w => Key(w.App) == key).ToList().ForEach(Shut)));
                m.Items.Add(Ui.Item("Save as a named set…", () => StageSets.Ask(_app, Ids(key), null)));
                m.Items.Add(Ui.Item("Ungroup", () => { _app.Settings.StageGroups.RemoveAll(g => Name(g) == key); _app.Settings.Save(); Update(); }));
            }
            else m.Items.Add(Ui.Item("Keep out of Stage Manager", () => { _app.Settings.StageExcluded.Add(win.App.Id); _app.Settings.Save(); foreach (var h in _cards.Where(x => x.Win.App == win.App).Select(x => x.Win.Handle).Concat(_app.Tracker.Windows.Where(w => w.App == win.App && _app.PutAside(w.Handle)).Select(w => w.Handle)).Distinct().ToList()) { Native.ShowWindowAsync(h, 4); _app.HandOver(h, IntPtr.Zero, false, false); /* no stage has it any more, or it would open again when Pier ends */ } _app.UpdateStages(); }));
            _menu = true; m.Closed += (_, _) => { _menu = false; _leave.Start(); }; Ui.Open(_input, m);
        };
        foreach (var part in c.Parts) _canvas.Children.Add(part); return c;
    }
    private static FrameworkElement Centred(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
    private static void Retitle(Card c) { string t = c.Win.Title; if (t.Length == 0) t = c.Win.App.Name; if (c.Name.Text == t) return; c.Name.Text = t; System.Windows.Automation.AutomationProperties.SetName(c.Hit, t); }
    private async void LoadIcon(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(34 * K));

    // ---- grouping by dragging ---------------------------------------------------------------------------------

    /// <summary>The picture follows the pointer; the one it would join lights up.</summary>
    private void Pull(Card c, Point at)
    {
        _dragAt = at; if (_drag == null) { if ((at - _pressAt).Length < 8) return; _drag = c; Release(c); Register(c); _roll.Start(); } // registered again, so it is drawn above the others
        c.Pull = (at - _pressAt) * K; c.Dirty = true; var over = Under(c, at); foreach (var x in _cards) x.Hover = x == over; Wake();
    }
    private Card? Under(Card c, Point at) => _cards.FirstOrDefault(x => x != c && Clear(x.Goal) == 1 && at.Y * K >= x.To.Top - 10 * K && at.Y * K <= x.To.Bottom + 10 * K && at.X >= -20 && at.X <= Span / K + 20);
    private void Drop(Card c, Point at)
    {
        _roll.Stop(); var over = Under(c, at); foreach (var x in _cards) x.Hover = false; string mine = Key(c);
        bool inward = Right ? at.X < -60 : at.X > Span / K + 60, front = over == null && inward && _front != null;
        if (over != null && Key(over) != mine && Merge(Ids(Key(over)), Ids(mine))) { Return(c); Update(); }
        else if (front && (_front == mine || Merge(Ids(_front!), Ids(mine)))) { c.Now = Rect.Offset(c.Now, c.Pull); c.Pull = default; Switch(c, true); }
        else Return(c);
    }
    private void Return(Card c) { _roll.Stop(); c.From = c.Now = Rect.Offset(c.Now, c.Pull); c.Pull = default; c.Rides = false; c.To = default; Settle(); _leave.Start(); Catch(); }
    internal void Hold(int card, Point at) { _press = _cards[card]; _pressAt = at; }
    /// <summary>Asks Windows for as many columns as movement needs; the others come when the picture stands still.</summary>
    private void Register(Card c) { if (c.Thumbs.Length > 0) return; c.Thumbs = Pictures(c.Win.Handle, Some); c.Used = 0; c.Dirty = true; Source(c); }
    private void Complete(Card c) { if (c.Thumbs.Length is 0 or >= Columns) return; c.Thumbs = c.Thumbs.Concat(Pictures(c.Win.Handle, Columns - c.Thumbs.Length)).ToArray(); Source(c); }
    private void Source(Card c)
    {
        c.Source = c.Size.W > 0 ? c.Size : Measure(c.Win); if (c.Thumbs.Length > 0) { Native.DwmQueryThumbnailSourceSize(c.Thumbs[0], out var s); if (s.W > 0 && s.H > 0) c.Source = s; }
    }
    private static void Release(Card c) { foreach (var t in c.Thumbs) Native.DwmUnregisterThumbnail(t); c.Thumbs = Array.Empty<IntPtr>(); }
    private void Remove(Card c) { Release(c); _cards.Remove(c); foreach (var part in c.Parts) _canvas.Children.Remove(part); }
    private Rect Local(Native.RECT r) => new(r.Left - _mon.Bounds.Left, r.Top - _mon.Bounds.Top, Math.Max(1, r.Width), Math.Max(1, r.Height));

    // ---- drawing ----------------------------------------------------------------------------------------------

    private void Wake() { if (_ticking || _closed) return; _ticking = true; _saver = Power.Read().Saver; _last = Stopwatch.GetTimestamp(); _pacer ??= new Pacer(Tick); _pacer.Limit = Motion.Rate(); _pacer.Start(); }
    private void Tick()
    {
        if (_lit != null && !_cards.Contains(_lit)) { _light!.Put(null); _lit = null; } long now = Stopwatch.GetTimestamp(); double dt = (now - _last) / (double)Stopwatch.Frequency; _last = now; bool moving = false; var all = _cards.Concat(_flying).ToList();
        if (dt > 0.05) { long lost = now - (long)((dt - 0.011) * Stopwatch.Frequency); foreach (var c in all) c.Start += now - Math.Max(lost, Math.Min(now, c.Start)); dt = 0.011; } // Windows can stop drawing for a quarter of a second: go on from there, don't jump
        foreach (var c in all)
        {
            if (c == _lit && (c.Flying || c.Bare)) { _light!.Put(null); _lit = null; }
            double t = c.Seconds <= 0 ? 1 : (now - c.Start) / (double)Stopwatch.Frequency / c.Seconds; bool turning = c.Rides && c != _drag && (c.At != c.Goal || c.Speed != 0); double goal = c.Hover && !c.Flying && !turning ? 1 : 0;
            bool done = t >= 1, lifted = Math.Abs(goal - c.Lift) < 0.004; c.Lift = lifted ? goal : c.Lift + (goal - c.Lift) * (1 - Math.Exp(-dt / 0.06));
            if (!c.Rides) c.Flat *= Math.Exp(-dt / 0.04);
            if (c.Rides && c != _drag)
            {
                bool there = !turning || Ride(c, Math.Min(dt, Motion.Simple ? 0.034 : 0.02)); if (!turning && lifted && !c.Dirty) continue;
                bool near = Math.Abs(c.Goal - c.At) < 0.04 && Math.Abs(c.Speed) < 0.7; /* the last few pixels: no longer fast enough to need few columns */ Draw(c, near && lifted ? Columns : Motion.Simple ? Few : Some, turning && !there); c.Dirty = false; moving |= !there || !lifted || turning && c.Hover /* now it may rise */; continue;
            }
            if (c.Dirty || !done || !lifted || c.Done != null || c.Tilt != c.ToTilt || c.Fade != c.ToFade || c.Now != c.To)
            {
                if (done) c.Soft = false; double f = done ? 1 : c.Flying || c.Soft ? Smooth(t) : Spring(t); c.Tilt = done ? c.ToTilt : Math.Clamp(c.FromTilt + (c.ToTilt - c.FromTilt) * Smooth(Math.Min(1, t * 1.15)), 0, 1);
                c.Fade = done ? c.ToFade : Mix(c.FromFade, c.ToFade, Math.Min(1, t * 1.6)); c.Now = done ? c.To : new Rect(Mix(c.From.X, c.To.X, f), Mix(c.From.Y, c.To.Y, f), Math.Max(1, Mix(c.From.Width, c.To.Width, f)), Math.Max(1, Mix(c.From.Height, c.To.Height, f)));
                bool still = done && lifted && c.Pull == default; Draw(c, still && !c.Flying ? Columns : Few); c.Dirty = false; moving |= !done || !lifted;
                if (done && c.Done is { } act) { c.Done = null; act(); }
            }
        }
        if (!moving) { _ticking = false; _pacer!.Stop(); if (_cards.Any(c => c.Dirty)) Wake(); }
    }
    private static double Mix(double a, double b, double t) => a + (b - a) * t;
    private static double Smooth(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    private static double Spring(double t) => 1 - Math.Exp(-6.5 * t) * Math.Cos(5.2 * t) * (1 - t); // arrives, dips slightly past, settles

    private void Draw(Card c, int fine, bool bare = false)
    {
        if (fine == Columns) Complete(c); int cols = Math.Min(c.Thumbs.Length, fine); if (cols == 0) return;
        double turn = c.Tilt * Turn * (1 - 0.35 * c.Flat) * (1 - 0.62 * c.Lift) * (1 - Math.Min(1, c.Pull.Length / Strip)), grow = 1 + 0.1 * c.Lift * c.Tilt, sin = Math.Sin(turn), cos = Math.Cos(turn);
        double w = c.Now.Width * grow, h = c.Now.Height * grow, mid = c.Now.Y + c.Now.Height / 2 + c.Pull.Y, x0 = (Right ? c.Now.Right : c.Now.X) + c.Pull.X, far = w * 2.1, slant = c.Tilt * (1 - 0.9 * c.Flat) * (1 - 0.7 * c.Lift) * (1 - Math.Min(1, c.Pull.Length / Strip)) * 0.34 * Math.Sin(Angle(c.At)); // like spokes: those above lean up, those below down
        int Edge(int i) { double u = (double)i / cols; return (int)Math.Round(x0 + (Right ? -1 : 1) * w * u * cos * far / (far + w * u * sin)); }
        int last = Edge(cols); byte strong = (byte)Math.Round(255 * Math.Clamp(c.Fade, 0, 1)); bool more = cols > c.Used;
        // Windows may draw in the middle of this. In the right order two columns then overlap for a moment instead of leaving a gap: the one that moves over its neighbour goes first.
        // When the number of columns changes, new ones come before the others get narrower, and surplus ones go last.
        bool Waits(int i) => more || c.Used == cols && (Right ? -1 : 1) * (Edge(i + 1) - c.Edges[i + 1]) < 0;
        for (int one = 0, end; one < cols; one = end + 1) { end = one; while (end + 1 < cols && Waits(end)) end++; for (int i = end; i >= one; i--) Put(i); }
        for (int i = 0; i <= cols; i++) c.Edges[i] = Edge(i);
        void Put(int i)
        {
            // The outer edge is nearest the viewer; the picture recedes towards the middle of the screen.
            double u0 = (double)i / cols, u1 = (double)(i + 1) / cols, dm = far / (far + w * (u0 + u1) / 2 * sin), half = h * dm / 2, lean = slant * w * (u0 + u1) / 2 * cos * dm; int start = Edge(i), next = Edge(i + 1);
            double a = Right ? 1 - u1 : u0;
            var q = new Native.THUMBPROPS
            {
                Flags = 1 | 2 | 4 | 8, Opacity = strong, Visible = next != start && strong > 0,
                Dest = new Native.RECT { Left = Math.Min(start, next), Right = Math.Max(start, next), Top = (int)Math.Round(mid + lean - half), Bottom = (int)Math.Round(mid + lean + half) },
                Source = new Native.RECT { Left = (int)Math.Round(a * c.Source.W), Right = (int)Math.Round((a + 1.0 / cols) * c.Source.W), Top = 0, Bottom = c.Source.H }
            };
            Native.DwmUpdateThumbnailProperties(c.Thumbs[i], ref q);
        }
        if (c.Used != cols) { var off0 = new Native.THUMBPROPS { Flags = 8, Visible = false }; for (int i = cols; i < c.Thumbs.Length; i++) Native.DwmUpdateThumbnailProperties(c.Thumbs[i], ref off0); c.Used = cols; }
        // The strip window is redrawn whole, so nothing in it moves along with a picture: icons go at the start and come back at the end.
        bool usable = !c.Flying && c.ToFade > 0.99;
        if (bare || fine != Columns && c.Lift == 0) { if (!c.Bare) { c.Bare = true; c.Icon.Opacity = c.Label.Opacity = c.Number.Opacity = c.Shut.Opacity = 0; c.Shut.Visibility = Visibility.Collapsed; if (!usable) c.Hit.Visibility = Visibility.Collapsed; } return; }
        if (c.Bare) { c.Bare = false; foreach (var part in new UIElement[] { c.Icon, c.Number }) part.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop }.Paced()); }
        // Icon, name, close button and click area, in the strip window's own coordinates.
        var m = Rect.Offset(c.Now, c.Pull); double off = Right ? _mon.Bounds.Width - Span : 0, x = (m.X - off) / K, y = m.Y / K, ww = m.Width / K, hh = m.Height / K, seen = c.Flying ? 0 : c.Tilt * c.Fade;
        c.Hit.Visibility = c.Icon.Visibility = c.Label.Visibility = usable ? Visibility.Visible : Visibility.Collapsed; double from = Right ? (last - off) / K : x, to = Right ? x + ww : (last - off) / K; c.Hit.Width = Math.Max(1, to - from) + 8; c.Hit.Height = hh + 20; Canvas.SetLeft(c.Hit, from - 4); Canvas.SetTop(c.Hit, y - 4);
        c.Icon.Opacity = seen; Canvas.SetLeft(c.Icon, Right ? x + ww - 28 : x - 6); Canvas.SetTop(c.Icon, y + hh - 20 + 4 * c.Lift);
        c.Number.Visibility = usable && Numbered && c.Digit.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; c.Number.Opacity = seen; Canvas.SetLeft(c.Number, Right ? x + ww - 38 : x + 20); Canvas.SetTop(c.Number, y + hh - 30 + 4 * c.Lift);
        if (_light != null && (c.Hover && c.Lift > 0 || c == _lit))
        {
            bool on = usable && c.Lift > 0.02 && _drag == null; if (!on) { if (c == _lit) { _light.Put(null); _lit = null; } }
            else // the pictures lie beneath this window, so the ground leaves them free
            {
                _lit = c; double far1 = far / (far + w * sin); double Half(double dm) => h * dm / 2 / K; double midY = mid / K, lean = slant * w * cos * far1 / K, near = Right ? x + ww : x, end = (last - off) / K;
                double top = Math.Min(midY - Half(1), midY + lean - Half(far1)), low = Math.Max(midY + Half(1), midY + lean + Half(far1)), l = Math.Min(near, end), r = Math.Max(near, end); l -= 11; double up = top - 11;
                var hole = new StreamGeometry(); using (var g = hole.Open()) { g.BeginFigure(new Point(near - l, midY - Half(1) - up), true, true); g.LineTo(new Point(end - l, midY + lean - Half(far1) - up), false, false); g.LineTo(new Point(end - l, midY + lean + Half(far1) - up), false, false); g.LineTo(new Point(near - l, midY + Half(1) - up), false, false); } hole.Freeze();
                _light.Hole = hole; _light.Opacity = c.Lift * seen; _light.Put(new Rect(new Point(l, up), new Point(r + 11, low + 15)));
            }
        }
        c.Label.Opacity = c.Lift * seen; Canvas.SetLeft(c.Label, Right ? x + 4 : x + 32); Canvas.SetTop(c.Label, y + hh + 2 + 4 * c.Lift);
        c.Shut.Visibility = usable && c.Lift > 0.05 && _drag == null ? Visibility.Visible : Visibility.Collapsed; c.Shut.Opacity = c.Lift * seen; Canvas.SetLeft(c.Shut, Right ? x + ww - 14 : x - 10); Canvas.SetTop(c.Shut, y + hh / 2 - hh * grow / 2 - 10);
    }
    internal void Point(int card) { for (int i = 0; i < _cards.Count; i++) _cards[i].Hover = i == card; Wake(); }

    /// <summary>Stops, and brings back every window that Stage Manager itself had put aside.</summary>
    public void Dispose()
    {
        if (_closed) return; _closed = true; _pacer?.Stop(); if (Steady) _orders[_mon.Device] = _order; else _orders.Remove(_mon.Device);
        _leave.Stop(); _enter.Stop(); _peek.Stop(); _roll.Stop(); _snap.Stop(); foreach (var c in _cards.Concat(_flying).ToList()) Remove(c); Ready(Array.Empty<Win>()); Ui.CloseOwned(_hwnd); _input.Close(); _layer.Dispose();
    }
    /// <summary>Shows everything set aside again, then the front app, unless Pier's own Settings window is being used. Windows on other workspaces are only added to the list.</summary>
    public void BringBack(HashSet<IntPtr> later, bool front = true) { foreach (var h in _put.ToList()) if (Native.IsWindow(h)) { if (!Workspace.Has(h)) later.Add(h); /* also one that is open now: Windows may still minimize it */ else if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 4); } _put.Clear(); if (front && _front != null) _app.Tracker.Windows.FirstOrDefault(w => Key(w.App) == _front && !w.Minimized)?.Activate(); }
    internal IEnumerable<IntPtr> PutAside => _put;
    /// <summary>A window goes to another screen, or comes from there: only the strip where it stands may count it as put aside.</summary>
    internal void Count(IntPtr h, bool put) { if (put) _put.Add(h); else _put.Remove(h); }
    /// <summary>Takes over the windows that stand on this screen; the other screens have their own.</summary>
    internal void Adopt(IEnumerable<IntPtr> windows) { foreach (var h in windows) if (Native.MonitorFromWindow(h, 2) == _mon.Handle) _put.Add(h); }
    internal bool Holds(Native.POINT p) => p.X >= _mon.Bounds.Left && p.X < _mon.Bounds.Right && p.Y >= _mon.Bounds.Top && p.Y < _mon.Bounds.Bottom;
}
