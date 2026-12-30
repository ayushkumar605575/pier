using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Moves a window from anywhere in it while a key such as Alt is held, or with the right button changes its size. For that Windows has to ask Pier about every event of the mouse, so this exists only
/// while the user has turned it on, on a thread of its own that nothing else can hold up, and all but a press with the key held goes on at
/// once, unread and unnoted. Pier hears of no key: it asks whether Alt, Ctrl, Shift or Win is held, and only at such a press.
/// Windows can't be asked to move the window itself, as with its title bar: it does so only for a press that has reached the window, and this one must not.
/// </summary>
internal sealed class Grab : IDisposable
{
    public static readonly (string Key, string Name, int Mods)[] Keys = { ("Alt", "Alt", 1), ("Ctrl+Alt", "Ctrl+Alt", 3), ("Alt+Shift", "Alt+Shift", 5), ("Win", "Windows key", 8) };
    private const uint Flags = Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | 0x4000; // asynchronous: a hung app can't hold Pier up
    private readonly App _app; private readonly Pacer _pace; private readonly Native.MouseProc _cb; private IntPtr _hook; private Dispatcher? _own; private volatile bool _closed;
    private volatile int _mods; private volatile bool _sizes; private volatile HashSet<IntPtr> _may = new();

    public Grab(App app)
    {
        _app = app; _cb = On; _pace = new Pacer(Frame); Look(); app.Tracker.Changed += Look; Microsoft.Win32.SystemEvents.SessionSwitch += OnSession;
        new Thread(() =>
        {
            _own = Dispatcher.CurrentDispatcher; _hook = Native.HookMouse(_cb); if (_closed) { Free(); return; } Dispatcher.Run(); Free();
        }) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Pier mouse" }.Start();
    }
    private void OnSession(object s, Microsoft.Win32.SessionSwitchEventArgs e) => _app.Dispatcher.BeginInvoke(() => { if (!_closed && Moving) { long at = Volatile.Read(ref _at); End(new Native.POINT { X = (int)(at >> 32), Y = (int)at }); } });
    private void Free() { if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }

    /// <summary>Which windows may be moved, for the other thread. Asked again when windows come and go, and when the settings change.</summary>
    public void Look()
    {
        var s = _app.Settings; _mods = Keys.First(k => k.Key == s.GrabKey).Mods; _sizes = s.GrabSize; _may = _app.Tracker.Windows.Where(w => !s.GrabSkip.Contains(w.App.Id)).Select(w => w.Handle).ToHashSet();
    }

    // ---- on the thread of the mouse: short, and never waiting for anything ----------------------------------

