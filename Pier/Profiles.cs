using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Pier;

/// <summary>Named sets of settings, each with its own dock. One readable file per profile, in the settings folder.</summary>
internal static class Profiles
{
    private static string Folder => Path.Combine(Settings.Dir, "profiles");
    private static string FileOf(string name) => Path.Combine(Folder, name + ".json");

    public static List<string> All()
    {
        try { return Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList() : new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }
    /// <summary>A name that is safe as a file name, or empty.</summary>
    public static string Clean(string name) { var bad = Path.GetInvalidFileNameChars(); var s = string.Concat(name.Where(c => !bad.Contains(c))).Trim().TrimEnd('.'); return s.Length > 40 ? s[..40].Trim() : s; }

    private static bool Keep(Settings s, string name)
    {
        try { Directory.CreateDirectory(Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        return s.Export(FileOf(name));
    }
    /// <summary>Starts a new profile as a copy of what is on screen now.</summary>
    public static bool Create(App app, string name)
    {
        name = Clean(name); var all = All(); if (name.Length == 0 || all.Contains(name, StringComparer.OrdinalIgnoreCase)) return false; var s = app.Settings;
        if (s.Profile.Length == 0) { string first = L.T("Main"); for (int i = 2; all.Contains(first, StringComparer.OrdinalIgnoreCase) || first.Equals(name, StringComparison.OrdinalIgnoreCase); i++) first = L.T("Main") + " " + i; s.Profile = first; }
        if (!Keep(s, s.Profile)) return false; s.Profile = name; s.Save(); return Keep(s, name);
    }
    public static void Switch(App app, string name)
    {
        var now = app.Settings; if (name.Length == 0 || name.Equals(now.Profile, StringComparison.OrdinalIgnoreCase) || !File.Exists(FileOf(name))) return;
        if (Settings.Import(FileOf(name)) is not { } next) { Osd.Message("\uE783", L.T("That profile can't be read"), null); return; }
        if (now.Profile.Length > 0 && !Keep(now, now.Profile)) return; // never lose the current one
        next.Language = now.Language; next.Hotkeys = now.Hotkeys; next.Layouts = now.Layouts; next.Scenes = now.Scenes; next.StageSets = now.StageSets; next.OwnPlaces = now.OwnPlaces; next.Aliases = now.Aliases; next.Searches = now.Searches; next.MusicSkip = now.MusicSkip; next.HintsOff = now.HintsOff; next.HintNos = now.HintNos; /* "Never again" is meant for all of them */ next.OffersOff = now.OffersOff; next.OfferSkip = now.OfferSkip; next.UseHistory = now.UseHistory; next.ClipHistory = now.ClipHistory; next.ShelfCopies = now.ShelfCopies; next.ShelfOnce = now.ShelfOnce; next.ClipPictures = now.ClipPictures; next.ClipKeep = now.ClipKeep; next.ClipMost = now.ClipMost; next.ClipSkip = now.ClipSkip; /* otherwise a switch could delete the clipboard history, or the list of what was in use */ next.MonitorBrightness = now.MonitorBrightness; /* Pier turns it off for good if Windows stops while a monitor is tried */ next.ProfileOne = now.ProfileOne; next.ProfileMany = now.ProfileMany; // the same in every profile
        app.Replace(next, name); Osd.Message("\uE77B", name, null);
    }
    public static void Next(App app) { var all = All(); if (all.Count > 0) Switch(app, all[(all.FindIndex(n => n.Equals(app.Settings.Profile, StringComparison.OrdinalIgnoreCase)) + 1) % all.Count]); }
    public static void Delete(App app, string name)
    {
        var s = app.Settings; if (name == s.Profile) return; try { File.Delete(FileOf(name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        if (s.ProfileOne == name) s.ProfileOne = ""; if (s.ProfileMany == name) s.ProfileMany = ""; s.Save();
    }
    /// <summary>Follows the "one screen" and "more screens" choices, only when that actually changes, so a profile picked by hand stays.</summary>
    public static void Follow(App app, int screens)
    {
        int kind = Math.Min(screens, 2); if (kind == app.Settings.ProfileScreens) return; app.Settings.ProfileScreens = kind; app.Settings.Save(); /* kept, so that a start of Pier isn't a change */ Switch(app, kind == 1 ? app.Settings.ProfileOne : app.Settings.ProfileMany);
    }
}
