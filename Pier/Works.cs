using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The progress that programs give the Windows taskbar (Badges.cs), for the island: a copy in Explorer, an archive being packed. Nothing is asked; a program that says nothing
/// isn't here. Short jobs don't show, so the island doesn't flash, and a browser's downloads stay where they are already. Only in memory.
/// </summary>
internal sealed class Works : IDisposable
{
    private sealed class Job { public IntPtr H; public string Name = "", Exe = "", App = ""; public int State; public double Value; public long Since, At; public bool Skip, Hidden; }
    /// <summary>What it shows first after three seconds; "done" is told only of what took ten; and what hasn't moved for three minutes goes until it does.</summary>
    internal const int First = 3000, Told = 10_000, Still = 180_000; private const int Most = 4;
    private readonly App _app; private readonly Action _changed; private readonly Dictionary<IntPtr, Job> _jobs = new(); private bool _closed;
    private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
    public List<Signals.Item> Items { get; private set; } = new();
    internal const string Key = "window:";

    public Works(App app, Action changed) { _app = app; _changed = changed; _soon.Tick += (_, _) => { _soon.Stop(); Fill(); }; app.Tracker.Gone += Gone; app.Status.Minute += Fill; }

    /// <summary>A program said how far it is. State as Windows has it: 0 nothing, 1 busy, 2 at work, 4 an error, 8 paused.</summary>
    public void Got(IntPtr h, int state, double value)
    {
        if (_closed) return; long now = Environment.TickCount64; if (state is not (2 or 4 or 8)) { if (state == 0) End(h); return; } // busy without saying how far tells nothing
        if (!_jobs.TryGetValue(h, out var j)) { if (_jobs.Count >= 32) return; _jobs[h] = j = Named(h); j.Since = now; } if (j.State == state && j.Value == value) return;
        j.State = state; j.Value = value; j.At = now; j.Hidden &= state == 2; if (!_soon.IsEnabled) _soon.Start(); // drawn at most twice a second, however often it reports
    }
    private Job Named(IntPtr h)
    {
        var a = _app.Tracker.Windows.Find(w => w.Handle == h)?.App; Native.GetWindowThreadProcessId(h, out uint pid); string exe = Native.ExePath(pid) ?? ""; a ??= Catalog.Match(Native.AppId(h) ?? Native.PackagedId(pid), exe);
        string name = Path.GetFileNameWithoutExtension(exe); return new Job { H = h, Name = Signals.Plain(a?.Name ?? name), Exe = name, App = a?.Id ?? "", Skip = pid == Environment.ProcessId || a == null && name.Length == 0 };
    }
    private void Gone(IntPtr h) { if (_jobs.Count > 0 && _jobs.ContainsKey(h) && !Native.IsWindowVisible(h)) End(h); }
    private void End(IntPtr h)
    {
        if (!_jobs.Remove(h, out var j)) return; if (!j.Skip && j.State == 2 && j.Value >= 0.97 && !_app.Awaits(h) /* told by Waits */ && Environment.TickCount64 - j.Since >= Told && _app.Tracker.ActiveApp?.Id != j.App) Osd.Message("\uE73E", L.T("{0} is done", j.Name), () => Front(h)); // one that was stopped goes without a word
        Fill();
    }
    private void Fill()
    {
        if (_closed || _jobs.Count == 0 && Items.Count == 0) return; long now = Environment.TickCount64;
        foreach (var h in _jobs.Keys.Where(h => !Native.IsWindow(h)).ToList()) _jobs.Remove(h);
        // A browser's downloads are in the island already, seen from the folder. Once left out it stays so, or it would show for a moment at the end.
        foreach (var j in _jobs.Values) j.Skip |= j.App.Length > 0 && AppKinds.Browses(j.App) && _app.Island.Loads is { Count: > 0 };
        var all = _jobs.Values.Where(j => !j.Skip && !j.Hidden && now - j.Since >= First && now - j.At < Still && _app.Island.Told(j.Exe) != true).OrderBy(j => j.State switch { 4 => 0, 2 => 1, _ => 2 }).ThenBy(j => j.Since).Take(Most)
            .Select(j => new Signals.Item(Key + j.H, j.Name, Math.Floor(j.Value * 100), j.State switch { 4 => "fail", 8 => "hold", _ => "busy" }, j.Exe, default)).ToList();
        if (all.SequenceEqual(Items)) return; Items = all; _changed();
    }
    private Job? Of(Signals.Item i) => _jobs.Values.FirstOrDefault(j => Key + j.H == i.Name);
    private void Front(IntPtr h) { if (_app.Tracker.Windows.Find(w => w.Handle == h) is { } w) _app.Restore(w); else if (Native.IsWindow(h)) { if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9); Native.SetForegroundWindow(h); } }
    public void Open(Signals.Item i) { if (Of(i) is { } j) Front(j.H); }
    /// <summary>Out of sight until it ends, or until something goes wrong.</summary>
    public void Drop(Signals.Item i) { if (Of(i) is { } j) { j.Hidden = true; Fill(); } }
    public void Dispose() { if (_closed) return; _closed = true; _soon.Stop(); _app.Tracker.Gone -= Gone; _app.Status.Minute -= Fill; _jobs.Clear(); Items = new(); }
}

/// <summary>A small ring that fills up with a job.</summary>
internal sealed class Ring : FrameworkElement
{
    private static readonly Brush Rest = Make(); private double _value = -1; private Brush _ink = Brushes.White; private static Brush Make() { var b = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)); b.Freeze(); return b; }
    public Ring(double size) { Width = Height = size; VerticalAlignment = VerticalAlignment.Center; HorizontalAlignment = HorizontalAlignment.Center; }
    /// <param name="value">From 0 to 1.</param>
    public void Set(double value, Brush ink) { if (_value == value && _ink == ink) return; _value = value; _ink = ink; InvalidateVisual(); }
    protected override void OnRender(DrawingContext d)
    {
        double w = Math.Max(1.8, Width * 0.17), r = (Width - w) / 2, c = Width / 2, v = Math.Clamp(_value, 0, 1); d.DrawEllipse(null, new Pen(Rest, w), new Point(c, c), r, r); if (v >= 0.999) { d.DrawEllipse(null, new Pen(_ink, w), new Point(c, c), r, r); return; } if (v <= 0) return;
        double a = v * Math.PI * 2; var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(c, c - r), false, false); x.ArcTo(new Point(c + r * Math.Sin(a), c - r * Math.Cos(a)), new Size(r, r), 0, v > 0.5, SweepDirection.Clockwise, true, false); } g.Freeze();
        d.DrawGeometry(null, new Pen(_ink, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}
