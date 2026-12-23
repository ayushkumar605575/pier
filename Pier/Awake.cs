using System;
using System.Windows.Threading;

namespace Pier;

/// <summary>Keeps the PC from going to sleep by itself, for a time or until it is turned off. The screen may still go dark.
/// Windows holds the request for Pier's main thread and drops it when Pier ends, so nothing has to be put back.</summary>
internal sealed class Awake : IDisposable
{
    public const string Glyph = "\uEC32"; private const uint Continuous = 0x80000000, System = 1;
    private readonly DispatcherTimer _end = new(DispatcherPriority.Background); private DateTime _until;
    public bool On { get; private set; }
    /// <summary>The minutes that were chosen, or 0 for "until I turn it off".</summary>
    public int Minutes { get; private set; }
    /// <summary>When it ends, in local time.</summary>
    public DateTime? Until => On && Minutes > 0 ? _until.ToLocalTime() : null;
    public string Text => !On ? L.T("Off") : Until is { } t ? L.T("Until {0}", t.ToString("t")) : L.T("Until I turn it off");
    public event Action? Changed;

    public Awake() => _end.Tick += (_, _) => Arm();

    public void Start(int minutes)
    {
        if (Native.SetThreadExecutionState(Continuous | System) == 0) { Osd.Message("\uE783", L.T("Windows didn't allow this"), null); return; }
        On = true; Minutes = minutes; _until = DateTime.UtcNow.AddMinutes(minutes); Arm();
        Osd.Message(Glyph, Until is { } t ? L.T("The PC stays awake until {0}", t.ToString("t")) : L.T("The PC stays awake"), null);
    }
    public void Stop() { if (!On) return; End(); Osd.Message(Glyph, L.T("The PC can go to sleep again"), null); }
    public void Toggle() { if (On) Stop(); else Start(0); }

    private void Arm()
    {
        _end.Stop(); if (!On) return;
        if (Minutes > 0) { var left = _until - DateTime.UtcNow; if (left <= TimeSpan.Zero) { Stop(); return; } _end.Interval = left + TimeSpan.FromMilliseconds(30); _end.Start(); } // one wake-up, at the end
        Changed?.Invoke();
    }
    private void End() { _end.Stop(); On = false; Native.SetThreadExecutionState(Continuous); Changed?.Invoke(); }
    public void Dispose() { if (On) End(); }
}