    private int _state, _eat /* the release of a button whose press was held back, but which no longer has the window */; private bool _right; private IntPtr _hit; private Native.POINT _from; private Native.RECT _place; private long _at; // 0 nothing, 1 the press is held back, 2 the window moves; _at: where the pointer is, both numbers in one
    private IntPtr On(int code, IntPtr what, IntPtr about)
    {
        int m = (int)what; if (code != 0 || m == 0x200 && _state == 0 || m is not (0x200 or 0x201 or 0x202 or 0x204 or 0x205)) return Native.CallNextHookEx(IntPtr.Zero, code, what, about);
        if (m is 0x201 or 0x204)
        {
            bool right = m == 0x204; if (_state == 2) { var last = Spot(about); _app.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => End(last)); } /* the button was let go where no hook hears it: on the lock screen, or while Windows asked for permission. Or it is the other one */
            _eat = _state != 0 && _right != right ? _right ? 0x205 : 0x202 : _eat == m + 1 ? 0 : _eat; _state = 0;
            if ((!right || _sizes) && Native.ModsHeld() == _mods && Marshal.ReadIntPtr(about, 24) != Native.HandedOn) { var p = Spot(about); if (Movable(p) is var h && h != IntPtr.Zero && (!right || Resizes(h))) { _right = right; _hit = h; _from = p; Native.GetWindowRect(h, out _place); _state = 1; return new IntPtr(1); } }
        }
        else if (m == 0x200)
        {
            var p = Spot(about); Volatile.Write(ref _at, Pack(p));
            if (_state == 1 && Math.Abs(p.X - _from.X) + Math.Abs(p.Y - _from.Y) > 6) { _state = 2; var h = _hit; var from = _from; var was = _place; bool size = _right; _own!.BeginInvoke(Native.PressNothing); _app.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Begin(h, from, was, size)); } // the interface may be busy for a moment, so it gets the places of this drag, and the key that keeps the menu shut doesn't wait for it
        }
        else if (m == _eat) { _eat = 0; return new IntPtr(1); }
        else if (_state != 0 && m == (_right ? 0x205 : 0x202))
        {
            bool moved = _state == 2; _state = 0; if (moved) { var p = Spot(about); Volatile.Write(ref _at, Pack(p)); _app.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => End(p)); } else { bool again = _right; _own!.BeginInvoke(() => Native.HandOnClick(again)); } // after this event has gone
            return new IntPtr(1); // the window never saw the press
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, what, about);
    }
    /// <summary>Only a window with a border to drag, and not a maximized one.</summary>
    private static bool Resizes(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01040000) == 0x00040000;
    private static Native.POINT Spot(IntPtr about) => new() { X = Marshal.ReadInt32(about), Y = Marshal.ReadInt32(about, 4) };
    private static long Pack(Native.POINT p) => (long)p.X << 32 | (uint)p.Y;
    private IntPtr Movable(Native.POINT p) { var h = Native.GetAncestor(Native.WindowFromPoint(p), 2); var at = h; for (int i = 0; i < 8 && at != IntPtr.Zero; i++, at = Native.GetWindow(at, 4)) if (_may.Contains(at)) return WindowTracker.IsFullscreen(h) ? IntPtr.Zero : h; return IntPtr.Zero; } // a dialog counts as its app, so its owners are asked too

    // ---- on the thread of the interface ------------------------------------------------------------------------

    private IntPtr _window; private Carried? _carried; private Sized? _sized; private Native.POINT _last; private bool _zones;
    /// <summary>A window is being moved this way, or gets another size.</summary>
    public bool Moving => _window != IntPtr.Zero;
    private void Begin(IntPtr h, Native.POINT from, Native.RECT r, bool size)
    {
        if (_closed || !Native.IsWindow(h) || r.Width <= 0 || r.Height <= 0) return;
        bool free = ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x08000000) == 0; if (free && Native.GetForegroundWindow() != h) Native.TakeKeyboard(h);
        var magnet = _app.Settings.GrabAlign ? Magnet.Around(_app, h) : null; if (size) { _zones = false; _sized = new Sized(h, from, r, magnet); _carried = null; Go(h); return; }
        var c = new Carried(h, from, r) { Magnet = magnet }; _zones = _app.Settings.SnapDrag; if (_zones) _app.Snap.Take(h, r);
        bool max = ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0; // maximized, or placed by Windows or Pier: it gets its own size back, as when it is pulled by its title bar
        if (max || Native.Arranged(h)) { var to = c.Under(from, Native.NormalRect(h)); if (Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is { } mon) { _app.Hush(); Native.PlaceAs(h, to, mon, 1, false); } }
        else if (_app.Snap.Let(h) is { } old) { var to = c.Under(from, old); Native.SetWindowPos(h, IntPtr.Zero, to.Left, to.Top, to.Width, to.Height, Flags & ~Native.SWP_NOSIZE); if (_zones) _app.Snap.Take(h, to); }
        _sized = null; _carried = c; Go(h);
    }
    private void Go(IntPtr h) { _window = h; _last = default; _pace.Limit = Motion.Rate(); _pace.Start(); }
    private void Frame()
    {
        long at = Volatile.Read(ref _at); var p = new Native.POINT { X = (int)(at >> 32), Y = (int)at }; if (p.X == _last.X && p.Y == _last.Y || !(_sized?.To(p, true) ?? _carried!.To(p, Flags, true))) return; _last = p; if (_zones) _app.Snap.Follow(p);
    }
    private void End(Native.POINT p)
    {
        if (_window == IntPtr.Zero) return; _pace.Stop(); var h = _window; _window = IntPtr.Zero; if (_sized is { } sized) { sized.To(p, false); Settle(sized, h); _app.Carry(); return; } _carried!.To(p, Flags, false);
        bool placed = _zones && _app.Snap.Drop(p); if (!placed) { Reach(h, p); _app.Pairs?.Leave(h); } _app.Carry(); // it waited while the window moved
    }
    private async void Settle(Sized s, IntPtr h) { await System.Threading.Tasks.Task.Delay(120); s.Rest(); if (_app.Pairs != null) await _app.Pairs.Fit(h, true); }
    /// <summary>The upper edge of a window stays on the screen, as when it is moved by its title bar, or that could be out of reach later.</summary>
    private static async void Reach(IntPtr h, Native.POINT p)
    {
        await System.Threading.Tasks.Task.Delay(60); if (Native.Monitors().Find(m => p.X >= m.Bounds.Left && p.X < m.Bounds.Right && p.Y >= m.Bounds.Top && p.Y < m.Bounds.Bottom) is not { } mon || !Native.IsWindow(h)) return;
        int up = mon.Work.Top - Snapper.Frame(h).Top; if (up > 0 && Native.GetWindowRect(h, out var r)) Native.SetWindowPos(h, IntPtr.Zero, r.Left, r.Top + up, 0, 0, Flags);
    }

    public void Dispose() { if (_closed) return; _closed = true; _app.Tracker.Changed -= Look; Microsoft.Win32.SystemEvents.SessionSwitch -= OnSession; _pace.Stop(); _own?.InvokeShutdown(); }
}

