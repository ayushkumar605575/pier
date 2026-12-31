using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Puts windows into halves, thirds and quarters, by shortcut key or by dragging to a screen edge.
/// The timer runs only while a window is being dragged.
/// </summary>
internal sealed class Snapper : IDisposable
{
    /// <summary>Each place as fractions of the free screen area: x, y, width, height.</summary>
    public static readonly Dictionary<string, (string Name, double X, double Y, double W, double H)> Places = new()
    {
        ["left"] = ("Left half", 0, 0, .5, 1), ["right"] = ("Right half", .5, 0, .5, 1), ["top"] = ("Top half", 0, 0, 1, .5), ["bottom"] = ("Bottom half", 0, .5, 1, .5),
        ["topleft"] = ("Top left quarter", 0, 0, .5, .5), ["topright"] = ("Top right quarter", .5, 0, .5, .5), ["bottomleft"] = ("Bottom left quarter", 0, .5, .5, .5), ["bottomright"] = ("Bottom right quarter", .5, .5, .5, .5),
        ["third1"] = ("Left third", 0, 0, 1 / 3d, 1), ["third2"] = ("Middle third", 1 / 3d, 0, 1 / 3d, 1), ["third3"] = ("Right third", 2 / 3d, 0, 1 / 3d, 1), ["fill"] = ("Fill the screen", 0, 0, 1, 1),
        ["sixth1"] = ("Sixth: top left", 0, 0, 1 / 3d, .5), ["sixth2"] = ("Sixth: top middle", 1 / 3d, 0, 1 / 3d, .5), ["sixth3"] = ("Sixth: top right", 2 / 3d, 0, 1 / 3d, .5),
        ["sixth4"] = ("Sixth: bottom left", 0, .5, 1 / 3d, .5), ["sixth5"] = ("Sixth: bottom middle", 1 / 3d, .5, 1 / 3d, .5), ["sixth6"] = ("Sixth: bottom right", 2 / 3d, .5, 1 / 3d, .5),
        ["ninth1"] = ("Ninth: top left", 0, 0, 1 / 3d, 1 / 3d), ["ninth2"] = ("Ninth: top middle", 1 / 3d, 0, 1 / 3d, 1 / 3d), ["ninth3"] = ("Ninth: top right", 2 / 3d, 0, 1 / 3d, 1 / 3d),
        ["ninth4"] = ("Ninth: middle left", 0, 1 / 3d, 1 / 3d, 1 / 3d), ["ninth5"] = ("Ninth: middle", 1 / 3d, 1 / 3d, 1 / 3d, 1 / 3d), ["ninth6"] = ("Ninth: middle right", 2 / 3d, 1 / 3d, 1 / 3d, 1 / 3d),
        ["ninth7"] = ("Ninth: bottom left", 0, 2 / 3d, 1 / 3d, 1 / 3d), ["ninth8"] = ("Ninth: bottom middle", 1 / 3d, 2 / 3d, 1 / 3d, 1 / 3d), ["ninth9"] = ("Ninth: bottom right", 2 / 3d, 2 / 3d, 1 / 3d, 1 / 3d)
    };
    /// <summary>Sixths and ninths are only for large screens, so they are offered only if the user wants them (Settings.SnapFine).</summary>
    public static bool Fine(string place) => place.StartsWith("sixth") || place.StartsWith("ninth");
    /// <summary>One of those above, or one of the user's own.</summary>
    internal (double X, double Y, double W, double H)? Spot(string what) => Places.TryGetValue(what, out var p) ? (p.X, p.Y, p.W, p.H) : OwnPlaces.Find(_app.Settings, what) is { } o ? (o.X, o.Y, o.W, o.H) : null;
    /// <summary>Shortcuts offered in Settings. None use letters, which Ctrl+Alt needs for typing on some keyboards.</summary>
    public static readonly (string Action, string Keys)[] Suggested =
    {
        ("snap:left", "Ctrl+Alt+Left"), ("snap:right", "Ctrl+Alt+Right"), ("snap:fill", "Ctrl+Alt+Up"), ("snap:center", "Ctrl+Alt+Down"), ("snap:topleft", "Ctrl+Alt+Home"), ("snap:topright", "Ctrl+Alt+PageUp"),
        ("snap:bottomleft", "Ctrl+Alt+End"), ("snap:bottomright", "Ctrl+Alt+PageDown"), ("snap:undo", "Ctrl+Alt+Back"),
        ("stageswitch", "Ctrl+Alt+Space"), ("switch", "Ctrl+Alt+Return"), ("minimize", "Ctrl+Alt+M"), ("dockkeys", "Ctrl+Alt+F3"), ("tasks", "Ctrl+Alt+F6"),
        ("swapscreens", "Ctrl+Alt+F7"), ("gather", "Ctrl+Alt+F8"), ("tidy", "Ctrl+Alt+F9"), ("pointer", "Ctrl+Alt+F10"), ("drop", "Ctrl+Alt+F11"),
        ("goleft", "Ctrl+Alt+Shift+Left"), ("goright", "Ctrl+Alt+Shift+Right"), ("goup", "Ctrl+Alt+Shift+Up"), ("godown", "Ctrl+Alt+Shift+Down")
    };
    public static void UseSuggested(Settings s) { foreach (var (a, k) in Suggested) if (!s.Hotkeys.ContainsKey(a) && !s.Hotkeys.ContainsValue(k)) s.Hotkeys[a] = k; }

