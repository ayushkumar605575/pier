using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Two windows that Pier put side by side belong together: if one gets another size, the other fills the rest, once, when the user lets go. And if one comes to the front, the
/// other comes with it. Nothing follows while the mouse moves, because each program would have to draw itself again for every step. Whoever moves one away ends the pair.
/// It is in memory only, and Windows is asked to tell of the end of a drag only while there is a pair.
/// </summary>
internal sealed class Pairs : IDisposable
{
    /// <summary>First: the left or upper one. One and Other are the visible edges they have together.</summary>
    private sealed class Two { public IntPtr First, Second; public bool Flat; public Native.RECT One, Other; public IntPtr Mate(IntPtr h) => h == First ? Second : First; }
    private readonly App _app; private readonly List<Two> _all = new(); private readonly Native.WinEventProc _cb; private IntPtr _hook; private bool _raising;

    public Pairs(App app) { _app = app; _cb = (_, _, h, _, _, _, _) => { if (Find(h) != null) Later(h); }; app.Tracker.Changed += Prune; app.Tracker.ForegroundChanged += Raise; }
    private Two? Find(IntPtr h) => h == IntPtr.Zero ? null : _all.Find(p => p.First == h || p.Second == h);
    /// <summary>The other window of its pair, or zero.</summary>
    public IntPtr Mate(IntPtr h) => _app.Settings.SnapFront && Find(h) is { } p ? p.Mate(h) : IntPtr.Zero;
    /// <summary>Is this the side on which the window stands beside its mate?</summary>
    public bool Keeps(IntPtr h, string place) => _app.Settings.SnapPairs && Find(h) is { } p && place == (p.Flat ? h == p.First ? "left" : "right" : h == p.First ? "top" : "bottom");

    /// <summary>Two windows stand in the two parts of a screen now.</summary>
    /// <param name="place">Where the first of them stands: left, right, top or bottom.</param>
    public async void Join(IntPtr h, string place, IntPtr other)
    {
        if (!_app.Settings.SnapPairs && !_app.Settings.SnapFront || h == other) return; if (Find(h) is { } had && had.Mate(h) == other) return; Leave(h); Leave(other); await Task.Delay(450); // both have their size by then
        if (!Stands(h) || !Stands(other) || Find(h) != null || Find(other) != null) return; bool flat = place is "left" or "right"; var (a, b) = place is "left" or "top" ? (h, other) : (other, h); var p = new Two { First = a, Second = b, Flat = flat, One = Snapper.Frame(a), Other = Snapper.Frame(b) };
        if (!Touch(p.One, p.Other, flat, Native.GetDpiForWindow(a) / 96.0)) return; _all.Add(p); if (_hook == IntPtr.Zero) _hook = Native.Listen(0x000B, 0x000B, _cb); // a window stops being moved or resized
    }
    public void Leave(IntPtr h) { if (_all.RemoveAll(p => p.First == h || p.Second == h) > 0) Rest(); }
    /// <summary>Pier gives a window a place. Any other than the one beside its mate ends the pair.</summary>
    public void Placed(IntPtr h, string place) { if (_all.Count > 0 && !Keeps(h, place)) Leave(h); }
    private void Prune() { if (_all.Count > 0 && _all.RemoveAll(p => !Native.IsWindow(p.First) || !Native.IsWindow(p.Second)) > 0) Rest(); }
    private void Rest() { if (_all.Count > 0 || _hook == IntPtr.Zero) return; Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }

    // ---- the arithmetic, without Windows calls ----------------------------------------------------------------

