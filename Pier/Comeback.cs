using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// Knows where every open window stood, once for each set of screens ("laptop only", "at the desk"). When screens come or go, and after sleep, Windows has
/// the first turn; then the windows it got wrong go back, either by themselves (Settings.ReturnWindows) or after a click on a suggestion. It never starts
/// an app or closes a window. Kept in memory only, because windows don't outlive a restart anyway. It listens to events that come anyway.
/// </summary>
internal sealed class Comeback : IDisposable
{
    /// <param name="At">The visible frame; of a maximized window the place it has otherwise.</param>
    /// <param name="Open">It was open, not minimized.</param>
    private sealed record Stand(string Screen, Native.RECT At, bool Max, bool Open);
    private const int Most = 8, Patience = 2000; // Windows takes a moment to put windows back itself
    private readonly App _app; private readonly Dictionary<string, Dictionary<IntPtr, Stand>> _sets = new(); private readonly List<string> _recent = new(); private readonly Dictionary<IntPtr, IntPtr> _travel = new();
    private string _set; private int _count, _turn; private bool _still = true, _asleep, _resumed, _unlock, _quiet, _closed; private long _heldAt;

    /// <summary>Is anything there that would use it?</summary>
    public static bool Wanted(Settings s) => s.ReturnWindows || s.Hints && !s.HintsOff.Contains("screens");

    public Comeback(App app)
    {
        _app = app; var mons = Native.Monitors(); _set = Places.Name(mons); _count = mons.Count;
        app.Tracker.Moved += Note; app.Tracker.ForegroundChanged += Note; app.Tracker.Changed += Note; app.Tracker.MinimizedChanged += Note; SystemEvents.PowerModeChanged += OnPower; SystemEvents.SessionSwitch += OnSession; Note();
    }

    /// <summary>Where a window on its way back is going, or null.</summary>
    public IntPtr? Target(IntPtr h) => _travel.Count > 0 && _travel.TryGetValue(h, out var to) ? to : null;

    // ---- noting --------------------------------------------------------------------------------------------

    private void Note()
    {
        if (_closed) return; if (!_still) { if (_asleep && Environment.TickCount64 - _heldAt > 15000) { _asleep = false; _resumed = true; Rest(); } return; } // Windows doesn't always say that sleep is over
        var mons = Native.Monitors(); if (Places.Name(mons) != _set) return; // a screen is just coming or going: what Windows does now isn't the user's
        if (!_sets.TryGetValue(_set, out var all)) _sets[_set] = all = new();
        if (_recent.Count == 0 || _recent[^1] != _set) { _recent.Remove(_set); _recent.Add(_set); if (_recent.Count > Most) { _sets.Remove(_recent[0]); _recent.RemoveAt(0); } }
        foreach (var h in all.Keys.Where(h => !Native.IsWindow(h)).ToList()) all.Remove(h);
        foreach (var w in _app.Tracker.Windows)
        {
            var h = w.Handle; if (!w.App.IsProgram || _travel.ContainsKey(h) || !Native.IsWindowVisible(h)) continue;
            if (Native.IsIconic(h)) { if (all.TryGetValue(h, out var was) && was.Open) all[h] = was with { Open = false }; continue; }
            if (WindowTracker.IsFullscreen(h) || mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon) continue;
            bool max = IsMax(h); var r = max ? Native.NormalRect(h) : Snapper.Frame(h); if (r.Left < -30000 || r.Width < 1) continue; // just coming back from being minimized
            if (!all.TryGetValue(h, out var old) || !old.Open || old.Max != max || old.Screen != mon.Device || !old.At.Equals(r)) all[h] = new Stand(mon.Device, r, max, true);
        }
    }
    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;

    // ---- when to look --------------------------------------------------------------------------------------