    private sealed class Memory { public Native.RECT Before, Placed; public double Scale = 1; public string Place = ""; public int Step; public bool Max; } // Scale: of the screen on which Before was taken
    private readonly App _app; private readonly Dictionary<IntPtr, Memory> _windows;
    private readonly Native.WinEventProc _cb; private IntPtr _hook; private readonly DispatcherTimer _drag = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
    /// <summary>A window is being dragged. Pier hears of that only while snapping is on.</summary>
    internal bool Dragging => _moving != IntPtr.Zero;
    private IntPtr _moving; private Native.RECT _start; private bool _wasMax, _moved; private double _scale = 1; private string? _zone; private Native.MonitorInfo? _zoneMon; private Window? _hint; private Glider? _sheet; private List<Native.MonitorInfo> _mons = new();

    /// <param name="old">The one before a rebuild: the new one goes on with the old places of the windows.</param>
    public Snapper(App app, Snapper? old = null)
    {
        _app = app; _windows = old?._windows ?? new(); _cb = OnDrag; _drag.Tick += (_, _) => { if (!Native.IsWindow(_moving)) { _drag.Stop(); _moving = IntPtr.Zero; _zone = null; Hint(); return; } /* closed while it was dragged */ Native.GetCursorPos(out var p); Follow(p); };
        if (app.Settings.SnapDrag) _hook = Native.Listen(0x000A, 0x000B, _cb); // a window starts or stops being dragged
    }

    /// <summary>Turns Windows' own edge snapping off while Pier's is on, for this session only, and puts it back. Win+arrow keys keep working.</summary>
    public static void TakeOver(Settings s, bool on)
    {
        if (on)
        {
            if (s.SavedDocking == null) { int v = 0; Native.SystemParametersInfoW(0x90, 0, ref v, 0); s.SavedDocking = v; s.Save(); }
            Native.SystemParametersInfoW(0x91, 0, IntPtr.Zero, 0);
        }
        else if (s.SavedDocking is int old) { Native.SystemParametersInfoW(0x91, (uint)old, IntPtr.Zero, 0); s.SavedDocking = null; s.Save(); }
    }

    /// <summary>The pixels a place covers, with the same gap around and between windows.</summary>
    public static Native.RECT Area(double x, double y, double w, double h, Native.RECT work, int gap)
    {
        double W = work.Width - gap, H = work.Height - gap; int l = work.Left + gap + (int)Math.Round(x * W), t = work.Top + gap + (int)Math.Round(y * H);
        return new Native.RECT { Left = l, Top = t, Right = work.Left + (int)Math.Round((x + w) * W), Bottom = work.Top + (int)Math.Round((y + h) * H) };
    }
    /// <summary>The other way round: the fractions of a place that covers these pixels.</summary>
    public static (double X, double Y, double W, double H) Part(Native.RECT at, Native.RECT work, int gap)
    {
        double W = work.Width - gap, H = work.Height - gap, x = (at.Left - work.Left - gap) / W, y = (at.Top - work.Top - gap) / H; return (Math.Round(x, 6), Math.Round(y, 6), Math.Round((at.Right - work.Left) / W - x, 6), Math.Round((at.Bottom - work.Top) / H - y, 6));
    }
    internal int Gap(Native.MonitorInfo m) => (int)Math.Round(_app.Settings.SnapGap * m.Scale);