    internal static bool Near(Native.RECT a, Native.RECT b, int by) => Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by;
    /// <summary>Is there only a gap, or none, between the first and the second?</summary>
    internal static bool Touch(Native.RECT a, Native.RECT b, bool flat, double scale) { int gap = flat ? b.Left - a.Right : b.Top - a.Bottom, along = flat ? Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) : Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left); return Math.Abs(gap) <= 48 * scale && along > 0; }
    /// <summary>What a new size of one means for the other. Null: it was moved away, so they don't belong together any more. Otherwise the new place of the other, which may be the old one.</summary>
    internal static Native.RECT? Fill(Native.RECT was, Native.RECT now, Native.RECT mate, bool flat, bool first, double scale)
    {
        int by = (int)Math.Ceiling(3 * scale), least = (int)(120 * scale); if (!flat) { was = Turn(was); now = Turn(now); mate = Turn(mate); }
        int outer = first ? now.Left - was.Left : now.Right - was.Right, inner = first ? now.Right - was.Right : now.Left - was.Left; if (Math.Abs(outer) > by && Math.Abs(inner) > by || Math.Abs(outer) <= by && Math.Abs(inner) <= by && Math.Abs(now.Top - was.Top) > by && Math.Abs(now.Bottom - was.Bottom) > by) return null;
        if (Math.Abs(inner) > 0) if (first) mate.Left = Math.Min(mate.Left + inner, mate.Right - least); else mate.Right = Math.Max(mate.Right + inner, mate.Left + least); return flat ? mate : Turn(mate);
    }
    /// <summary>The place of the one that was resized, if the other can't get as small as it should.</summary>
    internal static Native.RECT Back(Native.RECT now, Native.RECT mate, int gap, bool flat, bool first) { if (flat) { if (first) now.Right = mate.Left - gap; else now.Left = mate.Right + gap; } else if (first) now.Bottom = mate.Top - gap; else now.Top = mate.Bottom + gap; return now; }
    private static Native.RECT Turn(Native.RECT r) => new() { Left = r.Top, Top = r.Left, Right = r.Bottom, Bottom = r.Right };

    // ---- size -------------------------------------------------------------------------------------------------

    private static bool Stands(IntPtr h) => Native.IsWindow(h) && Native.IsWindowVisible(h) && !Native.IsIconic(h) && ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) == 0;
    private static bool Resizes(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x00040000) != 0;
    private async void Later(IntPtr h) { await Task.Delay(130); await Fit(h, true); } // Windows or Pier may still put it into a place at the edge of the screen
    /// <summary>One of a pair was moved or got another size.</summary>
    /// <param name="byHand">Not by one of Pier's keys, so the next press of a key begins with a half again.</param>
    /// <returns>False if it has no mate, or has none any more.</returns>
    internal async Task<bool> Fit(IntPtr h, bool byHand)
    {
        if (Find(h) is not { } p || !Native.IsWindow(h)) return false; if (!Stands(h)) return true; // maximized for a moment, or minimized: the pair waits
        var mate = p.Mate(h); bool first = h == p.First; var was = first ? p.One : p.Other; var side = first ? p.Other : p.One; var now = Snapper.Frame(h); double k = Native.GetDpiForWindow(h) / 96.0; int near = (int)Math.Ceiling(6 * k);
        if (!Stands(mate) || !Near(Snapper.Frame(mate), side, near)) { if (!Near(now, was, near)) Leave(h); return Find(h) != null; } // it went its own way unseen
        if (Fill(was, now, side, p.Flat, first, k) is not { } to) { Leave(h); return false; }
        void Note() { p.One = Snapper.Frame(p.First); p.Other = Snapper.Frame(p.Second); _app.Snap.Settle(mate, true); if (byHand) _app.Snap.Settle(h, true); }
        if (!_app.Settings.SnapPairs || !Resizes(mate) || Near(to, side, 1)) { Note(); return true; }
        int gap = p.Flat ? p.Other.Left - p.One.Right : p.Other.Top - p.One.Bottom; await _app.Snap.Put(mate, to, true); var got = Snapper.Frame(mate); int over = p.Flat ? got.Width - to.Width : got.Height - to.Height, limit = p.Flat ? to.Width - (first ? side.Right - now.Right - gap : now.Left - gap - side.Left) : to.Height - (first ? side.Bottom - now.Bottom - gap : now.Top - gap - side.Top);
        if (_all.Contains(p) && Stands(h) && (over > 2 || limit > 2)) // the mate can't get that small: it keeps its outer edge, and the one that was resized gives back what is missing
        {
            if (over > 2) { var keep = got; if (p.Flat) { if (first) { keep.Right = side.Right; keep.Left = side.Right - got.Width; } else { keep.Left = side.Left; keep.Right = side.Left + got.Width; } } else if (first) { keep.Bottom = side.Bottom; keep.Top = side.Bottom - got.Height; } else { keep.Top = side.Top; keep.Bottom = side.Top + got.Height; } await _app.Snap.Put(mate, keep, true); got = keep; }
            await _app.Snap.Put(h, Back(now, got, gap, p.Flat, first), true);
        }
        Note(); return true;
    }

    // ---- to the front ------------------------------------------------------------------------------------------

    /// <summary>One of a pair came to the front: the other one goes directly behind it, before whatever covered it. One that the user minimized stays so.</summary>
    private async void Raise()
    {
        if (_all.Count == 0 || _raising || !_app.Settings.SnapFront) return; var h = _app.Tracker.Foreground; if (Find(h) is not { } p) return; var mate = p.Mate(h); _raising = true;
        try
        {
            for (int i = 0; i < 40 && Native.IsIconic(h); i++) await Task.Delay(25); if (!Stands(h) || Native.GetForegroundWindow() != h) return; var screen = Native.MonitorFromWindow(h, 2); if (Native.MonitorFromWindow(mate, 2) != screen && !Native.IsIconic(mate)) return; // it is still on its way
            if (_app.StageOn(screen) is not { } stage) { if (Stands(mate) && !Behind(h, mate)) Native.SetWindowPos(mate, h, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x4000); return; }
            for (int i = 0; i < 40 && (!stage.Idle || stage.HasCard(h)); i++) await Task.Delay(25); if (!_app.PutAside(mate) || _app.Tracker.Windows.FirstOrDefault(w => w.Handle == mate) is not { } win) return; // the mate is at the side: it comes back beside this one
            stage.Beside(win); for (int i = 0; i < 60 && (Native.IsIconic(mate) || !stage.Idle); i++) await Task.Delay(25); if (Stands(h) && Native.GetForegroundWindow() == mate) Native.SetForegroundWindow(h);
        }
        finally { _raising = false; if (_app.Tracker.Foreground is var now && now != h && now != mate) Raise(); }
    }
    /// <summary>Is nothing that can be seen between the two?</summary>
    private static bool Behind(IntPtr h, IntPtr mate) { for (int i = 0; i < 60 && (h = Native.GetWindow(h, 2)) != IntPtr.Zero; i++) { if (h == mate) return true; if (Native.IsWindowVisible(h) && !Native.IsIconic(h) && !WindowTracker.Cloaked(h)) return false; } return false; }

    public void Dispose() { _app.Tracker.Changed -= Prune; _app.Tracker.ForegroundChanged -= Raise; _all.Clear(); Rest(); }
}
