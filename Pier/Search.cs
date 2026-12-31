using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Pier;

/// <summary>One line in the search results.</summary>
internal sealed record Found(string Section, string Title, string Detail, string Glyph, AppEntry? App, string? Path, Action? Run, string? Key = null);

/// <summary>Search over apps, open windows, Windows settings and file names. All on this PC; what is typed is never stored.
/// A result's Key is what its short name and its number of uses are filed under. Files and windows have none.</summary>
internal static class Search
{
    public static List<Found> Run(App app, string q, FileNames? files, List<string>? inside = null)
    {
        var all = new List<Found>(); var s = app.Settings;
        int Rank(string? key, int score) => score < 30 ? 0 : score + (score >= 110 ? 45 : 0) + (int)(Learn.Bonus(s, key) * (score < 50 ? 0.5 : 1)); // a whole name typed out stays first
        if ((Typed(app, q) ?? Searches.Typed(s.Searches, q)) is { } typed) all.Add(typed);
        if (Calculator.Answer(q) is { } sum) all.Add(new("Calculator", sum, q, "\uE8EF", null, null, null));
        IEnumerable<(T Item, int Score)> Best<T>(IEnumerable<T> from, Func<T, int> score, int max) => from.Select(x => (x, s: score(x))).Where(x => x.s > 0).OrderByDescending(x => x.s).Take(max).Select(x => (x.x, x.s));

        all.AddRange(Best(Catalog.Apps, a => Rank(a.Id, Score(a.Name, q)), 6).Select(x => new Found("Apps", x.Item.Name, "", "", x.Item, null, x.Item.Launch, x.Item.Id)));
        all.AddRange(Best(app.Tracker.Windows.Select(w => (Win: w, Title: w.Title)), w => Score(w.Title, q) is var n && n >= 50 ? n : 0, 4).Select(x => new Found("Open windows", x.Item.Title, x.Item.Win.App.Name, "", x.Item.Win.App, null, () => app.Restore(x.Item.Win))));
        all.AddRange(Best(Pages, p => Rank("set:" + p.Page, Math.Max(Score(L.T(p.Title), q), Math.Max(Score(p.Title, q), p.Words.Split(' ').Max(w => w.StartsWith(q, StringComparison.OrdinalIgnoreCase) && q.Length > 1 ? 70 : 0)))), 4).Select(x => new Found("Settings", L.T(x.Item.Title), "", "\uE713", null, null, () => Shell.Open("ms-settings:" + x.Item.Page), "set:" + x.Item.Page)));
        var commands = Commands(app).ToList();
        all.AddRange(Best(commands, c => Math.Max(Score(L.T(c.Name), q), Score(c.Name, q)) is var n && n >= 50 ? Rank(c.Key, n) : 0, 3).Where(x => all.Count == 0 || all[0].Section != "Commands" || all[0].Title != L.T(x.Item.Name)).Select(x => new Found("Commands", L.T(x.Item.Name), "", x.Item.Key.StartsWith(Layouts.Key) ? Layouts.Glyph : "\uE756", null, null, x.Item.Do, x.Item.Key)));
        if (app.Clips is { Whole: true } clips) all.AddRange(Best(clips.Items.Where(c => c.Name.Length > 0), c => Score(c.Name, q), 3).Select(x => new Found("Clipboard", x.Item.Name, x.Item.Picture != null ? L.T("Picture") : ClipWindow.Called(x.Item), "\uE8C8", null, null, () => clips.Use(x.Item)))); // only what the user named; without a key, so nothing of it is counted or written down
        if (app.Tray is { } tray && q.Length > 1) all.AddRange(Best(tray.Items, x => Math.Max(Score(x.Name, q), Score(x.Tip, q)) is var n && n >= 50 ? n : 0, 3).Select(x => new Found("Tray icons", x.Item.Name, x.Item.Tip.Split('\n')[0] is var tip && tip != x.Item.Name ? tip : "", "\uE75B", x.Item.Shell ? null : x.Item.App, null, () => tray.Press(x.Item, TrayIcons.Click.Key)))); // without a key, so nothing of it is written down
        if (files != null && q.Length > 1) all.AddRange(files.Find(q, 7).Select(f => new Found("Files", System.IO.Path.GetFileName(f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f), f.StartsWith(FileNames.Recent, StringComparison.OrdinalIgnoreCase) ? L.T("Recent") : System.IO.Path.GetDirectoryName(f) ?? "", "", null, f, () => Shell.Open(f))));
        if (inside != null) all.AddRange(inside.Where(f => all.All(x => !f.Equals(x.Path, StringComparison.OrdinalIgnoreCase))).Take(5).Select(f => new Found("Inside files", System.IO.Path.GetFileName(f), System.IO.Path.GetDirectoryName(f) ?? "", "", null, f, () => Shell.Open(f))));
        // Its short name puts a result first, whatever else matches. A settings page or command that is really used may also pass the apps.
        foreach (var (key, name) in s.Aliases) if (name.Equals(q, StringComparison.CurrentCultureIgnoreCase) && Keyed(app, key) is { } known) { all.RemoveAll(x => x.Key == key); all.Insert(0, known with { Section = "Short names" }); }
        if (all.Count > 0 && all[0].Section == "Apps" && all.Where(x => x.Section is "Settings" or "Commands").Select(x => (x, n: Learn.Bonus(s, x.Key))).Where(x => x.n > 20 && x.n > Learn.Bonus(s, all[0].Key)).OrderByDescending(x => x.n).FirstOrDefault().x is { } often && Score(all[0].Title, q) < 100 && Score(often.Title, q) >= 60) { all.Remove(often); all.Insert(0, often); }
        return all;
    }

