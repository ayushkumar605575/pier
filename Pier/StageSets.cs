using System;
using System.Collections.Generic;
using System.Linq;

namespace Pier;

/// <summary>Apps that come to the front together under one name ("Mail", "Code"). Unlike a group they don't belong together otherwise, so an app can be in several. Its ID is also the name of its shortcut key.</summary>
public sealed class StageSet { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public List<string> Apps { get; set; } = new(); }

internal static class StageSets
{
    public const string Key = "set:"; private const string Glyph = "\uE7C4";
    public static StageSet? Find(Settings s, string id) => s.StageSets.Find(x => x.Id == id);
    /// <summary>Asks for a name. A set of the same name is replaced and keeps its shortcut key.</summary>
    public static void Ask(App app, List<string> apps, Action? done)
    {
        if (apps.Count == 0) { Osd.Message("\uE783", L.T("No windows are open"), null); return; } apps = apps.ToList(); // it may be the list of a group, which goes on changing
        new NameWindow("Named set", "Name", "", string.Join(", ", apps.Select(Wellbeing.NameOf)) + "\n" + L.T("A set with the same name is replaced."), n =>
        {
            if (n.Length == 0) return false; var s = app.Settings; if (s.StageSets.Find(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)) is { } old) { old.Name = n; old.Apps = apps; } else s.StageSets.Add(new StageSet { Id = Key + Guid.NewGuid().ToString("N")[..8], Name = n, Apps = apps });
            s.Save(); Osd.Message(Glyph, L.T("Set saved: {0}", n), null); done?.Invoke(); return true;
        }).Show();
    }
    public static void Remove(App app, string id) { var s = app.Settings; s.StageSets.RemoveAll(x => x.Id == id); s.Hotkeys.Remove(id); s.Aliases.Remove(id); s.Save(); app.BindKeys(); }

    /// <summary>Swaps the whole set in on the screen in use. The other screens stay as they are, and no app is started.</summary>
    public static async void Bring(App app, StageSet set)
    {
        if (!app.Settings.Stage) { Osd.Message(Glyph, L.T("This needs Stage Manager, which is off."), null); return; }
        var stage = app.StageOn(Native.MonitorFromWindow(app.Tracker.Foreground, 2)) ?? app.StageOn(app.Pointed().Handle); if (stage == null) { Osd.Message(Glyph, L.T("Stage Manager is off on this screen."), null); return; }
        if (!await stage.Bring(set.Apps)) Osd.Message("\uE783", L.T("{0}: none of its apps is open on this screen", set.Name), null);
    }
}
