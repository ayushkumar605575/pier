using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace Pier;

/// <summary>Keeps the PC from going to sleep by itself, for a time or until it is turned off. The screen may still go dark.
/// Windows holds the request for Pier's main thread and drops it when Pier ends, so nothing has to be put back.</summary>
internal sealed class Awake : IDisposable
{
    public const string Glyph = "\uEC32"; private const uint Continuous = 0x80000000, System = 1;
    private readonly DispatcherTimer _end = new(DispatcherPriority.Background); private DateTime _until; private bool _holds;
    public bool On => ByHand || Why.Length > 0;
    /// <summary>The user turned it on, rather than one of the rules.</summary>
    public bool ByHand { get; private set; }
    /// <summary>The rule that holds now, in words, or nothing.</summary>
    public string Why { get; private set; } = ""; private string _refused = ""; private AppEntry? _job; private readonly HashSet<IntPtr> _seen = new();
    /// <summary>The minutes that were chosen, or 0 for "until I turn it off".</summary>
    public int Minutes { get; private set; }
    /// <summary>When it ends, in local time.</summary>
    public DateTime? Until => ByHand && Minutes > 0 ? _until.ToLocalTime() : null;
    public string Text => !On ? L.T("Off") : !ByHand ? Why : Until is { } t ? L.T("Until {0}", t.ToString("t")) : L.T("Until I turn it off");
    public event Action? Changed;

    public Awake() => _end.Tick += (_, _) => Arm();

    public void Start(int minutes)
    {
        if (!Hold(true)) { Osd.Message("\uE783", L.T("Windows didn't allow this"), null); return; }
        ByHand = true; Minutes = minutes; _until = DateTime.UtcNow.AddMinutes(minutes); Arm();
        Osd.Message(Glyph, Until is { } t ? L.T("The PC stays awake until {0}", t.ToString("t")) : L.T("The PC stays awake"), null);
    }
    /// <summary>Also against a rule, until another one applies or this one applies anew.</summary>
    public void Stop() { if (!On) return; _refused = Why; _job = null; Why = ""; End(); Osd.Message(Glyph, L.T("The PC can go to sleep again"), null); }
    public void Toggle() { if (On) Stop(); else Start(0); }

    private void Arm()
    {
        _end.Stop(); if (!ByHand) return;
        if (Minutes > 0) { var left = _until - DateTime.UtcNow; if (left <= TimeSpan.Zero) { End(); if (!On) Osd.Message(Glyph, L.T("The PC can go to sleep again"), null); return; } _end.Interval = left + TimeSpan.FromMilliseconds(30); _end.Start(); } // one wake-up, at the end
        Changed?.Invoke();
    }
    private void End() { _end.Stop(); ByHand = false; Hold(On); Changed?.Invoke(); }
    private bool Hold(bool on) { if (on == _holds) return true; if (Native.SetThreadExecutionState(on ? Continuous | System : Continuous) == 0) return false; _holds = on; return true; }

    // ---- by rule -------------------------------------------------------------------------------------------

    /// <summary>For as long as this app has a window, once.</summary>
    public void While(App app, AppEntry job) { _job = job; _refused = ""; Look(app); if (Why.Length > 0) Osd.Message(Glyph, L.T("The PC stays awake") + "  \u00B7  " + Why, null); }
    /// <summary>Does one of the rules hold now? Asked when windows, the music or the charger change and once a minute, all of which Pier hears of anyway.</summary>
    public void Look(App app)
    {
        var s = app.Settings; string now = _job == null && s.AwakeApps.Count == 0 && !s.AwakeFull && !s.AwakePlays && !s.AwakeWaits && !s.AwakeTimed ? "" : Rule(app, s);
        if (now != _refused) _refused = ""; if (_refused.Length > 0) now = ""; if (now == Why) return; bool job = _job != null; Why = now; Hold(On); Changed?.Invoke();
    }
    private string Rule(App app, Settings s)
    {
        if (_job is { } job) { if (Open(app, job.Id)) return L.T("while {0} is open", job.Name); _job = null; }
        if (s.AwakePlugged && Power.Read() is { HasBattery: true, Charging: false }) return "";
        foreach (var id in s.AwakeApps) if (Open(app, id)) return L.T("while {0} is open", Wellbeing.NameOf(id));
        if (s.AwakeFull && app.Tracker.Filled) return L.T("while an app fills the screen"); if (s.AwakePlays && app.Status.Playing) return L.T("while something plays"); if (s.AwakeWaits && app.AwaitsAny) return L.T("until the job you wait for is done");
        return s.AwakeTimed && new Schedule { On = true, From = s.AwakeFrom, To = s.AwakeTo }.Until(DateTime.Now) is { } end ? L.T("Until {0}", end.ToString("t")) : "";
    }
    /// <summary>Has it a window, also on another workspace? Those are seen only while the user is there, so they are remembered.</summary>
    private bool Open(App app, string id)
    {
        foreach (var w in app.Tracker.Windows) if (w.App.Id == id) { if (_seen.Count > 200) _seen.RemoveWhere(h => !Native.IsWindow(h)); _seen.Add(w.Handle); return true; }
        foreach (var h in _seen) if (Native.IsWindowVisible(h) && Of(h) == id) return true; return false;
        static string? Of(IntPtr h) { Native.GetWindowThreadProcessId(h, out uint pid); return pid == 0 ? null : Catalog.Match(Native.AppId(h) ?? Native.PackagedId(pid), Native.ExePath(pid))?.Id; }
    }
    public void Dispose() { Why = ""; ByHand = false; _end.Stop(); Hold(false); }
}