    /// <summary>Everything Launchpad can do by name.</summary>
    private static IEnumerable<(string Name, Action Do, string Key)> Commands(App app) =>
        Actions.CornerActions.Where(a => a is not ("launchpad" or "start") && (a is not ("taskshere" or "switchhere" or "desktophere" or "swapscreens" or "gather") || Native.Monitors().Count > 1)).Concat(new[] { "mute", "micmute", "stopwatch", "break", "bedtime", "awake", "ontop", "tidyback", "now", "next", "todo", "prompter", "mirror", "pin", "pinsaway", "tell", "saveplace" }).Where(a => Actions.On(app.Settings, a)).Concat(Actions.Names.Keys.Where(k => k.StartsWith("snap:") && Actions.On(app.Settings, k))).Select(a => (Actions.Names[a], (Action)(() => Actions.Run(a)), "do:" + a))
        .Concat(new (string, Action, string)[] { (Theme.Dark ? "Switch Windows to light" : "Switch Windows to dark", Actions.ToggleDark, "do:theme"), ("Sleep", () => Native.SetSuspendState(false, false, false), "do:sleep"), ("Pier settings", app.ShowSettings, "do:settings"), ("What is using a file…", () => Who.Pick(app), "do:who"), ("Save the windows open now…", () => Layouts.Ask(app), "do:savelayout") })
        .Concat(Projection.Select(p => (Called(p.Name), (Action)(() => Project(p.Switch)), "do:project" + p.Switch)))
        .Concat(app.Settings.Layouts.Select(l => (L.T("Layout: {0}", l.Name), (Action)(() => Layouts.Open(app, l)), l.Id)))
        .Concat(app.Settings.OwnPlaces.Select(p => (L.T("Place: {0}", p.Name), (Action)(() => Actions.Run(p.Id)), p.Id)))
        .Concat(app.Settings.Scenes.Select(x => (L.T("Scene: {0}", x.Name), (Action)(() => Scenes.Run(app, x)), x.Id)))
        .Concat(app.Settings.Stage ? app.Settings.StageSets.Select(x => (L.T("Set: {0}", x.Name), (Action)(() => StageSets.Bring(app, x)), x.Id)) : Enumerable.Empty<(string, Action, string)>())
        .Concat(Profiles.All().Where(p => p != app.Settings.Profile).Select(p => (L.T("Profile: {0}", p), (Action)(() => Profiles.Switch(app, p)), "profile:" + p)));
    /// <summary>The result filed under this key, or null if it is gone.</summary>
    internal static Found? Keyed(App app, string key)
    {
        if (key.StartsWith("set:") && Pages.FirstOrDefault(p => "set:" + p.Page == key) is { Title: not null } p) return new("Settings", L.T(p.Title), "", "\uE713", null, null, () => Shell.Open("ms-settings:" + p.Page), key); // the IDs of named sets begin the same
        if (Commands(app).FirstOrDefault(c => c.Key == key) is { Name: not null } c) return new("Commands", L.T(c.Name), "", key.StartsWith(Layouts.Key) ? Layouts.Glyph : "\uE756", null, null, c.Do, key);
        return Catalog.Find(key) is { } a ? new("Apps", a.Name, "", "", a, null, a.Launch, key) : null;
    }

