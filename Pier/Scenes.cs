using System;
using System.Collections.Generic;
using System.Linq;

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
    public string When { get; set; } = "";         // starts by itself: one, many (screens)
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

    public static void Run(App app, Scene x)
    {
        string? missing = null;
        if (x.Output.Length > 0) { var all = app.Status.Audio.Devices(); if (all.All(d => d.Id != x.Output)) missing = x.OutputName; else if (!all.First(d => d.Id == x.Output).Current) Audio.Use(x.Output); }
        if (Guid.TryParse(x.Power, out var mode)) PowerMode.Choose(mode);
        if (x.Theme.Length > 0) Daylight.Choose(app.Settings, x.Theme == "dark", app.Well.BedOn && app.Well.Rules.BedDark);
        if (x.Focus > 0) app.Focus.Start(x.Focus);
        if (Layouts.Find(app.Settings, x.Layout) is { } layout) Layouts.Open(app, layout);
        Osd.Message(Glyph, missing == null ? x.Name : x.Name + "  ·  " + L.T("{0} isn't connected", missing), null);
    }

    /// <summary>Starts the scene for one or for more screens when that changes, but not when Pier starts. True if it places windows.</summary>
    public static bool Follow(App app, int screens)
    {
        int kind = Math.Min(screens, 2), was = _screens; _screens = kind; if (was == 0 || was == kind || app.Settings.Scenes.Find(x => x.When == (kind == 1 ? "one" : "many")) is not { } scene) return false;
        Run(app, scene); return Layouts.Find(app.Settings, scene.Layout) != null;
    }
}
