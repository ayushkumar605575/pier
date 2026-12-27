using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Swaps what is on two screens, or brings every window to the screen in use and sends them back. A window takes the same part of the other screen, so it doesn't
/// matter that screens differ in size and scale. Windows at the side of Stage Manager move too, from one strip to the other. Works only when a key asks for it.
/// </summary>
internal sealed class Shift
{
    /// <param name="At">The visible frame; of a maximized window the place it has otherwise.</param>
    /// <param name="Put">Minimized by Stage Manager, not by the user.</param>
    private sealed record Stand(string Screen, Native.RECT At, bool Max, bool Open, bool Put);
    private sealed record Move(Win Win, Stand From, Stand To);
    private readonly App _app; private readonly Dictionary<IntPtr, IntPtr> _travel = new(); private bool _busy;
    private readonly Dictionary<IntPtr, (Stand Was, Stand Now)> _swapped = new(), _gathered = new(); // where they were before, to put them back to the pixel

    public Shift(App app) => _app = app;
    public bool Busy => _busy;
    /// <summary>The screen a window is on its way to, or null.</summary>
    public IntPtr? Target(IntPtr h) => _travel.Count > 0 && _travel.TryGetValue(h, out var to) ? to : null;

    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;
    internal static bool Near(Native.RECT a, Native.RECT b, int off = 16) => Math.Abs(a.Left - b.Left) + Math.Abs(a.Top - b.Top) + Math.Abs(a.Right - b.Right) + Math.Abs(a.Bottom - b.Bottom) < off;
    /// <summary>The same part of another screen, and wholly on it: what hung over the edge here might be out of reach there.</summary>
    internal static Native.RECT Same(Native.RECT r, Native.RECT from, Native.RECT to)
    {
        double x = (double)to.Width / from.Width, y = (double)to.Height / from.Height; int L(int v) => to.Left + (int)Math.Round((v - from.Left) * x); int T(int v) => to.Top + (int)Math.Round((v - from.Top) * y);
        int w = Math.Min(L(r.Right) - L(r.Left), to.Width), h = Math.Min(T(r.Bottom) - T(r.Top), to.Height), l = Math.Clamp(L(r.Left), to.Left, to.Right - w), t = Math.Clamp(T(r.Top), to.Top, to.Bottom - h); return new Native.RECT { Left = l, Right = l + w, Top = t, Bottom = t + h };
    }

    private Stand? Read(Win w, List<Native.MonitorInfo> mons)
    {
        var h = w.Handle; if (mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon) return null; bool small = w.Minimized, max = small ? (Native.Placement(h).Flags & 2) != 0 : IsMax(h);
        var r = max ? Native.NormalRect(h) : small ? _app.Place(h) : Snapper.Frame(h); return r.Left < -30000 || r.Width < 1 ? null : new Stand(mon.Device, r, max, !small, _app.PutAside(h));
    }
    /// <summary>The windows that may move: not one that fills its screen, nor the drop-down app, which comes to the screen in use anyway.</summary>
    private List<(Win Win, Stand At)> All(List<Native.MonitorInfo> mons)
    {
        _app.Tracker.Rescan(); foreach (var d in new[] { _swapped, _gathered }) foreach (var h in d.Keys.Where(h => !Native.IsWindow(h)).ToList()) d.Remove(h);
        return _app.Tracker.Windows.Where(w => Native.IsWindowVisible(w.Handle) && !_app.Dropped(w.Handle) && !WindowTracker.IsFullscreen(w.Handle) && (_app.Settings.SwapMinimized || !w.Minimized || _app.PutAside(w.Handle)))
            .Select(w => (Win: w, At: Read(w, mons))).Where(x => x.At != null).Select(x => (x.Win, x.At!)).ToList();
    }
    /// <summary>How it should be on the screen it goes to. Where there is no strip, a window that stood in one is open.</summary>
    private Stand There(Stand s, Native.RECT at, Native.MonitorInfo to) => _app.StageOn(to.Handle) == null ? s with { Screen = to.Device, At = at, Open = s.Open || s.Put, Put = false } : s with { Screen = to.Device, At = at };

    /// <summary>What is on the screen in use goes to the next one, and the other way round.</summary>
    public async void Swap()
    {
        var mons = Native.Monitors(); if (_busy) return; if (mons.Count < 2) { OneScreen(); return; } int i = mons.FindIndex(m => m.Handle == _app.InUse().Handle); if (i < 0) return; var (a, b) = (mons[i], mons[(i + 1) % mons.Count]);
        var moves = new List<Move>();
        foreach (var (w, at) in All(mons).Where(x => x.At.Screen == a.Device || x.At.Screen == b.Device))
        {
            var (from, to) = at.Screen == a.Device ? (a, b) : (b, a); bool back = _swapped.TryGetValue(w.Handle, out var old) && old.Now.Screen == at.Screen && old.Was.Screen == to.Device && old.Now.Max == at.Max && Near(old.Now.At, at.At);
            moves.Add(new Move(w, at, There(at, back ? old.Was.At : Same(at.At, from.Work, to.Work), to)));
        }
        if (moves.Count == 0) { Osd.Message("\uE737", L.T("No windows are open"), null); return; }
        await Go(moves, _swapped);
    }