    /// <summary>What to show on a second screen: the word to type, its name in the quick settings, and what Windows' own program for it is told.</summary>
    internal static readonly (string Word, string Name, string Switch)[] Projection = { ("main only", "Main only", "/internal"), ("duplicate", "Copy", "/clone"), ("extend", "Extend", "/extend"), ("second only", "Second", "/external") };
    internal static void Project(string how) => Shell.Open(System.IO.Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe"), how);
    private static string Called(string projection) => L.T("Second screen") + ": " + L.T(projection);

    /// <summary>A whole number in the digits of any script: \d in the patterns below also finds those of Hindi or Arabic, which int.Parse can't read.</summary>
    private static int Whole(string digits) => digits.Aggregate(0, (n, c) => n * 10 + (int)char.GetNumericValue(c));
    private const string Words = "timer|awake|stopwatch|dark|light|mute|volume|vol|brightness|remind|break|bedtime|limit|extend|duplicate|main only|second only|now|next|todo|quit|end|who uses";
    /// <summary>True if a command begins with this word, so that it can't stand for a search of the user's own.</summary>
    internal static bool Reserved(string word) => Words.Split('|').Any(w => w.Split(' ')[0].Equals(word, StringComparison.OrdinalIgnoreCase));
    /// <summary>A whole command, such as "timer 25" or "remind 14:30 Call the dentist". It comes first in the list, so that Enter runs it.</summary>
    internal static Found? Typed(App app, string q)
    {
        static Found Do(string title, string glyph, Action run, string detail = "") => new("Commands", title, detail, glyph, null, null, run);
        var m = Regex.Match(q.Trim(), "^(" + Words + @")(?:\s+(.+))?$", RegexOptions.IgnoreCase); if (!m.Success) return null; string word = m.Groups[1].Value.ToLowerInvariant(), rest = m.Groups[2].Value.Trim();
        int? percent = Regex.Match(rest, @"^(\d{1,3})\s*%?$") is { Success: true } p && Whole(p.Groups[1].Value) is var v and <= 100 ? v : null;
        switch (word)
        {
            case "timer":
                double minutes = app.Settings.FocusMinutes; if (rest.Length > 0) { var t = Regex.Match(rest, @"^(\d{1,3})\s*(m|min|mins|minutes?|h|hours?)?$", RegexOptions.IgnoreCase); if (!t.Success) return null; minutes = Whole(t.Groups[1].Value) * (t.Groups[2].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 60 : 1); }
                return minutes is < 1 or > 600 ? null : Do(L.T("Start the focus timer: {0} min", minutes), "\uE916", () => app.Focus.Start(minutes));
            case "awake":
                if (rest.Length == 0) return Do(L.T("Keep the PC awake") + ": " + L.T(app.Awake.On ? "Turn off" : "Until I turn it off"), Awake.Glyph, app.Awake.Toggle); if (rest.Equals("off", StringComparison.OrdinalIgnoreCase)) return app.Awake.On ? Do(L.T("Keep the PC awake") + ": " + L.T("Turn off"), Awake.Glyph, app.Awake.Stop) : null;
                if (Regex.Match(rest, @"^while\s+(.+)$", RegexOptions.IgnoreCase) is { Success: true } until) { if (app.Tracker.Windows.Select(w => w.App).DistinctBy(a => a.Id).Select(a => (App: a, Score: Score(a.Name, until.Groups[1].Value))).Where(x => x.Score >= 50).OrderByDescending(x => x.Score).FirstOrDefault().App is not { } job) return null; return Do(L.T("Keep the PC awake while {0} is open", job.Name), Awake.Glyph, () => app.Awake.While(app, job)); }
                var span = Regex.Match(rest, @"^(\d{1,4})\s*(m|min|mins|minutes?|h|hours?)?$", RegexOptions.IgnoreCase); if (!span.Success) return null; int stay = Whole(span.Groups[1].Value) * (span.Groups[2].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 60 : 1);
                return stay is < 1 or > 1440 ? null : Do(L.T("Keep the PC awake") + ": " + L.T("Until {0}", When(DateTime.Now.AddMinutes(stay))), Awake.Glyph, () => app.Awake.Start(stay));
            case "stopwatch": return rest.Length > 0 ? null : Do(L.T(Actions.Names["stopwatch"]), "\uE916", () => Actions.Run("stopwatch"));
            case "break": return rest.Length > 0 ? null : Do(L.T(Actions.Names["break"]), Wellbeing.MoveGlyph, () => Actions.Run("break"));
            case "bedtime": return rest.Length > 0 ? null : Do(L.T(app.Well.BedOn ? "Turn bedtime mode off" : "Turn bedtime mode on now"), Wellbeing.BedGlyph, app.Well.ToggleBed);
            case "quit": case "end":
                if (rest.Length == 0) return null; var open = app.Tracker.Windows.Concat(app.Tracker.Lost).ToList(); if (open.Select(w => w.App).DistinctBy(a => a.Id).Select(a => (App: a, Score: Score(a.Name, rest))).Where(x => x.Score >= 50).OrderByDescending(x => x.Score).FirstOrDefault().App is not { } which) return null; var its = open.Where(w => w.App.Id == which.Id).ToList();
                return word == "quit" ? Do(L.T("Close all windows of {0}", which.Name), "\uE711", () => app.Close(its), its.Count > 1 ? its.Count.ToString() : "") : Do(L.T("End {0}…", which.Name), "\uE7BA", () => { var frozen = its.Find(Frozen.Is); Frozen.End(app, frozen ?? its[0], frozen == null); }, L.T("Unsaved work in it is lost."));
            case "who uses": return rest.Trim('"') is var file && file.Length > 3 && file[1..3] == @":\" ? Do(L.T("What is using {0}?", System.IO.Path.GetFileName(file.TrimEnd('\\'))), Who.Glyph, () => Who.Tell(app, file), file) : Do(L.T("What is using a file…"), Who.Glyph, () => Who.Pick(app)); // whether it exists is asked later, on another thread: its drive may be asleep
            case "limit": return Limit(app, rest) is { } l ? Do(l.Title, Wellbeing.Glyph, l.Set) : null;
            case "dark": case "light": return rest.Length > 0 || Theme.SystemIsDark() == (word == "dark") ? null : Do(L.T(word == "dark" ? "Switch Windows to dark" : "Switch Windows to light"), "\uE793", Actions.ToggleDark);
            case "extend": case "duplicate": case "main only": case "second only": { var how = Projection.First(x => x.Word == word); return rest.Length > 0 ? null : Do(Called(how.Name), "\uEBC6", () => Project(how.Switch)); }
            case "now": return !Actions.On(app.Settings, "now") ? null : rest.Length > 0 ? Do(L.T("In the top bar: {0}", rest), NowLine.Glyph, () => NowLine.Set(rest)) : NowLine.Text.Length > 0 ? Do(L.T("Tick off: {0}", NowLine.Text), NowLine.Glyph, NowLine.Done) : null;
            case "next": return !app.Settings.WhereWas || rest.Length == 0 ? null : Do(L.T("Show when I'm back: {0}", rest), WhereWas.Glyph, () => { WhereWas.Set(rest); Osd.Message(WhereWas.Glyph, L.T("Pier shows it when you come back"), null); });
            case "todo": return !Actions.On(app.Settings, "todo") || rest.Length == 0 ? null : Do(L.T("To do: {0}", rest), Todo.Glyph, () => Todo.Add(rest));
            case "mute": return rest.Length > 0 ? null : Do(L.T("Mute"), "\uE74F", () => Actions.Run("mute"));
            case "volume": case "vol": return percent == null || !app.Status.Audio.Available ? null : Do(L.T("Volume: {0}%", percent), "\uE995", () => { var a = app.Status.Audio; if (a.Muted && percent > 0) a.Muted = false; a.Level = percent.Value / 100.0; });
            case "brightness" when percent != null && app.MonitorInUse() is { } d: return Do(L.T("Brightness: {0}%", percent), "\uE706", async () => { if (await Monitors.Set(d, percent.Value / 100.0)) Osd.Level("\uE706", percent.Value / 100.0); else App.NoAnswer(d); }, d.Name);
            case "brightness": return percent == null || Brightness.Get() == null ? null : Do(L.T("Brightness: {0}%", percent), "\uE706", () => Brightness.Set(percent.Value / 100.0));
            default: return Reminder(rest, DateTime.Now) is not { } r ? null : Do(L.T("Remind me: {0}", r.Text), "\uEA8F", () => { if (Notes.Add(r.At.Date, r.Text, r.At.ToString("HH:mm", CultureInfo.InvariantCulture))) Osd.Message("\uEA8F", L.T("Reminder set for {0}", When(r.At)), null); }, When(r.At));
        }
    }
    /// <summary>"chrome 45", "chrome 2 h" or "chrome off".</summary>
    private static (string Title, Action Set)? Limit(App app, string rest)
    {
        var m = Regex.Match(rest, @"^(.+?)\s+(?:(\d{1,4})\s*(m|min|mins|minutes?|h|hours?)?|(off))$", RegexOptions.IgnoreCase); if (!m.Success) return null; string name = m.Groups[1].Value; bool off = m.Groups[4].Success; var r = app.Well.Rules;
        int minutes = off ? 0 : Whole(m.Groups[2].Value) * (m.Groups[3].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 60 : 1); if (minutes > 1440) return null;
        var a = Catalog.Apps.Concat(app.Tracker.Windows.Select(w => w.App)).Where(x => x.IsProgram && Wellbeing.CanHold(x) && (!off || r.Limits.ContainsKey(x.Id))).Select(x => (App: x, Score: Score(x.Name, name))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).FirstOrDefault().App; if (a == null) return null;
        if (off) return (L.T("Remove the limit for {0}", a.Name), () => { r.Limits.Remove(a.Id); app.Well.Edited(); });
        if (!r.Record) return (L.T("Limits need Screen time, which is off."), () => { app.ShowSettings(); app.OpenSettings("Screen time"); }); // recording is never turned on by the way
        return (L.T("Limit {0} to {1} a day", a.Name).Replace("{1}", Wellbeing.Text(minutes * 60)), () => { r.Limits[a.Id] = minutes; app.Well.Edited(); });
    }
    internal static string When(DateTime t) => t.Date == DateTime.Today ? t.ToString("t") : t.ToString("ddd") + " " + t.ToString("t");
    /// <summary>"14:30 text", "2 pm text" or "in 20 min text". A time that has passed today means tomorrow.</summary>
    internal static (DateTime At, string Text)? Reminder(string s, DateTime now)
    {
        string text; DateTime at; var m = Regex.Match(s, @"^in\s+(\d{1,3})\s*(m|min|mins|minutes?|h|hours?)\s+(.+)$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            at = now.AddMinutes(Whole(m.Groups[1].Value) * (m.Groups[2].Value.StartsWith("h", StringComparison.OrdinalIgnoreCase) ? 60 : 1)); if (at.Second > 0) at = at.AddMinutes(1); at = at.Date.AddHours(at.Hour).AddMinutes(at.Minute); text = m.Groups[3].Value; // reminders come on the full minute
        }
        else
        {
            m = Regex.Match(s, @"^(\d{1,2}(?:[:.]\d{2})?(?:\s*[ap]m)?)\s+(.+)$", RegexOptions.IgnoreCase); if (!m.Success || Notes.ReadTime(m.Groups[1].Value) is not { Length: 5 } time) return null;
            at = now.Date + TimeSpan.ParseExact(time, @"hh\:mm", CultureInfo.InvariantCulture); if (at <= now) at = at.AddDays(1); text = m.Groups[2].Value;
        }
        text = text.Trim(); return text.Length == 0 ? null : (at, text.Length > 200 ? text[..200] : text);
    }

    /// <summary>How well a name fits what was typed; 0 is no match. "vsc" finds Visual Studio Code, and one typo is forgiven.</summary>
    public static int Score(string name, string q)
    {
        const StringComparison C = StringComparison.CurrentCultureIgnoreCase; if (q.Length == 0 || name.Length == 0) return 0;
        if (name.Equals(q, C)) return 110; if (name.StartsWith(q, C)) return 100;
        var words = name.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, C))) return 85;
        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q, C)) return 75;
        if (name.Contains(q, C)) return 60;
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (parts.Length > 1 && parts.All(p => name.Contains(p, C))) return 55;
        return q.Length >= 4 && words.Any(w => w.Length >= q.Length - 1 && OneTypo(w[..Math.Min(w.Length, q.Length)], q) | (w.Length > q.Length && OneTypo(w[..(q.Length + 1)], q)) | OneTypo(w[..Math.Min(w.Length, q.Length - 1)], q)) ? 30 : 0;
    }
    /// <summary>True if one wrong, missing, extra or swapped letter separates two words.</summary>
    private static bool OneTypo(string a, string b)
    {
        a = a.ToLower(CultureInfo.CurrentCulture); b = b.ToLower(CultureInfo.CurrentCulture); int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++; if (i == 0) return false; // the first letter must be right
        string x = a[i..], y = b[i..]; if (x.Length == 0 || y.Length == 0) return x.Length + y.Length <= 1;
        return x[1..] == y[1..] || x[1..] == y || x == y[1..] || x.Length > 1 && y.Length > 1 && x[0] == y[1] && x[1] == y[0] && x[2..] == y[2..];
    }

    private static readonly (string Title, string Page, string Words)[] Pages =
    {
        ("Display", "display", "screen resolution scale hdr monitor brightness"), ("Night light", "nightlight", "blue warm"), ("Sound", "sound", "audio volume speaker microphone"), ("Notifications", "notifications", "alerts banner"), ("Focus", "quiethours", "disturb"),
        ("Power and battery", "powersleep", "sleep energy saver"), ("Storage", "storagesense", "disk space cleanup"), ("Multitasking", "multitasking", "snap desktops"), ("Clipboard", "clipboard", "copy paste history"), ("About this PC", "about", "version name specs ram processor"),
        ("Bluetooth", "bluetooth", "headphones pair device"), ("Printers and scanners", "printers", "print"), ("Mouse", "mousetouchpad", "pointer scroll"), ("Touchpad", "devices-touchpad", "gestures"), ("Keyboard settings", "keyboard", "keys repeat"),
        ("Network and internet", "network-status", "connection ip"), ("Wi-Fi networks", "network-wifi", "wireless wifi"), ("VPN", "network-vpn", "vpn"), ("Mobile hotspot", "network-mobilehotspot", "tether"), ("Airplane mode", "network-airplanemode", "flight"),
        ("Background", "personalization-background", "wallpaper desktop picture"), ("Colours", "colors", "colors accent dark light"), ("Lock screen", "lockscreen", "screensaver"), ("Taskbar", "taskbar", "tray"), ("Fonts", "fonts", "typeface"),
        ("Installed apps", "appsfeatures", "uninstall remove program"), ("Default apps", "defaultapps", "browser open with"), ("Startup apps", "startupapps", "boot autostart"), ("Accounts", "yourinfo", "user profile"), ("Sign-in options", "signinoptions", "password pin fingerprint hello face"),
        ("Date and time", "dateandtime", "clock timezone"), ("Language and region", "regionlanguage", "input locale"), ("Accessibility", "easeofaccess", "narrator magnifier contrast"), ("Privacy and security", "privacy", "permissions"), ("Microphone access", "privacy-microphone", "mic permission"), ("Camera access", "privacy-webcam", "webcam permission"), ("Windows Update", "windowsupdate", "patch"), ("Troubleshoot", "troubleshoot", "fix problem")
    };
}

