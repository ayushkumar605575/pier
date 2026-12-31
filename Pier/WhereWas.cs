using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// Back at the PC after ten minutes or more: which apps were in use before, and what the user wanted to do next. Made only while the setting is on. Nothing is asked repeatedly:
/// locking, sleep, the clock's minute and a change of the window in use come anyway. The apps are in memory only, by name, never what was open in them.
/// </summary>
internal sealed class WhereWas : IDisposable
{
    public const string Glyph = "\uE81C"; private const int Most = 120; private static readonly TimeSpan Long = TimeSpan.FromMinutes(10);
    private readonly App _app; private DateTime? _left; private List<Win> _used = new(); private bool _locked, _closed;
    public WhereWas(App app)
    {
        _app = app; SystemEvents.SessionSwitch += OnSession; SystemEvents.PowerModeChanged += OnPower; app.Status.Minute += Minute; app.Tracker.ForegroundChanged += Touched;
    }
    private void OnSession(object s, SessionSwitchEventArgs e) => _app.Dispatcher.BeginInvoke(async () =>
    {
        if (_closed) return; if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) { _locked = true; Gone(); }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) { await Task.Delay(1200); /* until the desktop is there */ if (_closed) return; _locked = false; Back(); }
    });
    private void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Suspend) _app.Dispatcher.BeginInvoke(() => { if (!_closed) Gone(); }); }
    private void Minute()
    {
        if (_locked) return; double idle = Native.Idle(); if (_left != null) { if (idle < 60) Back(); }
        else if (idle >= Long.TotalSeconds && !_app.Status.Playing && !_app.Tracker.Fullscreen) Gone(); // someone who watches a film or listens is still there
    }
    private void Touched() { if (_left != null && !_locked && Native.Idle() < 3) Back(); }
    private void Gone() { if (_left != null) return; _left = DateTime.Now.AddSeconds(-Native.Idle()); _used = _app.Tracker.ByUse(); }
    private void Back()
    {
        if (_left is not { } left) return; _left = null; var used = _used; _used = new(); Tell(used, DateTime.Now - left);
    }
    internal void Tell(List<Win> used, TimeSpan away)
    {
        string next = Next; if (next.Length == 0 && (away < Long || _app.Tracker.Fullscreen)) return;
        var there = _app.Tracker.Windows; var last = used.Where(w => there.Any(x => x.Handle == w.Handle)).DistinctBy(w => w.App.Id).Take(2).ToList(); string before = last.Count > 0 ? L.T("Before you left: {0}", string.Join(", ", last.Select(w => w.App.Name))) : "";
        if (next.Length > 0) { Set(""); Osd.Stay(Glyph, L.T("Next: {0}", next) + (before.Length > 0 && away >= Long ? "\n" + before : "")); return; } // this one waits for a click
        if (last.Count > 0) Osd.Message(Glyph, before, () => { if (Native.IsWindow(last[0].Handle)) _app.Restore(last[0]); }, ms: 12000);
    }
    public void Dispose() { if (_closed) return; _closed = true; SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower; _app.Status.Minute -= Minute; _app.Tracker.ForegroundChanged -= Touched; }

    // ---- the user's note: private, so only in a file of its own, and gone once it was shown ----------------

    private static string FilePath => Path.Combine(Settings.Dir, "next.txt"); private static string? _next;
    public static string Next { get { if (_next == null) { _next = ""; try { if (File.Exists(FilePath)) _next = Clean(File.ReadAllText(FilePath)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } return _next; } }
    private static string Clean(string s) { s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); return s.Length > Most ? s[..Most].TrimEnd() : s; }
    public static void Set(string text)
    {
        _next = Clean(text); try { if (_next.Length == 0) File.Delete(FilePath); else { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath, _next); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it is still there until Pier closes
    }
    public static void Ask() => new NameWindow("A note for when I'm back", "What I want to do next", Next, "Pier shows it when you unlock the PC or come back after ten minutes, and it stays until you click it. Leave it empty to take it away.", t => { Set(t); return true; }, Most).Show();
}
