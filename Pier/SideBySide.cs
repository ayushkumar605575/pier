using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Places the windows of one screen side by side, once, and puts them back. Nothing is sorted by itself: that would conflict with Stage Manager. What it
/// remembers is only in memory, and only until the next time.
/// </summary>
internal sealed class SideBySide
{
    private sealed record Spot(Native.RECT Was, bool Max, double Scale, Native.RECT Now);
    private readonly App _app; private readonly Dictionary<IntPtr, Spot> _laid = new(); private List<IntPtr> _brought = new(); private HashSet<IntPtr> _open = new(); private IntPtr _screen; private bool _busy;
    public SideBySide(App app) => _app = app;

    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;

    /// <summary>The places for so many windows, as fractions: rows of equal height in which no window is much wider or narrower than usual.</summary>
    /// <param name="shape">Width of the free area for each unit of its height.</param>
    /// <param name="main">The first one gets the left half, or the upper half of an upright screen.</param>
    internal static List<(double X, double Y, double W, double H)> Cells(int n, double shape, bool main)
    {
        if (n <= 0) return new(); if (n == 1) return new() { (0, 0, 1, 1) };
        if (main) { bool wide = shape >= 1; var rest = Cells(n - 1, wide ? shape / 2 : shape * 2, false); return rest.Select(c => wide ? (0.5 + c.X / 2, c.Y, c.W / 2, c.H) : (c.X, 0.5 + c.Y / 2, c.W, c.H / 2)).Prepend(wide ? (0, 0, 0.5, 1) : (0, 0, 1, 0.5)).ToList(); }
        int rows = Enumerable.Range(1, n).MinBy(r => Math.Abs(Math.Log(shape / Math.Ceiling((double)n / r) * r / 1.3))); var list = new List<(double, double, double, double)>();
        for (int r = 0; r < rows; r++) { int cols = n / rows + (r < n % rows ? 1 : 0); for (int c = 0; c < cols; c++) list.Add(((double)c / cols, (double)r / rows, 1.0 / cols, 1.0 / rows)); }
        return list;
    }

    public async void Run()
    {
        if (_busy) return; _busy = true; try { await Lay(); } finally { _busy = false; }
    }
    public async void Undo()
    {
        if (_busy) return; if (!_laid.Keys.Any(Held)) { Osd.Message("\uE7A7", L.T("There is nothing to put back"), null); return; } _busy = true; try { await Back(); } finally { _busy = false; }
    }

    private bool Held(IntPtr h) => _laid.TryGetValue(h, out var s) && Native.IsWindow(h) && !Native.IsIconic(h) && !IsMax(h) && Shift.Near(Snapper.Frame(h), s.Now);
    private async Task Lay()
    {
        await _app.StagesIdle(); _app.Tracker.Rescan(); var s = _app.Settings; var mon = _app.InUse(); var stage = _app.StageOn(mon.Handle); if (_app.Tracker.FilledOn(mon.Handle)) return;
        bool Fits(Win w) => _app.ScreenOf(w.Handle) == mon.Handle && Native.IsWindowVisible(w.Handle) && Places.Sizable(w.Handle) && !OnTop.Is(w.Handle) && !_app.Stay.Has(w.Handle) && !_app.Dropped(w.Handle);
        var all = _app.Tracker.ByUse().Where(Fits).ToList(); var open = all.Where(w => !w.Minimized).ToList();
        if (_screen == mon.Handle && _laid.Count > 0 && _laid.Keys.All(Held) && _open.SetEquals(open.Select(w => w.Handle))) { await Back(); return; } // the same key again, and nothing has changed
        var side = stage != null && s.TidyStage ? all.Where(w => w.Minimized && _app.PutAside(w.Handle)).ToList() : new(); int most = (int)s.TidyMost; open = open.Take(most).ToList(); side = side.Take(most - open.Count).ToList();
        if (open.Count + side.Count == 0) { Osd.Message("\uE737", L.T("No windows are open on this screen"), null); return; }
        var front = Native.GetForegroundWindow(); foreach (var h in _laid.Keys.Where(h => !Held(h) || _screen != mon.Handle).ToList()) _laid.Remove(h); _screen = mon.Handle; _brought.RemoveAll(h => !_laid.ContainsKey(h));
        if (side.Count > 0) { _brought.AddRange(side.Select(w => w.Handle)); await stage!.Bring(side); open.AddRange(side.Where(w => !w.Minimized)); if (open.Count == 0) return; /* none of them opened */ }
        var cells = Cells(open.Count, (double)mon.Work.Width / mon.Work.Height, s.TidyMain).Select(c => Snapper.Area(c.X, c.Y, c.W, c.H, mon.Work, _app.Snap.Gap(mon))).ToList(); var to = new Dictionary<IntPtr, Native.RECT>();
        var left = open.ToList(); if (s.TidyMain) { to[left[0].Handle] = cells[0]; cells.RemoveAt(0); left.RemoveAt(0); }
        foreach (var cell in cells) { var near = left.MinBy(w => Far(Snapper.Frame(w.Handle), cell))!; to[near.Handle] = cell; left.Remove(near); } // each goes to the place nearest to where it is
        _app.Hush(800); var was = open.ToDictionary(w => w.Handle, w => (At: IsMax(w.Handle) ? Native.NormalRect(w.Handle) : Snapper.Frame(w.Handle), Max: IsMax(w.Handle)));
        await Task.WhenAll(open.Select(w => _app.Snap.Lay(w.Handle, to[w.Handle])));
        foreach (var w in open) { bool held = _laid.TryGetValue(w.Handle, out var old); var at = was[w.Handle]; _laid[w.Handle] = held ? old! with { Now = Snapper.Frame(w.Handle) } : new Spot(at.At, at.Max, mon.Scale, Snapper.Frame(w.Handle)); }
        _open = _app.Tracker.Windows.Where(w => !w.Minimized && Fits(w)).Select(w => w.Handle).ToHashSet(); Front(front); _app.Settled();
    }
    private static double Far(Native.RECT a, Native.RECT b) => Math.Abs(a.Left + a.Right - b.Left - b.Right) + Math.Abs(a.Top + a.Bottom - b.Top - b.Bottom);
    private static void Front(IntPtr h) { if (Native.IsWindow(h) && !Native.IsIconic(h) && Native.GetForegroundWindow() != h) Native.SetForegroundWindow(h); }

    /// <summary>Back to the old places. A window that was moved by hand since then stays where the user put it.</summary>
    private async Task Back()
    {
        await _app.StagesIdle(); var front = Native.GetForegroundWindow(); var go = _laid.Where(x => Held(x.Key)).ToList(); var side = _brought.Where(Held).ToList(); _laid.Clear(); _brought = new(); _app.Hush(800);
        await Task.WhenAll(go.Select(async x => { await _app.Snap.Put(x.Key, x.Value.Was, !x.Value.Max /* that one is noted with its unseen border */); _app.Snap.Forget(x.Key); if (x.Value.Max) { Native.ShowWindowAsync(x.Key, 3); await Task.Delay(60); } }));
        Front(front); _app.Settled(); if (side.Count > 0) _app.StageOn(_screen)?.Send(side);
    }
}