/// <summary>Names of files in the user's own folders. Built when a search starts, kept in memory only, gone when Launchpad closes.</summary>
internal sealed class FileNames
{
    public static readonly string Recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
    private const int Most = 40000; private readonly List<string> _recent = new(); private readonly List<(string Folder, string Name)> _all = new(); internal int Count => _all.Count; // files in one folder share its text

    public static FileNames Read(CancellationToken stop)
    {
        var f = new FileNames(); var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        try { f._recent.AddRange(new DirectoryInfo(Recent).EnumerateFiles("*.lnk").OrderByDescending(x => x.LastWriteTimeUtc).Take(150).Select(x => x.FullName)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), System.IO.Path.Combine(home, "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) }.Distinct().Where(Directory.Exists))
            try
            {
                string folder = ""; foreach (var p in new FileSystemEnumerable<(string, string)>(root, (ref FileSystemEntry e) => { if (!e.Directory.SequenceEqual(folder)) folder = e.Directory.ToString(); return (folder, e.FileName.ToString()); }, options) { ShouldRecursePredicate = (ref FileSystemEntry e) => !e.FileName.StartsWith(".") && !e.FileName.SequenceEqual("node_modules") && !e.FileName.SequenceEqual("__pycache__") })
                { if (stop.IsCancellationRequested || f._all.Count >= Most) return f; f._all.Add(p); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return f;
    }

    public List<string> Find(string q, int max)
    {
        var parts = q.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (parts.Length == 0) return new();
        bool Fits(ReadOnlySpan<char> n) { foreach (var p in parts) if (!n.Contains(p, StringComparison.CurrentCultureIgnoreCase)) return false; return true; }
        var recent = _recent.Where(r => Fits(System.IO.Path.GetFileName(r.AsSpan()))).Take(3).ToList(); var names = recent.Select(r => System.IO.Path.GetFileName(r)[..^4]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return recent.Concat(_all.Where(p => Fits(p.Name) && !names.Contains(p.Name)).OrderByDescending(p => p.Name.StartsWith(parts[0], StringComparison.CurrentCultureIgnoreCase)).ThenBy(p => p.Folder.Length + p.Name.Length).Take(max).Select(p => System.IO.Path.Join(p.Folder, p.Name))).Take(max).ToList();
    }
}

/// <summary>Sums, percentages and unit conversions: "12*(3+4)", "15% of 240", "5 km to miles".</summary>
internal static class Calculator
{
    private static readonly Dictionary<string, (string Kind, double Factor)> Units = Table();
    private static Dictionary<string, (string, double)> Table()
    {
        var t = new Dictionary<string, (string, double)>(StringComparer.OrdinalIgnoreCase); void Add(string kind, double f, string names) { foreach (var n in names.Split(' ')) t[n] = (kind, f); }
        Add("m", 1, "m metre metres meter meters"); Add("m", 1000, "km kilometre kilometres kilometer kilometers"); Add("m", 0.01, "cm centimetres centimeters"); Add("m", 0.001, "mm"); Add("m", 1609.344, "mi mile miles"); Add("m", 0.9144, "yd yard yards"); Add("m", 0.3048, "ft foot feet"); Add("m", 0.0254, "in inch inches");
        Add("kg", 1, "kg kilo kilos kilogram kilograms"); Add("kg", 0.001, "g gram grams"); Add("kg", 1e-6, "mg"); Add("kg", 1000, "t tonne tonnes"); Add("kg", 0.45359237, "lb lbs pound pounds"); Add("kg", 0.028349523125, "oz ounce ounces");
        Add("l", 1, "l litre litres liter liters"); Add("l", 0.001, "ml"); Add("l", 3.785411784, "gal gallon gallons"); Add("l", 0.2365882365, "cup cups");
        Add("s", 1, "s sec second seconds"); Add("s", 60, "min minute minutes"); Add("s", 3600, "h hr hour hours"); Add("s", 86400, "day days"); Add("s", 604800, "week weeks");
        Add("b", 1, "b byte bytes"); Add("b", 1e3, "kb"); Add("b", 1e6, "mb"); Add("b", 1e9, "gb"); Add("b", 1e12, "tb"); Add("b", 1024, "kib"); Add("b", 1048576, "mib"); Add("b", 1073741824, "gib"); Add("b", 1099511627776, "tib");
        Add("v", 1, "kmh km/h kph"); Add("v", 1.609344, "mph"); Add("v", 3.6, "m/s"); Add("temp", 0, "c celsius °c"); Add("temp", 1, "f fahrenheit °f"); Add("temp", 2, "k kelvin"); return t;
    }

    public static string? Answer(string q)
    {
        if (q.Length is < 2 or > 200) return null; bool comma = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ","; string s = comma ? q.Replace(',', '.') : q.Replace(",", "");
        var m = Regex.Match(s, @"^\s*(.+?)\s*([a-z°/]+)\s+(?:to|in|as|=)\s+([a-z°/]+)\s*$", RegexOptions.IgnoreCase);
        if (m.Success && Units.TryGetValue(m.Groups[2].Value, out var a) && Units.TryGetValue(m.Groups[3].Value, out var b) && a.Kind == b.Kind && Evaluate(m.Groups[1].Value) is double v)
        {
            double r = a.Kind != "temp" ? v * a.Factor / b.Factor : FromKelvin(b.Factor, a.Factor switch { 0 => v + 273.15, 1 => (v - 32) * 5 / 9 + 273.15, _ => v }); return Text(r, a.Kind == "temp" ? 2 : 6) + " " + m.Groups[3].Value;
        }
        if (!Regex.IsMatch(s, @"[-+*/^%×÷(]") || Regex.IsMatch(s, @"^\s*-?[\d.]+\s*$") || !s.Any(char.IsDigit)) return null;
        return Evaluate(s) is double x ? Text(x, 10) : null;
    }
    private static double FromKelvin(double kind, double k) => kind switch { 0 => k - 273.15, 1 => (k - 273.15) * 9 / 5 + 32, _ => k };
    private static string Text(double v, int digits) { v = v == 0 ? 0 : v; return Math.Abs(v) is >= 1e15 or (< 1e-6 and > 0) ? v.ToString("G10", CultureInfo.CurrentCulture) : Math.Round(v, digits).ToString("0." + new string('#', digits), CultureInfo.CurrentCulture); }

    private static double? Evaluate(string s)
    {
        s = Regex.Replace(s, @"%\s*of\b", "/100*", RegexOptions.IgnoreCase).Replace('×', '*').Replace('÷', '/').Replace(" ", ""); int i = 0; bool bad = false, percent = false;
        double Sum()
        {
            double v = Product(); percent = false;
            while (!bad && i < s.Length && s[i] is '+' or '-' && i < s.Length) { char c = s[i++]; double r = Product(); if (percent) r *= v; percent = false; v = c == '+' ? v + r : v - r; } // 200 + 10% is 220
            return v;
        }
        double Product() { double v = Sign(); while (!bad && i < s.Length && s[i] is '*' or '/' && i < s.Length) { char c = s[i++]; double r = Sign(); percent = false; v = c == '*' ? v * r : v / r; } return v; }
        double Sign() { if (i < s.Length && s[i] == '-') { i++; return -Sign(); } if (i < s.Length && s[i] == '+') { i++; return Sign(); } double v = Value(); if (i < s.Length && s[i] == '^') { i++; v = Math.Pow(v, Sign()); } return v; }
        double Value()
        {
            double v; percent = false; if (i >= s.Length) { bad = true; return 0; }
            if (s[i] == '(') { i++; v = Sum(); if (i < s.Length && s[i] == ')') i++; else bad = true; }
            else if (char.IsLetter(s[i]))
            {
                int k = i; while (i < s.Length && char.IsLetter(s[i])) i++; string n = s[k..i].ToLowerInvariant(); if (n == "pi") v = Math.PI; else if (n == "e") v = Math.E;
                else if (i < s.Length && s[i] == '(') { double x = Value(); v = n switch { "sqrt" => Math.Sqrt(x), "sin" => Math.Sin(x * Math.PI / 180), "cos" => Math.Cos(x * Math.PI / 180), "tan" => Math.Tan(x * Math.PI / 180), "ln" => Math.Log(x), "log" => Math.Log10(x), "abs" => Math.Abs(x), "round" => Math.Round(x), _ => double.NaN }; } else { bad = true; return 0; }
            }
            else { int k = i; while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] == '.')) i++; if (!double.TryParse(s.AsSpan(k, i - k), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)) { bad = true; return 0; } }
            while (i < s.Length && s[i] == '%') { i++; v /= 100; percent = true; }
            return v;
        }
        double result = Sum(); return bad || i < s.Length || !double.IsFinite(result) ? null : result;
    }
}
