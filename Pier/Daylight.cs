using System;

namespace Pier;

/// <summary>
/// The light Windows theme by day and the dark one by night, at set times. It acts once per change: a theme chosen by hand in between stays until the next one.
/// The user's own theme is kept in the settings and comes back when this is turned off or Pier closes. Bedtime mode goes first; meanwhile only
/// the theme it will put back is changed. Themes are numbers as in Settings.SavedLight: 1 apps light, 2 Windows light.
/// </summary>
internal static class Daylight
{
    private const int Dark = 0, Light = 3;

    /// <summary>The latest change before now, or null if the two times are the same.</summary>
    public static (DateTime At, int Theme)? Last(DateTime now, string dark, string light)
    {
        if (Schedule.Time(dark) is not { } d || Schedule.Time(light) is not { } l || d == l) return null; (DateTime At, int Theme)? last = null;
        foreach (int back in new[] { 1, 0 }) foreach (var (time, theme) in new[] { (d, Dark), (l, Light) }) { var at = DateTime.SpecifyKind(now.Date.AddDays(-back) + time, DateTimeKind.Unspecified); if (at <= now && (last == null || at > last.Value.At)) last = (at, theme); }
        return last;
    }

    /// <summary>Called once a minute, and after settings changes. bed: bedtime mode has made Windows dark.</summary>
    public static void Run(Settings s, DateTime now, bool bed)
    {
        if (!s.ThemeTimes || Last(now, s.DarkFrom, s.LightFrom) is not var (at, theme)) { if (s.SavedTheme != null || s.ThemeAt != null) Restore(s, true, bed); return; }
        if (s.ThemeAt == at) return;
        s.SavedTheme ??= Current(s); s.ThemeSet = theme; s.ThemeAt = at; s.Save(); // written first, so a crash can be undone
        Set(s, theme, bed);
    }

    /// <summary>Puts the user's own theme back, unless it was changed by hand since. off: turned off, so that turning it on again acts at once.</summary>
    public static void Restore(Settings s, bool off = false, bool bed = false)
    {
        if (s.SavedTheme is not { } own) { if (off && s.ThemeAt != null) { s.ThemeAt = null; s.Save(); } return; }
        bool ours = Current(s) == s.ThemeSet; if (ours) Set(s, own, bed); if (ours || off) s.ThemeAt = null; s.SavedTheme = s.ThemeSet = null; s.Save();
    }

    /// <summary>A theme the user asked for, by hand or with a scene: as elsewhere, it stays until the next change of theme, and bedtime mode goes first.</summary>
    internal static void Choose(Settings s, bool dark, bool bed) => Set(s, dark ? Dark : Light, bed);

    private const double Slow = 30; // minutes in which the warm colours come and go
    /// <summary>How warm the screen is to be now. It comes and goes slowly, a small step each minute.</summary>
    internal static double Warmth(Settings s, DateTime now)
    {
        if (!s.Warm || Schedule.Time(s.WarmFrom) is not { } from || Schedule.Time(s.WarmTo) is not { } to || from == to) return 0;
        const double Day = 24 * 60; double long_ = ((to - from).TotalMinutes + Day) % Day, since = ((now.TimeOfDay - from).TotalMinutes + Day) % Day; if (since >= long_) return 0;
        return Math.Round(s.WarmStrength * Math.Clamp(Math.Min(since + 1, long_ - since) / Math.Min(Slow, long_ / 2), 0, 1), 3);
    }

    private static int Current(Settings s) => s.SavedLight ?? Evening.Read();
    private static void Set(Settings s, int theme, bool bed)
    {
        if (Current(s) == theme) return; if (bed || s.SavedLight != null) { s.SavedLight = theme; s.Save(); } else Actions.Light(theme & 1, theme >> 1 & 1);
    }
}
