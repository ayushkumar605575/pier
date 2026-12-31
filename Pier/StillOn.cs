using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Apps whose last window is gone but whose program still runs. Made only while Settings.DotsBehind is on. Pier knows only programs of which it has seen a window. It looks once, some seconds after the
/// last one went, because most programs end by then, and Windows tells when one ends later. Nothing is asked at intervals.
/// </summary>
internal sealed class StillOn : IDisposable
{
    private sealed class One { public AppEntry App = null!; public readonly HashSet<IntPtr> Wins = new(); public readonly Dictionary<uint, string> Ids = new(); public readonly List<Process> Left = new(); }
    private const int Most = 24; private readonly App _app; private readonly Dictionary<string, One> _all = new(); private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) }; private bool _closed;
    public event Action? Changed;
    public StillOn(App app) { _app = app; _soon.Tick += (_, _) => { _soon.Stop(); Settle(); }; app.Tracker.Changed += Look; Look(); }

    public bool Has(string id) => _all.TryGetValue(id, out var a) && a.Left.Count > 0;

    /// <summary>A window on another workspace isn't in the tracker's list, but it is still there and visible to Windows.</summary>
    private static bool Open(One a) { a.Wins.RemoveWhere(h => !Native.IsWindow(h)); return a.Wins.Any(Native.IsWindowVisible); }
    /// <summary>Another app has a window in the same program, as Chrome and the web apps installed from it. Ending it would take that one along.</summary>
    private bool Shares(One a, uint pid) => _all.Values.Any(o => o != a && o.Ids.ContainsKey(pid) && Open(o));
    private void Look()
    {
        bool news = false;
        foreach (var w in _app.Tracker.Windows)
        {
            if (!w.App.IsProgram) continue; if (!_all.TryGetValue(w.App.Id, out var a)) _all[w.App.Id] = a = new One(); a.App = w.App; if (a.Left.Count > 0) { Drop(a); news = true; } if (!a.Wins.Add(w.Handle)) continue;
            Native.GetWindowThreadProcessId(w.Handle, out uint pid); foreach (var o in _all.Values) if (o != a && o.Left.Count > 0 && o.Ids.ContainsKey(pid)) { Drop(o); news = true; } if (pid == 0 || pid == Environment.ProcessId || a.Ids.ContainsKey(pid) || Native.ExePath(pid) is not { } exe || Frozen.Shared.Contains(Path.GetFileNameWithoutExtension(exe))) continue;
            if (a.Ids.Count >= Most) a.Ids.Remove(a.Ids.Keys.First()); a.Ids[pid] = exe;
        }
        if (!_soon.IsEnabled && _all.Values.Any(a => a.Left.Count == 0 && !Open(a))) _soon.Start(); if (news) Changed?.Invoke();
    }
    private void Settle()
    {
        bool news = false;
        foreach (var (id, a) in _all.ToList())
        {
            if (a.Left.Count > 0 || Open(a)) continue;
            foreach (var (pid, exe) in a.Ids)
            {
                if (Native.ExePath(pid) != exe || Shares(a, pid)) continue; Process? p = null; // it has ended, and the number may belong to another one by now
                try { p = Process.GetProcessById((int)pid); p.EnableRaisingEvents = true; p.Exited += (_, _) => _app.Dispatcher.BeginInvoke(() => Ended(id, p)); if (p.HasExited) p.Dispose(); else a.Left.Add(p); }
                catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { p?.Dispose(); } // it runs as administrator, or ended just now
            }
            if (a.Left.Count == 0) _all.Remove(id); else news = true;
        }
        if (news) Changed?.Invoke();
    }
    private void Ended(string id, Process p) { if (_closed || !_all.TryGetValue(id, out var a) || !a.Left.Remove(p)) return; p.Dispose(); if (a.Left.Count > 0) return; if (!Open(a)) _all.Remove(id); Changed?.Invoke(); }
    private static void Drop(One a) { a.Left.ForEach(p => p.Dispose()); a.Left.Clear(); }

    /// <summary>Ends the program, always after a question, because it may be in the middle of something.</summary>
    public async void Stop(string id)
    {
        if (!Has(id)) return; var a = _all[id]; string name = a.App.Name;
        if (!Frozen.Sure(_app, L.T("Stop {0}?", name) + "\n\n" + L.T("It has no window, but it still runs, perhaps to receive messages or to finish something. What it hasn't saved is lost."))) return;
        if (_closed) return; var left = a.Left.ToList(); if (left.Count == 0) return; // it ended by itself, or has a window again
        bool gone = await Task.Run(() => left.All(p => { try { p.Kill(); return p.WaitForExit(4000); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { try { return p.HasExited; } catch (Exception x) when (x is Win32Exception or InvalidOperationException) { return true; } } }));
        Osd.Message(gone ? "\uE73E" : "\uE7BA", L.T(gone ? "{0} was ended" : "{0} can only be ended in Task Manager. Click to open it.", name), gone ? null : () => Shell.Open("taskmgr.exe"), !gone);
    }
    public void Dispose() { if (_closed) return; _closed = true; _soon.Stop(); _app.Tracker.Changed -= Look; foreach (var a in _all.Values) Drop(a); _all.Clear(); Changed?.Invoke(); }
}
