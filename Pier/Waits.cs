using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// "Tell me when it's done": single windows that the user asked about, each until it has been told. Nothing is asked at intervals. A job is over when the window closes, when its
/// progress for the taskbar ends (Badges.cs), or when its title changes and then stays as it is; and it wants the user when it flashes or opens a dialog. Only in memory.
/// </summary>
internal sealed class Waits : IDisposable
{
    private sealed class One { public IntPtr H, Hook; public AppEntry App = null!; public long Since, At; public string Title = ""; public int Changes; public bool Works, Ended, Front; }
    private sealed record Told(IntPtr H, Signals.Item Item);
    /// <summary>How long a title or a progress must stay as it is. Programs that show a turning sign in their title change it about once a second.</summary>
    internal const int Calm = 3000; private const int Many = 4, Most = 8;
    internal const string Key = "wait:"; internal const string Glyph = "\uE823";
    private readonly App _app; private readonly List<One> _all = new(); private readonly List<Told> _told = new(); private readonly Native.WinEventProc _named;
    private readonly DispatcherTimer _calm = new(DispatcherPriority.Background); private bool _closed;
    public event Action? Changed;

    public Waits(App app)
    {
        _app = app; _named = OnNamed; _calm.Tick += (_, _) => Settle(); app.Tracker.Changed += Gone; app.Tracker.ForegroundChanged += Front; app.Tracker.AskingChanged += Asked;
    }

    public bool Any => _all.Count > 0;
    public bool Has(IntPtr h) => _all.Exists(x => x.H == h);
    /// <summary>What this app's icon stands for has something that is waited for.</summary>
    public bool For(string app, IntPtr one) => _all.Count > 0 && _all.Exists(x => one != IntPtr.Zero ? x.H == one : x.App.Id == app);
    /// <summary>What has been told and not been looked at yet, for the island.</summary>
    public IEnumerable<Signals.Item> Items => _told.Select(t => t.Item);

    public void Toggle(Win w)
    {
        if (_all.Find(x => x.H == w.Handle) is { } there) { Drop(there); Osd.Message(Glyph, L.T("Pier no longer waits for {0}", w.App.Name), null); Changed?.Invoke(); return; }
        if (_all.Count >= Most) { Osd.Message("\uE783", L.T("Pier can wait for eight windows at most"), null); return; }
        var x = new One { H = w.Handle, App = w.App, Since = Environment.TickCount64, Title = w.Title, Front = _app.Tracker.Foreground == w.Handle, Works = _app.Progress(w.Handle) is 1 or 2 };
        uint thread = Native.GetWindowThreadProcessId(w.Handle, out _); if (thread != 0) x.Hook = Native.ListenThread(0x800C, _named, thread); // only this one program's titles, and only while it is waited for
        _all.Add(x); _told.RemoveAll(t => t.H == w.Handle); Osd.Message(Glyph, L.T("Pier will tell you when {0} is done", w.App.Name), null); Changed?.Invoke();
    }

    // ---- what happens to it --------------------------------------------------------------------------------