    /// <summary>All windows come to the screen in use. Asked again, when nothing is left to bring, they go back.</summary>
    public async void Gather()
    {
        var mons = Native.Monitors(); if (_busy) return; if (mons.Count < 2) { OneScreen(); return; } var here = mons.Find(m => m.Handle == _app.InUse().Handle); if (here == null) return; var stage = _app.StageOn(here.Handle);
        var all = All(mons); var away = all.Where(x => x.At.Screen != here.Device).ToList();
        if (away.Count == 0)
        {
            var back = all.Where(x => _gathered.TryGetValue(x.Win.Handle, out var g) && g.Now.Screen == x.At.Screen && mons.Any(m => m.Device == g.Was.Screen)).Select(x => { var was = _gathered[x.Win.Handle].Was; return new Move(x.Win, x.At, was with { Open = was.Open || was.Put && _app.StageOn(mons.Find(m => m.Device == was.Screen)!.Handle) == null, Put = was.Put && _app.StageOn(mons.Find(m => m.Device == was.Screen)!.Handle) != null }); }).ToList();
            _gathered.Clear(); if (back.Count == 0) { Osd.Message("\uE737", L.T("All windows are on this screen already"), null); return; }
            await Go(back, null); return;
        }
        var moves = away.Select(x =>
        {
            var from = mons.Find(m => m.Device == x.At.Screen)!; var to = There(x.At, Same(x.At.At, from.Work, here.Work), here);
            if (stage != null && stage.Takes(x.Win) && to.Open) to = to with { Open = false, Put = true }; // one app at a time: they come to the strip
            return new Move(x.Win, x.At, to);
        }).ToList();
        await Go(moves, _gathered, all.Where(x => x.At.Screen == here.Device && x.At.Open).Select(x => x.Win.Handle).ToHashSet());
    }
    private static void OneScreen() => Osd.Message("\uE7F4", L.T("There is only one screen"), null);

    /// <param name="note">Where to write down the old places, or null when windows are going back to them.</param>
    /// <param name="above">Windows that stay in front of those that come.</param>
    private async Task Go(List<Move> moves, Dictionary<IntPtr, (Stand Was, Stand Now)>? note, HashSet<IntPtr>? above = null)
    {
        _busy = true;
        try
        {
            await _app.StagesIdle(); var mons = Native.Monitors(); var front = Native.GetForegroundWindow(); var stack = new List<IntPtr>(); Native.EnumWindows((h, _) => { stack.Add(h); return true; }, IntPtr.Zero);
            foreach (var m in moves) // from now on each window counts as being where it is going
            {
                var h = m.Win.Handle; if (mons.Find(x => x.Device == m.To.Screen) is not { } to) continue; _travel[h] = to.Handle;
                if (m.To.Open && _app.StageOn(to.Handle) != null) _app.Tracker.Kept.Add(h); else _app.Tracker.Kept.Remove(h); // those that were open together stay together
                _app.HandOver(h, to.Handle, m.To.Put, m.To.Open && m.Win.Minimized);
            }
            _app.Hush(1200); _app.UpdateStages(); await Task.WhenAll(moves.Select(m => Put(m, mons))); if (moves.Any(m => m.To.Open && !m.From.Open)) { await Task.Delay(150); await Task.WhenAll(moves.Where(m => m.To.Open && !m.From.Open && !m.Win.Minimized).Select(m => Put(m, mons))); } // some programs open where they were before
            var open = moves.Where(m => m.To.Open).Select(m => m.Win.Handle).ToHashSet(); // opening a maximized window brings it to the front, so the order is put right again
            if (above != null || moves.Any(m => m.To.Open && m.To.Max)) foreach (var h in stack.Where(h => open.Contains(h)).Reverse().Concat(above == null ? Array.Empty<IntPtr>() : stack.Where(above.Contains).Reverse())) Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x4000);
            if (Native.IsWindow(front) && !Native.IsIconic(front) && Native.GetForegroundWindow() != front) Native.SetForegroundWindow(front);
        }
        finally { _travel.Clear(); _busy = false; }
        _app.Settled(); if (note == null) return; var now = Native.Monitors(); foreach (var m in moves) if (Native.IsWindow(m.Win.Handle) && Read(m.Win, now) is { } at) note[m.Win.Handle] = (m.From, at);
    }
    private async Task Put(Move m, List<Native.MonitorInfo> mons)
    {
        var h = m.Win.Handle; var to = m.To; if (mons.Find(x => x.Device == to.Screen) is not { } mon) return;
        if (!to.Open && !m.Win.Minimized) { _app.Quietly(m.Win.PutAside); for (int i = 0; i < 40 && !Native.IsIconic(h); i++) await Task.Delay(15); if (!Native.IsIconic(h)) return; } // it doesn't want to
        if (Native.IsIconic(h))
        {
            for (int pass = 0; pass < 2 && Native.IsIconic(h); pass++) { _app.PlaceSmall(h, to.At, mon, to.Open ? 4 : 7, to.Max); await Task.Delay(150); } // a screen with another scale makes Windows resize it once in between
            if (!to.Open) return; for (int i = 0; i < 30 && Native.IsIconic(h); i++) await Task.Delay(15); if (Native.IsIconic(h)) return;
        }
        bool other = Native.MonitorFromWindow(h, 2) != mon.Handle; if (to.Max ? IsMax(h) && !other : !IsMax(h) && Near(Snapper.Frame(h), to.At, 4)) return;
        await _app.Snap.Put(h, to.At, !to.Max /* that one is noted with its unseen border */, other); if (to.Max) { Native.ShowWindowAsync(h, 3); await Task.Delay(60); }
    }
}