    /// <summary>Screens are changing: from now on nothing is noted, until they are at rest.</summary>
    public void Hold() { _still = false; _turn++; _heldAt = Environment.TickCount64; }
    private void OnPower(object s, PowerModeChangedEventArgs e) => _app.Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return; if (e.Mode == PowerModes.Suspend) { Hold(); _asleep = true; } else if (e.Mode == PowerModes.Resume) { Hold(); _asleep = false; _resumed = true; Rest(); }
    });
    private void OnSession(object s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) _app.Dispatcher.BeginInvoke(() => { if (_unlock && !_closed) Rest(); }); }

    /// <param name="quiet">Something else, such as a scene, is placing the windows.</param>
    public async void Rest(bool quiet = false)
    {
        int turn = ++_turn; _quiet |= quiet; await Task.Delay(Patience); if (_closed || turn != _turn) return;
        if (_app.Well.Locked) { _unlock = true; return; } _unlock = false; // nobody would see the suggestion
        var mons = Native.Monitors(); bool more = mons.Count > _count || _resumed, still = _quiet; _set = Places.Name(mons); _count = mons.Count; _resumed = _quiet = false; var wrong = still ? new() : Wrong(mons);
        if (wrong.Count > 0 && _app.Settings.ReturnWindows) { await Back(wrong); if (_closed || turn != _turn) return; }
        else if (wrong.Count > 0 && more) { string set = _set; _app.Hints?.Returned(wrong.Count, async () => { if (!_closed && _still && set == _set) await Back(wrong); }); }
        _still = true; Note();
    }

    // ---- going back ----------------------------------------------------------------------------------------

    private List<(IntPtr Window, Stand To)> Wrong(List<Native.MonitorInfo> mons)
    {
        var list = new List<(IntPtr, Stand)>(); if (!_sets.TryGetValue(_set, out var all)) return list;
        foreach (var w in _app.Tracker.Windows)
        {
            var h = w.Handle; if (!all.TryGetValue(h, out var s) || mons.Find(m => m.Device == s.Screen) is not { } mon) continue;
            if (Native.IsIconic(h) ? Native.MonitorFromWindow(h, 2) != mon.Handle : !WindowTracker.IsFullscreen(h) && !There(h, s, mon)) list.Add((h, s));
        }
        return list;
    }
    private static bool There(IntPtr h, Stand s, Native.MonitorInfo mon)
    {
        if (IsMax(h) != s.Max) return false; if (s.Max) return Native.MonitorFromWindow(h, 2) == mon.Handle;
        var f = Snapper.Frame(h); return Math.Abs(f.Left - s.At.Left) + Math.Abs(f.Top - s.At.Top) + Math.Abs(f.Width - s.At.Width) + Math.Abs(f.Height - s.At.Height) < 16;
    }
    private async Task Back(List<(IntPtr Window, Stand To)> wrong)
    {
        var mons = Native.Monitors(); var go = wrong.Select(x => (x.Window, x.To, Mon: mons.Find(m => m.Device == x.To.Screen))).Where(x => x.Mon != null && Native.IsWindow(x.Window)).ToList();
        foreach (var (h, to, mon) in go) { _travel[h] = mon!.Handle; if (_app.StageOn(mon.Handle) != null && to.Open && (!Native.IsIconic(h) || _app.PutAside(h))) _app.Tracker.Kept.Add(h); } // those that stood in front together stay together
        try { await Task.WhenAll(go.Select(x => Put(x.Window, x.To, x.Mon!))); } finally { foreach (var x in go) _travel.Remove(x.Window); }
        if (!_closed) { _app.UpdateStages(); Note(); }
    }
    private async Task Put(IntPtr h, Stand s, Native.MonitorInfo mon)
    {
        if (Native.IsIconic(h))
        {
            bool open = s.Open && _app.PutAside(h); if (open) _app.Hush(); // Stage Manager put it aside because it came to a screen where another app was in front. One the user minimized stays so, but opens in its place
            for (int pass = 0; pass < 2 && Native.IsIconic(h); pass++) // a screen with another scale makes Windows resize it once in between
            {
                var p = Native.Placement(h); p.ShowCmd = open ? 4 : 7; p.Flags |= 4; /* a hung app can't hold Pier up */ p.Normal = s.At; Native.SetWindowPlacement(h, ref p); await Task.Delay(150);
            }
            if (!open) return; for (int i = 0; i < 30 && Native.IsIconic(h); i++) await Task.Delay(15);
        }
        if (There(h, s, mon)) return; bool other = Native.MonitorFromWindow(h, 2) != mon.Handle;
        if (!s.Max || other) await _app.Snap.Put(h, s.At, true, other); if (s.Max && !IsMax(h)) Native.ShowWindowAsync(h, 3);
    }

    public void Dispose()
    {
        if (_closed) return; _closed = true; _app.Tracker.Moved -= Note; _app.Tracker.ForegroundChanged -= Note; _app.Tracker.Changed -= Note; _app.Tracker.MinimizedChanged -= Note; SystemEvents.PowerModeChanged -= OnPower; SystemEvents.SessionSwitch -= OnSession;
    }
}
