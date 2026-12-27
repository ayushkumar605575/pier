using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Pier;

/// <summary>Where an app's window was last, for one set of screens: at home with one screen it may be somewhere else than at a desk with two.</summary>
public sealed class Spot { public string Screens { get; set; } = ""; public int Day { get; set; } public LayoutWindow Window { get; set; } = new(); }

/// <summary>
/// After Pier or the PC was started, the first window of each app goes back to the screen and place where the app was last. From then on Pier leaves
/// that app alone, and so it does with windows that were open already. Kept in places.json: apps and places, never titles or documents. Everything
/// happens on events that come anyway, and the file is written at most once a minute, only if something changed.
/// </summary>
internal sealed class Places : IDisposable
{
    private const int Most = 200; private static string FilePath => Path.Combine(Settings.Dir, "places.json"); private static readonly string Temp = Path.GetTempPath();
    private readonly App _app; private readonly HashSet<string> _done; private readonly Dictionary<IntPtr, IntPtr> _travel = new(); private readonly List<Spot> _all; private bool _changed, _closed;

    public Places(App app)
    {
        _app = app; _done = app.Tracker.Windows.Select(w => w.App.Id).ToHashSet(StringComparer.OrdinalIgnoreCase); _all = Load();
        app.Tracker.Moved += Note; app.Tracker.ForegroundChanged += Note; app.Status.Minute += Save; Note();
    }
    private static List<Spot> Load()
    {
        _unread = false; var all = Read(); foreach (var s in all) s.Window.App = Catalog.Current(s.Window.App); return all.OrderByDescending(s => s.Day).DistinctBy(s => (s.Screens, s.Window.App.ToLowerInvariant())).ToList();
    }
    private static bool _unread; // the file is there, but another program held it: what it says isn't replaced in this session
    private static List<Spot> Read()
    {
        try { return File.Exists(FilePath) ? (JsonSerializer.Deserialize<List<Spot>>(Settings.ReadAll(FilePath)) ?? new()).Where(s => s is { Screens: not null, Window: { App: not null, Screen: not null } w } && w.W is > 0 and <= 4 && w.H is > 0 and <= 4 && Math.Abs(w.X) <= 4 && Math.Abs(w.Y) <= 4).Take(Most).ToList() : new(); }
        catch (JsonException) { return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _unread = true; return new(); }
    }
    private void Save()
    {
        if (!_changed || _unread) return; _changed = false; foreach (var s in _all.OrderByDescending(s => s.Day).Skip(Most).ToList()) _all.Remove(s);
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_all)); File.Move(FilePath + ".tmp", FilePath, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // with the next change
    }
    /// <summary>Turned off: nothing stays behind.</summary>
    public static void Forget() { try { File.Delete(FilePath); _unread = false; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    internal static string Name(List<Native.MonitorInfo> mons) => string.Join(" ", mons.OrderBy(m => m.Device, StringComparer.Ordinal).Select(m => $"{m.Device[(m.Device.LastIndexOf('\\') + 1)..]}:{m.Bounds.Width}x{m.Bounds.Height}@{m.Bounds.Left},{m.Bounds.Top}"));
    private Spot? Find(string screens, string app) => _all.Find(s => s.Screens == screens && s.Window.App.Equals(app, StringComparison.OrdinalIgnoreCase));
    internal static bool Sizable(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x00040000) != 0; // leaves out start pictures and sign-in boxes

    /// <summary>The place of the window in use, after it moved or another one came to the front.</summary>
    private void Note()
    {
        var h = _app.Tracker.Foreground; if (_app.Tracker.ActiveApp is not { IsProgram: true } a || !_done.Contains(a.Id) || _travel.ContainsKey(h) || _app.Dropped(h) || _app.Tracker.Fullscreen || !Native.IsWindowVisible(h) || Native.IsIconic(h) || !Sizable(h)) return;
        if (a.Exe != null && a.Exe.StartsWith(Temp, StringComparison.OrdinalIgnoreCase)) return; // a setup program
        var mons = Native.Monitors(); if (Layouts.Read(a.Id, h, mons) is not { } now) return; string screens = Name(mons); int day = DateOnly.FromDateTime(DateTime.Now).DayNumber; var s = Find(screens, a.Id);
        if (s == null) _all.Add(s = new Spot { Screens = screens }); else if (s.Day == day && s.Window is var w && w.Screen == now.Screen && w.X == now.X && w.Y == now.Y && w.W == now.W && w.H == now.H && w.Max == now.Max) return;
        s.Day = day; s.Window = now; _changed = true;
    }

    /// <summary>The screen a window is on, or on its way to: Stage Manager must not make room for it where it only passes.</summary>
    public IntPtr ScreenOf(IntPtr h) => _travel.Count > 0 && _travel.TryGetValue(h, out var to) ? to : Native.MonitorFromWindow(h, 2);

    /// <summary>A window was just opened. True if it is the app's first one and Pier knows where that belongs; a start picture that comes before it counts too.</summary>
    /// <param name="wish">The screen on which the user wants it now (Arrivals). A place on another screen then doesn't count.</param>
    public bool Opened(Win w, IntPtr? wish)
    {
        if (!w.App.IsProgram || _done.Contains(w.App.Id)) return false; var mons = Native.Monitors(); var to = Find(Name(mons), w.App.Id)?.Window; bool known = to != null && mons.Any(m => m.Device == to.Screen && (wish == null || m.Handle == wish));
        if (!Sizable(w.Handle)) return known; _done.Add(w.App.Id); if (Layouts.Busy) return false; // that puts it in a place of its own
        if (known) Take(w, to!, mons); return known;
    }
    private async void Take(Win w, LayoutWindow to, List<Native.MonitorInfo> mons)
    {
        var h = w.Handle; if (Layouts.There(h, to, mons) || WindowTracker.IsFullscreen(h)) return; Native.GetWindowRect(h, out var first);
        _travel[h] = Layouts.Target(to, mons).Mon.Handle; try { await Layouts.Put(_app, h, to, mons); } finally { _travel.Remove(h); } if (_closed) return; _app.UpdateStages(); Note();
        await Task.Delay(900); if (_closed) return; if (!Native.IsWindow(h)) { _done.Remove(w.App.Id); return; } // that was only its start picture
        if (!Layouts.There(h, to, mons) && Native.GetWindowRect(h, out var now) && now.Equals(first)) { await Layouts.Put(_app, h, to, mons); if (!_closed) _app.UpdateStages(); } // some apps go to a place of their own once they are ready. If it is anywhere else, the user moved it
    }
    public void Dispose() { if (_closed) return; _closed = true; _app.Tracker.Moved -= Note; _app.Tracker.ForegroundChanged -= Note; _app.Status.Minute -= Save; Save(); }
}
