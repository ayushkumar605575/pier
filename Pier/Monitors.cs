using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Pier;

/// <summary>A screen as Windows lists it. Key is the monitor itself, wherever it is plugged in. BuiltIn: a laptop's own screen, alone or copied to others.</summary>
internal sealed record Display(string Device, string Key, string Name, bool BuiltIn);

/// <summary>The way to the monitors. The real one is MonitorLink; tests use their own.</summary>
internal interface IMonitorLink
{
    List<Display> Displays();
    /// <summary>Brightness now and at most, in the monitor's own numbers, or null if it doesn't answer. Slow: not for the interface's thread.</summary>
    (int Now, int Most)? Read(Display d);
    bool Write(Display d, int value);
}

/// <summary>
/// Brightness of external monitors. Off unless the user turns it on, and even then no monitor is spoken to before a slider or a key needs it.
/// Monitors take about 50 ms per question, often miss one, and can't take several at once, so everything goes one after the other on another thread.
/// No interface calls here; use it from the interface's thread only.
/// </summary>
internal static class Monitors
{
    private sealed class State { public int Most, Sent = -1; public double Level; public long At; public double? Want; public Task<bool>? Sending; public Task<double?>? Stepping; public double Steps; public bool Works; }
    internal static IMonitorLink Link = new MonitorLink(); internal static string Folder = "";
    private static readonly Dictionary<string, State> _known = new(); private static readonly SemaphoreSlim _one = new(1, 1); private static readonly HashSet<string> _proven = new(); private static List<Display>? _all;
    private const int Tries = 3, Pause = 70, Settle = 200, Repeats = 3; private const long Fresh = 5000; // the monitor's own buttons may have changed it since

    public static List<Display> All => _all ??= Link.Displays();
    public static IEnumerable<Display> External => All.Where(d => !d.BuiltIn);
    /// <summary>Screens came or went.</summary>
    public static void Forget() { _all = null; _known.Clear(); }
    private static State Of(Display d) => _known.TryGetValue(d.Key, out var s) ? s : _known[d.Key] = new State();

    /// <summary>0 to 1, or null if this monitor can't be asked.</summary>
    public static async Task<double?> Read(Display d)
    {
        var s = Of(d); if (s.Want is { } soon) return soon; if (s.Sending != null) return s.Level;
        var got = await Ask(d, "read", () => Link.Read(d) is { Most: > 0 } r && r.Now >= 0 && r.Now <= r.Most ? r : ((int, int)?)null); if (got is not var (now, most)) return null;
        if (s.Want == null && s.Sending == null) { s.Most = most; s.Level = (double)now / most; s.Sent = now; s.At = Environment.TickCount64; } return s.Want ?? s.Level;
    }

    /// <summary>
    /// Sets the brightness. While one value is on its way, only the latest of those that follow is sent. False if the monitor didn't take it.
    /// A busy monitor drops a value without a word, so the last one is read back, and sent again if it didn't arrive.
    /// </summary>
    public static Task<bool> Set(Display d, double level) { var s = Of(d); s.Want = Math.Clamp(level, 0, 1); return s.Sending ??= Send(d, s); }
    private static async Task<bool> Send(Display d, State s)
    {
        await Task.Yield(); // so that Sending is set first
        try
        {
            if (s.Most == 0) { if (await Ask(d, "read", () => Link.Read(d) is { Most: > 0 } r ? r.Most : (int?)null) is not { } most) { s.Want = null; return false; } s.Most = most; }
            for (int repeats = 0; s.Want is { } want;)
            {
                s.Want = null; int value = (int)Math.Round(want * s.Most); s.Level = want; s.At = Environment.TickCount64; if (value == s.Sent) continue;
                if (await Ask(d, "write", () => Link.Write(d, value) ? true : (bool?)null) == null) { s.Want = null; s.Sent = -1; s.At = 0; return false; }
                s.Works = true; s.Sent = value; s.At = Environment.TickCount64; await Task.Delay(Pause);
                if (s.Want != null || repeats == Repeats) continue; await Task.Delay(Settle); if (s.Want != null) continue;
                if (await Ask(d, "read", () => Link.Read(d)) is { } got && got.Now != value && s.Want == null) { repeats++; s.Sent = -1; s.Want = want; }
            }
            return true;
        }
        finally { s.Sending = null; }
    }

    /// <summary>One step brighter or darker, for keys. Steps that come while the monitor is still being asked are added up. Returns the new brightness, or null.</summary>
    public static Task<double?> Step(Display d, double by) { var s = Of(d); s.Steps += by; return s.Stepping ??= Walk(d, s); }
    private static async Task<double?> Walk(Display d, State s)
    {
        await Task.Yield();
        try
        {
            while (true)
            {
                double? now = s.Want ?? (s.At > 0 && Environment.TickCount64 - s.At < Fresh ? s.Level : await Read(d)); double steps = s.Steps; s.Steps = 0; if (now is not { } from) return null;
                double to = Math.Clamp(Math.Round(from + steps, 2), 0, 1); var sent = Set(d, to); if (s.Works) return to; // the monitor has taken a value before: no need to wait
                if (!await sent) return null; if (s.Steps == 0) return to;
            }
        }
        finally { s.Stepping = null; }
    }

    private static async Task<T?> Ask<T>(Display d, string what, Func<T?> question) where T : struct
    {
        await _one.WaitAsync();
        try
        {
            bool first = !_proven.Contains(d.Key + what); if (first && !Mark(d, what)) return null;
            T? answer = null; for (int i = 0; i < Tries && answer == null; i++) { if (i > 0) await Task.Delay(Pause); answer = await Task.Run(question); }
            if (first) { _proven.Add(d.Key + what); Unmark(); } return answer;
        }
        finally { _one.Release(); }
    }

    // ---- the safety catch -----------------------------------------------------------------------------------

    // A few monitors make Windows itself crash when they are spoken to. Before the first question to each, a note is written straight to the disk,
    // and removed after the answer. A note that is still there at the next start means that the PC didn't survive it.
    private static string Note => Path.Combine(Folder, "monitor-try.txt");
    private static bool Mark(Display d, string what)
    {
        try { Directory.CreateDirectory(Folder); using var f = new FileStream(Note, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough); f.Write(System.Text.Encoding.UTF8.GetBytes(d.Name + ": " + what)); f.Flush(true); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } // without the catch, it isn't tried
    }
    private static void Unmark() { try { File.Delete(Note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>Pier is closing in the ordinary way, perhaps in the middle of a try.</summary>
    public static void Leave() { if (Folder.Length > 0 && File.Exists(Note)) Unmark(); }
    /// <summary>Did the last try end in a crash? Asked once, at the start.</summary>
    public static bool Crashed() { if (!File.Exists(Note)) return false; Unmark(); return true; }
}