    // ---- shortcuts ------------------------------------------------------------------------------------------

    public void Run(string what)
    {
        var h = Halves.Beside; if (h == IntPtr.Zero) h = _app.Tracker.Foreground; else Halves.Leave(true); if (_app.Tracker.Fullscreen || !_app.Tracker.Windows.Any(w => w.Handle == h && !w.Minimized)) return;
        var mons = Native.Monitors(); var mon = mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)); if (mon == null) return;
        Native.GetWindowRect(h, out var now);
        if (what == "undo") { _app.Pairs?.Leave(h); if (!_windows.Remove(h, out var old)) return; if (old.Max) _ = Large(old.Before); else _ = Put(h, old.Before, false, old.Scale != mon.Scale); return; }
        async Task Large(Native.RECT at) { int x = (at.Left + at.Right) / 2, y = (at.Top + at.Bottom) / 2; if (mons.Find(m => x >= m.Bounds.Left && x < m.Bounds.Right && y >= m.Bounds.Top && y < m.Bounds.Bottom) is { } home && home.Handle != mon.Handle) await Put(h, at, false, true); /* it was maximized on another screen */ Native.ShowWindowAsync(h, 3); }
        if (what == "center")
        {
            var f = Frame(h); int w = Math.Min(f.Width, mon.Work.Width), t = Math.Min(f.Height, mon.Work.Height), l = mon.Work.Left + (mon.Work.Width - w) / 2, y = mon.Work.Top + (mon.Work.Height - t) / 2;
            Remember(h, now, "center", 0); _ = Put(h, new Native.RECT { Left = l, Top = y, Right = l + w, Bottom = y + t }, true); return;
        }
        if (what == "next")
        {
            if (mons.Count < 2) return; bool max = IsMax(h); if (max) now = Native.NormalRect(h); var to = mons[(mons.IndexOf(mon) + 1) % mons.Count]; double fx = (double)to.Work.Width / mon.Work.Width, fy = (double)to.Work.Height / mon.Work.Height;
            int L(int v) => to.Work.Left + (int)((v - mon.Work.Left) * fx); int T(int v) => to.Work.Top + (int)((v - mon.Work.Top) * fy);
            Remember(h, now, "next", 0); _ = Take(new Native.RECT { Left = L(now.Left), Right = L(now.Right), Top = T(now.Top), Bottom = T(now.Bottom) }); return;
            async Task Take(Native.RECT at) { await Put(h, at, false, true); if (max) Native.ShowWindowAsync(h, 3); } // a maximized window stays maximized, as with Windows' own keys
        }
        if (Spot(what) == null) return;
        int step = _windows.TryGetValue(h, out var m) && m.Place == what && Near(now, m.Placed) ? (m.Step + 1) % 3 : 0; // pressed again: half, two thirds, one third
        if (_app.Pairs?.Keeps(h, what) == true) _ = Again(); else { Place(h, what, mon, step); Halves.Offer(_app, h, what, step, mon); }
        async Task Again() { await Place(h, what, mon, step); if (_app.Pairs?.Fit(h, false) is not { } fit || !await fit) Halves.Offer(_app, h, what, step, mon); } // the window beside it takes the rest
    }
    /// <summary>The fractions of a place. The halves have three sizes: a half, two thirds and a third.</summary>
    internal (double X, double Y, double W, double H)? Half(string what, int step)
    {
        if (Spot(what) is not { } spot) return null; var (x, y, w, t) = spot; double part = step == 0 ? .5 : step == 1 ? 2 / 3d : 1 / 3d;
        if (what is "left" or "right") { w = part; x = what == "left" ? 0 : 1 - part; } else if (what is "top" or "bottom") { t = part; y = what == "top" ? 0 : 1 - part; } return (x, y, w, t);
    }

    internal Task Place(IntPtr h, string what, Native.MonitorInfo mon, int step = 0)
    {
        if (Half(what, step) is not var (x, y, w, t)) return Task.CompletedTask;
        Native.GetWindowRect(h, out var now); Remember(h, _moving == h && !_wasMax ? _start : now, what, step); return Put(h, Area(x, y, w, t, mon.Work, Gap(mon)), true, mon.Handle != Native.MonitorFromWindow(h, 2));
    }
    /// <summary>For a window that is placed with others (Tidy). Its old place is noted, so "Back to its old place" works for it alone.</summary>
    internal Task Lay(IntPtr h, Native.RECT to) { Native.GetWindowRect(h, out var now); Remember(h, now, "tidy", 0); return Put(h, to, true); }
    internal void Forget(IntPtr h) => _windows.Remove(h);
    /// <summary>A window has another size now and still counts as placed (Pairs.cs). The next press of its key begins with a half.</summary>
    internal void Settle(IntPtr h, bool first) { if (!_windows.TryGetValue(h, out var m)) return; Native.GetWindowRect(h, out m.Placed); if (first) m.Step = 2; }
    private void Remember(IntPtr h, Native.RECT now, string place, int step)
    {
        foreach (var gone in _windows.Keys.Where(k => !Native.IsWindow(k)).ToList()) _windows.Remove(gone);
        bool max = _moving == h ? _wasMax : IsMax(h); if (max) now = Native.NormalRect(h); // its size before it was maximized
        bool known = _windows.TryGetValue(h, out var m); if (m == null) _windows[h] = m = new Memory();
        if (!known || max || !Same(now, m.Placed)) { m.Before = now; m.Max = max; m.Scale = _moving == h ? _scale : ScaleOf(h, Native.Monitors()); } // new, or changed by hand since
        m.Place = place; m.Step = step; _app.Pairs?.Placed(h, place);
    }
    private static double ScaleOf(IntPtr h, List<Native.MonitorInfo> mons) { var at = Native.MonitorFromWindow(h, 2); return mons.Find(m => m.Handle == at)?.Scale ?? 1; }
    /// <summary>Is this window still where Pier put it?</summary>
    public bool Holds(IntPtr h) => _windows.TryGetValue(h, out var m) && Spot(m.Place) != null && Native.GetWindowRect(h, out var r) && Near(r, m.Placed);
    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;
    private static bool Near(Native.RECT a, Native.RECT b) => Math.Abs(a.Left - b.Left) + Math.Abs(a.Top - b.Top) + Math.Abs(a.Right - b.Right) + Math.Abs(a.Bottom - b.Bottom) < 8;
    private static bool Same(Native.RECT a, Native.RECT b) => Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height) < 8;

    /// <summary>The visible edge of a window. Windows adds an invisible border around it for resizing.</summary>
    internal static Native.RECT Frame(IntPtr h) { if (Native.DwmGetWindowAttribute(h, 9, out Native.RECT r, 16) == 0) return r; Native.GetWindowRect(h, out r); return r; }
    /// <summary>
    /// For a program that Windows scales by itself: the place with nothing of it, not even the unseen border, on a screen with another scale. Windows converts each corner
    /// with the scale of the screen it is on, so a window whose border reaches over the edge would get a wrong height and hang off the screen.
    /// </summary>
    internal static Native.RECT Apart(Native.RECT r, List<Native.MonitorInfo> screens)
    {
        long On(Native.MonitorInfo m) => Math.Max(0L, Math.Min(r.Right, m.Bounds.Right) - Math.Max(r.Left, m.Bounds.Left)) * Math.Max(0, Math.Min(r.Bottom, m.Bounds.Bottom) - Math.Max(r.Top, m.Bounds.Top));
        if (screens.Count < 2 || screens.MaxBy(On) is not { } own || On(own) == 0) return r; var b = own.Bounds; int border = (int)Math.Ceiling(10 * own.Scale);
        foreach (var m in screens.Where(m => m.Scale != own.Scale && On(m) > 0).ToList())
        {
            // a border is cut off; a window that reaches over further keeps its size and moves
            if (m.Bounds.Left >= b.Right) { int over = r.Right - b.Right; if (over > border) r.Left = Math.Max(b.Left, r.Left - over); r.Right = b.Right; }
            else if (m.Bounds.Right <= b.Left) { int over = b.Left - r.Left; if (over > border) r.Right = Math.Min(b.Right, r.Right + over); r.Left = b.Left; }
            else if (m.Bounds.Top >= b.Bottom) { int over = r.Bottom - b.Bottom; if (over > border) r.Top = Math.Max(b.Top, r.Top - over); r.Bottom = b.Bottom; }
            else if (m.Bounds.Bottom <= b.Top) { int over = b.Top - r.Top; if (over > border) r.Bottom = Math.Min(b.Bottom, r.Bottom + over); r.Top = b.Top; }
        }
        return r;
    }
    internal async Task Put(IntPtr h, Native.RECT to, bool visible, bool otherScreen = false)
    {
        const uint Flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | 0x4000; // asynchronous: a hung app can't hold Pier up
        long style = (long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE);
        if ((style & 0x01000000) != 0) { Native.ShowWindowAsync(h, 9); for (int i = 0; i < 20 && ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0; i++) await Task.Delay(15); }
        for (int pass = 0; pass < (otherScreen ? 2 : 1); pass++) // a screen with another scale makes Windows resize it once in between
        {
            Native.GetWindowRect(h, out var r); var f = visible ? Frame(h) : r; int l = to.Left - (f.Left - r.Left), t = to.Top - (f.Top - r.Top), w = to.Width + r.Width - f.Width, high = to.Height + r.Height - f.Height;
            if ((style & 0x00040000) == 0) { l = to.Left + (to.Width - r.Width) / 2; t = to.Top + (to.Height - r.Height) / 2; Native.SetWindowPos(h, IntPtr.Zero, l, t, 0, 0, Flags | Native.SWP_NOSIZE); } // can't be resized
            else { var at = Native.Unaware(h) ? Apart(new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + high }, Native.Monitors()) : new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + high }; Native.SetWindowPos(h, IntPtr.Zero, at.Left, at.Top, at.Width, at.Height, Flags); }
            await Task.Delay(120);
        }
        if (_windows.TryGetValue(h, out var m)) Native.GetWindowRect(h, out m.Placed);
    }

    // ---- dragging -------------------------------------------------------------------------------------------

    private void OnDrag(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (ev == 0x000A)
        {
            if (!_app.Tracker.Windows.Any(w => w.Handle == h)) return;
            _moving = h; _moved = false; _wasMax = IsMax(h); Native.GetWindowRect(h, out _start); _mons = Native.Monitors(); _scale = ScaleOf(h, _mons); _zone = null; _drag.Start();
        }
        else if (h == _moving && h != IntPtr.Zero) { Native.GetCursorPos(out var p); Drop(p); }
    }
    // The same for a window that Pier moves itself (Grab.cs), of which Windows says nothing.
    internal void Take(IntPtr h, Native.RECT at) { _moving = h; _moved = true; _wasMax = IsMax(h); _start = at; _mons = Native.Monitors(); _scale = ScaleOf(h, _mons); _zone = null; }
    /// <summary>The window leaves the place that Pier gave it: its old size, in the pixels of the screen it is on now. Null if it isn't in such a place.</summary>
    internal Native.RECT? Let(IntPtr h)
    {
        if (!Holds(h) || !_windows.Remove(h, out var m)) return null; double by = ScaleOf(h, Native.Monitors()) / m.Scale; var r = m.Before; r.Right = r.Left + (int)Math.Round(r.Width * by); r.Bottom = r.Top + (int)Math.Round(r.Height * by); return r;
    }
    /// <summary>Which place the pointer asks for: sides are halves, corners quarters, top fills, bottom gives thirds.</summary>
    public static string? Zone(int x, int y, Native.RECT b, double scale)
    {
        int edge = (int)(8 * scale), cy = b.Height / 5; bool l = x < b.Left + edge, r = x >= b.Right - edge, t = y < b.Top + edge, d = y >= b.Bottom - edge;
        if (l || r) return (y < b.Top + cy ? "top" : y >= b.Bottom - cy ? "bottom" : "") + (l ? "left" : "right");
        if (t) return "fill"; if (d) return "third" + Math.Clamp((x - b.Left) * 3 / b.Width + 1, 1, 3); return null;
    }
    internal void Follow(Native.POINT p)
    {
        if (_moving == IntPtr.Zero) return; Native.GetWindowRect(_moving, out var now); string? zone = null; Native.MonitorInfo? mon = null;
        _moved |= _wasMax ? now.Left != _start.Left || now.Top != _start.Top : now.Width == _start.Width && now.Height == _start.Height && (now.Left != _start.Left || now.Top != _start.Top); // not resized
        if (_moved) // stays so for the whole drag: on the way to a screen with another scale Windows changes the size too
        { mon = _mons.Find(m => p.X >= m.Bounds.Left && p.X < m.Bounds.Right && p.Y >= m.Bounds.Top && p.Y < m.Bounds.Bottom); if (mon != null) zone = Zone(p.X, p.Y, mon.Bounds, mon.Scale); }
        if (zone == _zone && mon == _zoneMon) return; _zone = zone; _zoneMon = mon; Hint();
    }
    /// <summary>True if the window goes to one of the places.</summary>
    internal bool Drop(Native.POINT p)
    {
        if (_moving == IntPtr.Zero) return false; Follow(p); _drag.Stop(); var h = _moving; var zone = _zone; var mon = _zoneMon; _sheet?.Leave(null); /* the window comes to where it is */ _zone = null; Hint(); Native.GetWindowRect(h, out var now);
        if (zone != null && mon != null) { Place(h, zone, mon); Halves.Offer(_app, h, zone, 0, mon); }
        else if (_windows.TryGetValue(h, out var m) && (Same(now, m.Placed) || _moved && Same(_start, m.Placed)) && !Near(now, m.Placed)) // pulled away: back to its old size under the pointer
        {
            double grown = _wasMax || _start.Width == 0 ? 1 : (double)now.Width / _start.Width, scale = _mons.Select(o => o.Scale).DefaultIfEmpty(_scale).MinBy(o => Math.Abs(o / _scale - grown)) / m.Scale; // the old size, in the pixels of the screen it is on now
            _windows.Remove(h); int w = (int)Math.Round(m.Before.Width * scale), high = (int)Math.Round(m.Before.Height * scale); double at = now.Width == 0 ? 0 : Math.Clamp((double)(p.X - now.Left) / now.Width, 0, 1); int l = p.X - (int)(at * w); _ = Put(h, new Native.RECT { Left = l, Top = now.Top, Right = l + w, Bottom = now.Top + high }, false, scale != 1);
        }
        _moving = IntPtr.Zero; return zone != null && mon != null;
    }
    /// <summary>Shows where the window would go, just behind the window being dragged.</summary>
    private void Hint()
    {
        if (_zone == null || _zoneMon == null) { _hint?.Hide(); _sheet?.Leave(_moving == IntPtr.Zero ? null : Frame(_moving)); return; }
        var (_, x, y, w, t) = Places[_zone]; var a = Area(x, y, w, t, _zoneMon.Work, Gap(_zoneMon));
        if (Looks.On) // glass that comes out of the window and goes from place to place
        {
            var high = Looks.High(_app.Settings); Color Of(byte strong) => Color.FromArgb(strong, high.R, high.G, high.B); if ((_sheet ??= new()).Go(_app.Settings, _zoneMon, Frame(_moving), a, Looks.R(10).TopLeft * _zoneMon.Scale, _moving, Of(0x40), Of(0xC0), 1.5 * _zoneMon.Scale)) { _hint?.Hide(); return; }
        }
        if (_hint == null)
        {
            _hint = new Window { Title = "Pier Snap", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, IsHitTestVisible = false };
            _hint.Content = new Grid { Children = { new Border { CornerRadius = Looks.R(10), Opacity = 0.28 }.Themed(Border.BackgroundProperty, "Accent"), new Border { CornerRadius = Looks.R(10), BorderThickness = new Thickness(2) }.Themed(Border.BorderBrushProperty, "Accent") } };
            var own = Ui.Handle(_hint); Native.MakeOverlay(own); Native.SetWindowLongPtrW(own, Native.GWL_EXSTYLE, new IntPtr((long)Native.GetWindowLongPtrW(own, Native.GWL_EXSTYLE) | 0x20)); // clicks go through
        }
        _hint.Show(); Ui.Put(Ui.Handle(_hint), a.Left, a.Top, a.Width, a.Height, after: _moving);
    }
    public void Dispose() { if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; _drag.Stop(); _hint?.Close(); _hint = null; _sheet?.End(); }
}