    /// <summary>Its progress, as Windows has it: 0 nothing, 1 busy, 2 at work, 4 an error, 8 paused.</summary>
    public void Got(IntPtr h, int state)
    {
        if (_all.Find(x => x.H == h) is not { } x) return;
        if (state is 1 or 2) { x.Works = true; x.Ended = false; } else if (state == 4) Tell(x, "{0} stopped with an error", "fail"); else if (state == 0 && x.Works) { x.Ended = true; Again(x); } // some take it away for a moment between two steps
    }
    /// <summary>Its button in the taskbar flashes: a terminal rings its bell, or a program asks something.</summary>
    public void Flashed(IntPtr h) { if (_all.Find(x => x.H == h) is { } x) Tell(x, "{0} wants your attention", "wait"); }
    private void Asked() { foreach (var x in _all.Where(x => _app.Tracker.Asking.Contains(x.H)).ToList()) Tell(x, "{0} wants your attention", "wait"); }
    private void Gone() { if (_told.RemoveAll(t => !Native.IsWindow(t.H) && t.Item.State == "wait") > 0) Changed?.Invoke(); foreach (var x in _all.Where(x => !Native.IsWindow(x.H)).ToList()) Tell(x, "{0} has closed", "done"); }
    private void OnNamed(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0 || _all.Count == 0 || _all.Find(x => x.H == h) is not { } x) return; x.Changes++; Again(x);
    }
    /// <summary>One wake-up at the end of the quiet, however often the title changes meanwhile.</summary>
    private void Again(One x) { x.At = Environment.TickCount64; if (!_calm.IsEnabled) { _calm.Interval = TimeSpan.FromMilliseconds(Calm); _calm.Start(); } }
    private void Settle()
    {
        _calm.Stop(); long now = Environment.TickCount64, next = 0;
        foreach (var x in _all.Where(x => x.At != 0).ToList())
        {
            long left = Calm - (now - x.At); if (left > 30) { next = next == 0 ? left : Math.Min(next, left); continue; } x.At = 0;
            if (x.Ended) { Tell(x, "{0} is done", "done"); continue; } string title = Native.Text(x.H); bool turned = x.Changes >= Many, other = title != x.Title; x.Changes = 0; if (x.Works) continue; // its progress says more than its title
            if (turned) Tell(x, "{0} seems to be done", "done"); else if (x.Front) x.Title = title; /* the user's own doing */ else if (other) Tell(x, "{0} has changed", "done");
        }
        if (next > 0) { _calm.Interval = TimeSpan.FromMilliseconds(next); _calm.Start(); }
    }
    private void Front()
    {
        var h = _app.Tracker.Foreground; if (_told.RemoveAll(t => t.H == h) > 0) Changed?.Invoke();
        foreach (var x in _all) { bool front = x.H == h; if (x.Front && !front) { x.Title = Native.Text(x.H); x.Changes = 0; } x.Front = front; } // what it is called when the user leaves it is what counts
    }

    // ---- telling -------------------------------------------------------------------------------------------

    private void Tell(One x, string text, string state)
    {
        Drop(x); var w = _app.Tracker.Windows.Find(w => w.Handle == x.H); long seconds = (Environment.TickCount64 - x.Since) / 1000;
        string says = L.T(text, x.App.Name) + (seconds >= 60 ? "  \u00B7  " + Wellbeing.Text(seconds) : ""); var item = new Signals.Item(Key + x.H, says, null, state, x.App.Exe ?? "", DateTime.UtcNow);
        if (_app.Tracker.Foreground != x.H) { _told.RemoveAll(t => t.H == x.H); _told.Add(new(x.H, item)); if (_told.Count > 4) _told.RemoveAt(0); if (w != null) _app.Call(w); } // in front of the user, the message is enough
        Osd.Message(Signals.Glyph(item), says, w == null ? null : () => _app.Restore(w), state == "fail"); Changed?.Invoke();
    }
    private void Drop(One x) { if (x.Hook != IntPtr.Zero) Native.UnhookWinEvent(x.Hook); _all.Remove(x); if (_all.Count == 0) _calm.Stop(); }
    public void Open(Signals.Item i) { if (_told.Find(t => t.Item.Name == i.Name) is not { } t) return; _told.Remove(t); Changed?.Invoke(); if (_app.Tracker.Windows.Find(w => w.Handle == t.H) is { } w) _app.Restore(w); }
    public void Hide(Signals.Item i) { if (_told.RemoveAll(t => t.Item.Name == i.Name) > 0) Changed?.Invoke(); }
    public void Dispose() { if (_closed) return; _closed = true; _calm.Stop(); foreach (var x in _all.ToList()) Drop(x); _told.Clear(); _app.Tracker.Changed -= Gone; _app.Tracker.ForegroundChanged -= Front; _app.Tracker.AskingChanged -= Asked; }
}