/// <summary>
/// A window that Pier moves with the pointer. The pointer stays at the same part of it, also when it gets another size on a screen with another scale.
/// Near the edge between two such screens each size can put the window on the other screen, so its size would change with every movement. There it stays on
/// the screen where it is larger, just within its edge: the pointer is still in it then, which it wouldn't be the other way round.
/// </summary>
internal sealed class Carried
{
    private readonly IntPtr _h; private readonly double _fx, _fy; private readonly List<Native.MonitorInfo> _screens = Native.Monitors();
    private readonly bool _virtual; private readonly double _own; // Windows scales a program that doesn't know of scales, and then chooses its screen by the size the program believes in
    /// <summary>Lets its edges click into line with other windows.</summary>
    public Magnet? Magnet { get; init; }
    private Native.MonitorInfo? _on; private bool _fixed; private int _left, _calls; private Native.POINT? _asked; private Native.RECT _was; private int _late;
    public Carried(IntPtr h, Native.POINT at, Native.RECT r)
    {
        _h = h; _was = r; _fx = r.Width > 0 ? (double)(at.X - r.Left) / r.Width : 0; _fy = r.Height > 0 ? (double)(at.Y - r.Top) / r.Height : 0;
        _virtual = Native.Unaware(h); _own = Native.GetDpiForWindow(h) / 96.0; _on = _screens.Find(m => m.Handle == Native.MonitorFromWindow(h, 2));
    }
    /// <summary>A window of this size with the pointer at the same part of it.</summary>
    public Native.RECT Under(Native.POINT p, Native.RECT size) => Under(p, size.Width, size.Height);
    private Native.RECT Under(Native.POINT p, int w, int h) { int l = p.X - (int)Math.Round(_fx * w), t = p.Y - (int)Math.Round(_fy * h); return new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + h }; }

    /// <param name="wait">Leave this one out if the program hasn't done the last one yet, for a few frames at most: its size would be the old one, and a slow program would get ever more to do.</param>
    /// <returns>False if it was left out.</returns>
    public bool To(Native.POINT p, uint flags, bool wait)
    {
        if (!Native.GetWindowRect(_h, out var r)) return true; bool same = Math.Abs(r.Width - _was.Width) <= 1 && Math.Abs(r.Height - _was.Height) <= 1; _was = r;
        if (wait && same && _asked is { } a && (a.X != r.Left || a.Y != r.Top) && _late < 4) { _late++; return false; } if (_late < 4) _late = 0; // one that never goes exactly where it should isn't waited for any more
        if (!same) _calls = 0; else if (_calls > 0 && --_calls == 0 && Math.Abs(r.Width - _left) <= 1) _fixed = true; // it came to another scale and kept its size
        var to = Under(p, r); Native.RECT? then = null;
        if (_on is { } on && _calls == 0 && On(to, on) is { } next && next.Handle != on.Handle)
        {
            double f = _fixed ? 1 : next.Scale / on.Scale; var there = Under(p, (int)Math.Round(r.Width * f), (int)Math.Round(r.Height * f));
            if (f < 1 && On(there, next)?.Handle != next.Handle) to = Within(to, on);
            else { _on = next; if (f != 1) { _left = r.Width; _calls = 12; then = On(there, next)?.Handle == next.Handle ? there : Within(there, next); } }
        }
        if (Magnet != null && then == null && _calls == 0) { var f = Snapper.Frame(_h); int l = f.Left - r.Left, t0 = f.Top - r.Top; var see = Magnet.Move(new Native.RECT { Left = to.Left + l, Top = to.Top + t0, Right = to.Left + l + f.Width, Bottom = to.Top + t0 + f.Height }); to = new Native.RECT { Left = see.Left - l, Top = see.Top - t0, Right = see.Left - l + r.Width, Bottom = see.Top - t0 + r.Height }; }
        Put(to, flags); if (then is { } t) Put(t, flags); // with its new size at once, or it would be in a wrong place for a frame
        return true;
    }
    private void Put(Native.RECT r, uint flags) { Native.SetWindowPos(_h, IntPtr.Zero, r.Left, r.Top, 0, 0, flags); _asked = new Native.POINT { X = r.Left, Y = r.Top }; }

    /// <summary>The screen Windows counts a window at this place to: the one with most of it.</summary>
    private Native.MonitorInfo? On(Native.RECT r, Native.MonitorInfo of)
    {
        double f = _virtual ? _own / of.Scale : 1, right = r.Left + r.Width * f, bottom = r.Top + r.Height * f, most = 0; Native.MonitorInfo? best = null;
        foreach (var m in _screens) { double w = Math.Min(right, m.Bounds.Right) - Math.Max(r.Left, m.Bounds.Left), h = Math.Min(bottom, m.Bounds.Bottom) - Math.Max(r.Top, m.Bounds.Top); if (w > 0 && h > 0 && w * h > most) { most = w * h; best = m; } }
        return best;
    }
    /// <summary>The nearest place on the way into this screen that still counts to it.</summary>
    private Native.RECT Within(Native.RECT r, Native.MonitorInfo on)
    {
        var b = on.Bounds; int dx = Math.Clamp(r.Left, b.Left, Math.Max(b.Left, b.Right - r.Width)) - r.Left, dy = Math.Clamp(r.Top, b.Top, Math.Max(b.Top, b.Bottom - r.Height)) - r.Top; double lo = 0, hi = 1;
        Native.RECT At(double k) { int x = (int)Math.Round(dx * k), y = (int)Math.Round(dy * k); return new Native.RECT { Left = r.Left + x, Top = r.Top + y, Right = r.Right + x, Bottom = r.Bottom + y }; }
        for (int i = 0; i < 12; i++) { double k = (lo + hi) / 2; if (On(At(k), on)?.Handle == on.Handle) hi = k; else lo = k; }
        return At(Math.Min(1, hi + 0.02));
    }
}
