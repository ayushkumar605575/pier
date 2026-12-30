using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;

namespace Pier;

/// <summary>Several things that are set together, such as for work or for a film. What is empty stays as it is. Its ID is also the name of its shortcut key.</summary>
public sealed class Scene
{
    public string Id { get; set; } = ""; public string Name { get; set; } = "";
    public string Layout { get; set; } = "";       // ID of a window layout
    public string Output { get; set; } = "";       // sound output, with its name for when it isn't connected
    public string OutputName { get; set; } = "";
    public string Power { get; set; } = "";        // as in PowerMode.Modes
    public string Theme { get; set; } = "";        // light, dark
    public double Focus { get; set; }              // minutes of the focus timer
    public string When { get; set; } = "";         // starts by itself: one, many (screens), time, app (one opens), gone (it is closed), plugged, battery, device (a Bluetooth device connects)
    public string At { get; set; } = "09:00"; public string Days { get; set; } = ""; // for a time, on these days: empty for every day, work, end
    public string Of { get; set; } = ""; public string OfName { get; set; } = ""; // which app or device; the name is only for a device that isn't there
}

internal static class Scenes
{
    public const string Key = "scene:", Glyph = "\uE945"; private static int _screens;
    public static Scene? Find(Settings s, string id) => s.Scenes.Find(x => x.Id == id);
    public static Scene? Add(App app, string name)
    {
        name = name.Trim(); var s = app.Settings; if (name.Length == 0 || s.Scenes.Any(x => x.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return null;
        var made = new Scene { Id = Key + Guid.NewGuid().ToString("N")[..8], Name = name }; s.Scenes.Add(made); s.Save(); return made;
    }
    public static void Remove(App app, string id) { var s = app.Settings; s.Scenes.RemoveAll(x => x.Id == id); s.Hotkeys.Remove(id); s.Aliases.Remove(id); s.Save(); app.BindKeys(); }

    /// <summary>When one was started last, by itself or by the user.</summary>
    internal static long Ran { get; private set; } = -1_000_000;
    /// <param name="why">What started it, if it wasn't the user.</param>
    public static void Run(App app, Scene x, string? why = null)
    {
        Ran = Environment.TickCount64; string? missing = null;
        if (x.Output.Length > 0) { var all = app.Status.Audio.Devices(); if (all.All(d => d.Id != x.Output)) missing = x.OutputName; else if (!all.First(d => d.Id == x.Output).Current) Audio.Use(x.Output); }
        if (Guid.TryParse(x.Power, out var mode)) PowerMode.Choose(mode);
        if (x.Theme.Length > 0) Daylight.Choose(app.Settings, x.Theme == "dark", app.Well.BedOn && app.Well.Rules.BedDark);
        if (x.Focus > 0) app.Focus.Start(x.Focus);
        if (Layouts.Find(app.Settings, x.Layout) is { } layout && (why == null || !app.Tracker.Filled)) Layouts.Open(app, layout); // by itself, it doesn't disturb a film or a presentation
        Osd.Message(Glyph, x.Name + (why == null ? "" : "  ·  " + why) + (missing == null ? "" : "  ·  " + L.T("{0} isn't connected", missing)), null);
    }

    /// <summary>Starts the scene for one or for more screens when that changes, but not when Pier starts. True if it places windows.</summary>
    public static bool Follow(App app, int screens)
    {
        int kind = Math.Min(screens, 2), was = _screens; _screens = kind; if (was == 0 || was == kind || app.Settings.Scenes.Find(x => x.When == (kind == 1 ? "one" : "many")) is not { } scene) return false;
        Run(app, scene); return Layouts.Find(app.Settings, scene.Layout) != null;
    }
}

/// <summary>
/// Starts scenes by themselves: at a time, when an app opens or is closed, with the charger, or when a Bluetooth device connects. It exists only while a scene asks for that, and hears of all of it through
/// events that come anyway. What was already so when Pier started counts for nothing. After a scene has started, no app or device starts another for a while: its own window layout opens apps, too.
/// </summary>
internal sealed class Cues : IDisposable
{
    public static readonly (string Key, string Name)[] All = { ("", "No"), ("time", "At a time"), ("app", "When an app opens"), ("gone", "When an app is closed"), ("plugged", "When the charger is connected"), ("battery", "When the charger is removed"), ("device", "When a Bluetooth device connects"), ("one", "When only one screen is left"), ("many", "When another screen is connected") };
    /// <summary>Only one scene can have each of these.</summary>
    public static bool Single(string when) => when is "one" or "many" or "plugged" or "battery";
    public static bool Needed(Settings s) => s.Scenes.Any(x => x.When is "time" or "app" or "gone" or "plugged" or "battery" or "device");
    public static bool Devices(Settings s) => s.Scenes.Any(x => x.When == "device");

    private const int Quiet = 30_000; private readonly App _app; private DateTime _last = DateTime.Now; private bool _plugged; private readonly Dictionary<IntPtr, (string App, bool Away)> _windows = new(); private HashSet<string> _open = new(), _watched = new();
    private readonly DispatcherTimer _gone = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
    public Cues(App app) { _app = app; _plugged = Power.Read().Charging; _gone.Tick += (_, _) => { _gone.Stop(); Gone(); }; app.Status.Minute += Minute; app.Tracker.Changed += Look; Renew(); }
    public void Dispose() { _gone.Stop(); _app.Status.Minute -= Minute; _app.Tracker.Changed -= Look; }

    /// <summary>The scenes have changed. An app that is open already doesn't count as opened.</summary>
    public void Renew()
    {
        _watched = _app.Settings.Scenes.Where(x => x.When is "app" or "gone" && x.Of.Length > 0).Select(x => x.Of).ToHashSet(); foreach (var h in _windows.Where(w => !_watched.Contains(w.Value.App)).Select(w => w.Key).ToList()) _windows.Remove(h); var had = _open; Note(); _open = Apps(); _open.UnionWith(had.Where(_watched.Contains)); if (_open.Count > Apps().Count) _gone.Start();
    }
    private HashSet<string> Apps() => _windows.Values.Select(w => w.App).ToHashSet();
    /// <summary>The windows of the apps that matter. Those on another workspace can't be seen, but are still open.</summary>
    private void Note()
    {
        if (_watched.Count == 0) { _windows.Clear(); return; } var now = _app.Tracker.Windows.Where(w => _watched.Contains(w.App.Id)).ToDictionary(w => w.Handle, w => w.App.Id); bool on = _app.Tracker.Switching;
        foreach (var (h, w) in _windows.ToList()) if (!now.ContainsKey(h)) { if (!Native.IsWindow(h) || !Native.IsWindowVisible(h) || !on && !w.Away) _windows.Remove(h); else _windows[h] = (w.App, true); }
        foreach (var (h, a) in now) _windows[h] = (a, false);
    }
    private void Look()
    {
        if (_watched.Count == 0) return; Note(); var now = Apps(); var came = now.Except(_open).ToList(); _open.UnionWith(now); if (_open.Count > now.Count) { if (!_gone.IsEnabled) _gone.Start(); }
        if (!_app.Tracker.Switching) foreach (var a in came) Start("app", a, L.T("{0} was opened", Wellbeing.NameOf(a)));
    }
    /// <summary>An app is closed only when it hasn't come back after a moment: many close one window before they open the next.</summary>
    private void Gone() { Note(); var now = Apps(); var gone = _open.Except(now).ToList(); _open = now; foreach (var a in gone) Start("gone", a, L.T("{0} was closed", Wellbeing.NameOf(a))); }

    private void Minute()
    {
        var now = DateTime.Now; var last = _last; _last = now; foreach (var x in _app.Settings.Scenes.Where(x => x.When == "time")) if (Due(x, last, now)) { Scenes.Run(_app, x, now.ToString("t")); return; }
    }
    /// <summary>Has its time come since the last look? One that passed while the PC slept is left out.</summary>
    internal static bool Due(Scene x, DateTime last, DateTime now)
    {
        if (Schedule.Time(x.At) is not { } at || now <= last || now - last > TimeSpan.FromMinutes(10)) return false; var t = now.Date + at; if (t > now) t = t.AddDays(-1); if (t <= last) return false;
        bool free = t.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday; return x.Days switch { "work" => !free, "end" => free, _ => true };
    }
    /// <summary>The charger came or went, or something else about the power changed.</summary>
    public void Plug() { bool now = Power.Read().Charging; if (now == _plugged) return; _plugged = now; Start(now ? "plugged" : "battery", "", L.T(now ? "The charger is connected" : "The charger was removed")); }
    public void Came(Device d) => Start("device", d.Id, L.T("{0} connected", d.Name));
    private void Start(string when, string of, string why)
    {
        if (_app.Settings.Scenes.Find(x => x.When == when && x.Of == of || x.When == when && of.Length == 0) is not { } x || of.Length > 0 && Environment.TickCount64 - Scenes.Ran < Quiet) return; Scenes.Run(_app, x, why);
    }
}
