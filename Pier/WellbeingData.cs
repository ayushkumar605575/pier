using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

// What Screen time and Wellbeing remember and decide. Nothing here touches Windows or the interface, and the time is always handed in, so it can be tried out by itself.
namespace Pier;

/// <summary>One app on one day: the seconds in each hour, when it was in use, and how often it was opened. Window titles are never kept.</summary>
public sealed class AppUse
{
    public string Name { get; set; } = ""; public int Opened { get; set; } public int[] Hours { get; set; } = new int[24];
    /// <summary>From, to, from, to and so on, in seconds since midnight.</summary>
    public List<int> Times { get; set; } = new();
    [JsonIgnore] public int Seconds => Hours.Sum();
    /// <summary>A look elsewhere or a use shorter than this isn't told apart.</summary>
    public const int Brief = 10;
    internal void Stretch(int from, int to)
    {
        if (to <= from) return; int n = Times.Count; if (n > 0 && from >= Times[n - 2] && from - Times[n - 1] <= Brief) { Times[n - 1] = Math.Max(Times[n - 1], to); return; }
        if (n > 0 && Times[n - 1] - Times[n - 2] < Brief) Times.RemoveRange(n - 2, 2); Times.Add(from); Times.Add(to);
    }
    /// <summary>In order and without overlaps, whatever the list held.</summary>
    internal void Tidy(IEnumerable<int> more)
    {
        var all = (Times ?? new()).Chunk(2).Concat(more.Chunk(2)).Where(t => t.Length == 2 && t[0] >= 0 && t[1] > t[0] && t[1] <= 86400).OrderBy(t => t[0]).ToList(); Times = new(); foreach (var t in all) Stretch(t[0], t[1]);
    }
}

public sealed class UseDay
{
    public int Unlocks { get; set; } public Dictionary<string, AppUse> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public int Seconds => Apps.Values.Sum(a => a.Seconds);
    public int Hour(int h) => Apps.Values.Sum(a => a.Hours[h]);
    public AppUse Of(string id, string name) { if (!Apps.TryGetValue(id, out var a)) Apps[id] = a = new(); if (name.Length > 0) a.Name = name; return a; }

    /// <summary>The ID an app has now, for one from a file.</summary>
    internal static Func<string, string> Now { get; set; } = id => id;
    /// <summary>A file edited by hand may hold anything.</summary>
    internal UseDay Clean()
    {
        var apps = new Dictionary<string, AppUse>(StringComparer.OrdinalIgnoreCase); Unlocks = Math.Max(0, Unlocks);
        foreach (var (id, a) in Apps ?? new()) if (a?.Hours is { Length: 24 }) { a.Name ??= ""; a.Opened = Math.Max(0, a.Opened); for (int i = 0; i < 24; i++) a.Hours[i] = Math.Clamp(a.Hours[i], 0, 3600); a.Tidy(Array.Empty<int>()); if (!apps.TryAdd(Now(id), a)) Add(apps[Now(id)], a); }
        Apps = apps; return this;
    }
    internal void Join(UseDay other)
    {
        Unlocks += other.Unlocks; foreach (var (id, a) in other.Apps) Add(Of(id, a.Name), a);
    }
    private static void Add(AppUse mine, AppUse a) { mine.Opened += a.Opened; for (int i = 0; i < 24; i++) mine.Hours[i] = Math.Min(3600, mine.Hours[i] + a.Hours[i]); mine.Tidy(a.Times); }
}

/// <summary>Which apps usually come next. Worked out from the days of Screen time each time it is asked; nothing of it is kept.</summary>
internal static class Habits
{
    public const int Days = 14; private const int Seldom = 3, Soon = 120; // on fewer days it is no habit; seconds until another app counts as the next one
    /// <param name="now">The app in front, or null.</param>
    public static List<string> Next(IEnumerable<UseDay> days, string? now, int hour, Func<string, bool> fits, int most)
    {
        var after = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase); var usual = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase); int all = 0, had = 0;
        void Count(Dictionary<string, HashSet<int>> d, string id) { if (!d.TryGetValue(id, out var n)) d[id] = n = new(); n.Add(all); }
        foreach (var day in days)
        {
            if (day.Apps.Count == 0) continue; all++;
            foreach (var (id, a) in day.Apps) if (a.Hours[hour] + a.Hours[(hour + 23) % 24] + a.Hours[(hour + 1) % 24] >= 60) Count(usual, id);
            if (now == null || !day.Apps.ContainsKey(now)) continue; had++;
            var row = day.Apps.SelectMany(a => a.Value.Times.Chunk(2).Select(t => (a.Key, From: t[0], To: t[1]))).OrderBy(t => t.From).ToList();
            for (int i = 0; i + 1 < row.Count; i++) if (row[i].Key.Equals(now, StringComparison.OrdinalIgnoreCase) && row[i + 1].From - row[i].To <= Soon && !row[i + 1].Key.Equals(now, StringComparison.OrdinalIgnoreCase)) Count(after, row[i + 1].Key);
        }
        double Part(Dictionary<string, HashSet<int>> d, string id, int of) => d.TryGetValue(id, out var n) && n.Count >= Seldom ? (double)n.Count / of : 0;
        return after.Keys.Union(usual.Keys, StringComparer.OrdinalIgnoreCase).Where(id => !id.Equals(now, StringComparison.OrdinalIgnoreCase) && fits(id)).Select(id => (id, Score: 2 * Part(after, id, had) + Part(usual, id, all))).Where(x => x.Score > 0).OrderByDescending(x => x.Score).Take(most).Select(x => x.id).ToList();
    }
}

/// <summary>The days, one small file each, in the folder "usage" of the settings folder. Only today is held in memory.</summary>
internal sealed class UseBook
{
    public const int Keep = 90;
    private readonly string _dir; private bool _dirty, _unread; private double _rest;
    public DateTime Date { get; private set; } public UseDay Today { get; private set; } = new();
    /// <summary>Off for made-up pictures: nothing is then written.</summary>
    public bool Writes { get; set; } = true;

    public UseBook(string dir, DateTime now) { _dir = dir; Open(now.Date); }
    private string FileOf(DateTime d) => Path.Combine(_dir, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
    private static DateTime? DayOf(string file) => DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private IEnumerable<string> Files() { try { return Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*.json").Where(f => DayOf(f) != null).ToList() : Enumerable.Empty<string>(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Enumerable.Empty<string>(); } }

    /// <summary>Null if the file is there but can't be read just now.</summary>
    private UseDay? Load(DateTime d)
    {
        string f = FileOf(d);
        try { return File.Exists(f) ? (JsonSerializer.Deserialize<UseDay>(File.ReadAllText(f)) ?? new()).Clean() : new(); }
        catch (JsonException) { try { File.Copy(f, f + ".bad", true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    private void Open(DateTime day)
    {
        Save(); Date = day; var read = Load(day); _unread = read == null; Today = read ?? new(); _dirty = false;
        var files = Files().ToList(); if (!files.Any(f => DayOf(f) is { } d && d < day && d >= day.AddDays(-Keep))) return; // nothing from the last weeks: the clock may be wrong, and the history must not go for that
        foreach (var f in files) if (DayOf(f) < day.AddDays(-Keep)) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>Starts a new day if it is one. True if so.</summary>
    public bool Turn(DateTime now) { if (now.Date == Date) return false; Open(now.Date); return true; }
    public UseDay Read(DateTime day) => day.Date == Date ? Today : Load(day.Date) ?? new();

    public void Add(string id, string name, DateTime from, DateTime to)
    {
        while (from < to)
        {
            var next = from.Date.AddHours(from.Hour + 1); var end = next < to ? next : to; Turn(from); var a = Today.Of(id, name);
            double s = (end - from).TotalSeconds + _rest; int whole = (int)Math.Floor(s); _rest = s - whole; // parts of a second are kept for the next time
            a.Hours[from.Hour] = Math.Min(3600, a.Hours[from.Hour] + whole); a.Stretch((int)from.TimeOfDay.TotalSeconds, (int)(end - from.Date).TotalSeconds); _dirty = true; from = end;
        }
    }
    public void Opened(string id, string name) { Today.Of(id, name).Opened++; _dirty = true; }
    public void Unlocked() { Today.Unlocks++; _dirty = true; }

    public void Save()
    {
        if (!_dirty || !Writes) return;
        if (_unread) { if (Load(Date) is not { } old) return; Today.Join(old); _unread = false; } // it could not be read at first: never write over what it holds
        try { Directory.CreateDirectory(_dir); File.WriteAllText(FileOf(Date) + ".tmp", JsonSerializer.Serialize(Today)); File.Move(FileOf(Date) + ".tmp", FileOf(Date), true); _dirty = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>Deletes every day. False if some file could not be deleted.</summary>
    public bool Clear()
    {
        Today = new(); _dirty = _unread = false; bool all = true; if (!Writes) return true;
        foreach (var f in Files()) foreach (var x in new[] { f, f + ".bad", f + ".tmp" }) try { File.Delete(x); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = false; }
        return all;
    }

    /// <summary>Everything as a table that spreadsheet programs open.</summary>
    public string Table()
    {
        static string Cell(string s) { if (s.Length > 0 && "=+-@\t\r".Contains(s[0])) s = "'" + s; return "\"" + s.Replace("\"", "\"\"") + "\""; } // a name must never be taken for a formula
        var t = new StringBuilder("Date,App,Minutes,Opened\r\n"); var days = Files().Select(f => DayOf(f)!.Value).Append(Date).Distinct().OrderBy(d => d);
        foreach (var d in days) foreach (var a in Read(d).Apps.Values.OrderByDescending(a => a.Seconds)) t.Append(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',').Append(Cell(a.Name)).Append(',').Append((a.Seconds / 60.0).ToString("0.0", CultureInfo.InvariantCulture)).Append(',').Append(a.Opened).Append("\r\n");
        return t.ToString();
    }
}

/// <summary>Some days of the week, from one time to another. A time past midnight belongs to the day it began.</summary>
public sealed class Schedule
{
    public bool On { get; set; } public List<int> Days { get; set; } = new() { 0, 1, 2, 3, 4, 5, 6 }; public string From { get; set; } = "22:30"; public string To { get; set; } = "07:00";
    public static TimeSpan? Time(string? s) => TimeSpan.TryParseExact(s, @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? t : null;

    private (DateTime From, DateTime To)? Of(DateTime day)
    {
        if (!On || !Days.Contains((int)day.DayOfWeek) || Time(From) is not { } a || Time(To) is not { } b || a == b) return null; return (day + a, (b > a ? day : day.AddDays(1)) + b);
    }
    /// <summary>When it ends, if it is on at this moment.</summary>
    public DateTime? Until(DateTime now) { DateTime? end = null; foreach (int back in new[] { 1, 0 }) if (Of(now.Date.AddDays(-back)) is { } x && x.From <= now && now < x.To) end = x.To; return end; }
    public DateTime? Next(DateTime now) { for (int i = 0; i < 8; i++) if (Of(now.Date.AddDays(i)) is { } x && x.From > now) return x.From; return null; }
    internal void Clean(string from, string to) { Days = (Days ?? new()).Where(d => d is >= 0 and < 7).Distinct().ToList(); if (Time(From) == null) From = from; if (Time(To) == null) To = to; }
}

/// <summary>Limits, focus, breaks and bedtime, in wellbeing.json. They are kept apart from the settings, so that changing the profile doesn't lift them.</summary>
public sealed class WellRules
{
    public bool Record { get; set; }
    public Dictionary<string, int> Limits { get; set; } = new(StringComparer.OrdinalIgnoreCase); // app -> minutes a day; 0: not at all
    public int DayLimit { get; set; }                                // minutes for all apps together; 0: none
    public List<string> Always { get; set; } = new();                // not held back by the limit for the whole day
    public List<string> FocusApps { get; set; } = new();             // held back during focus
    public Schedule FocusTimes { get; set; } = new() { Days = new() { 1, 2, 3, 4, 5 }, From = "09:00", To = "17:00" };
    public List<string> Slow { get; set; } = new();                  // a short wait before these open
    public bool EyeBreaks { get; set; } public int EyeEvery { get; set; } = 20;    // minutes of use
    public bool MoveBreaks { get; set; } public int MoveEvery { get; set; } = 60;
    public Schedule Bedtime { get; set; } = new(); public int BedRemind { get; set; } = 15; public bool BedDark { get; set; } = true; public bool BedGrey { get; set; } = true;
    public string ExtraDay { get; set; } = ""; public Dictionary<string, int> Extra { get; set; } = new(StringComparer.OrdinalIgnoreCase); // seconds added for one day; "*": to the whole day

    [JsonIgnore] public bool Writes { get; set; } = true;
    [JsonIgnore] public string File { get; set; } = "";

    public static WellRules Load(string file)
    {
        WellRules? r = null; bool read = true;
        try { if (System.IO.File.Exists(file)) r = JsonSerializer.Deserialize<WellRules>(Settings.ReadAll(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { read = false; } // it may be all right: never write over it
        catch (JsonException) { try { System.IO.File.Copy(file, file + ".bad", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } }
        r ??= new(); r.Clean(); r.File = file; r.Writes = read; return r;
    }
    internal void Clean()
    {
        // changed in place where possible: an open page of Settings holds them
        static Dictionary<string, int> Whole(Dictionary<string, int>? d, int most) { var n = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); foreach (var (k, v) in (d ?? new()).OrderBy(x => UseDay.Now(x.Key) != x.Key)) n[UseDay.Now(k)] = Math.Clamp(v, 0, most); if (d?.Comparer != StringComparer.OrdinalIgnoreCase) return n; d.Clear(); foreach (var (k, v) in n) d[k] = v; return d; } // the old ID comes last and wins: that limit was the one that worked
        static List<string> Names(List<string>? l) { l ??= new(); var n = l.Where(x => !string.IsNullOrWhiteSpace(x)).Select(UseDay.Now).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); l.Clear(); l.AddRange(n); return l; }
        Limits = Whole(Limits, 1440); Extra = Whole(Extra, 2 * 86400); ExtraDay ??= ""; DayLimit = Math.Clamp(DayLimit, 0, 1440); Always = Names(Always); FocusApps = Names(FocusApps); Slow = Names(Slow);
        EyeEvery = Math.Clamp(EyeEvery, 5, 120); MoveEvery = Math.Clamp(MoveEvery, 15, 240); BedRemind = Math.Clamp(BedRemind, 0, 120); (FocusTimes ??= new()).Clean("09:00", "17:00"); (Bedtime ??= new()).Clean("22:30", "07:00");
    }
    public void Save()
    {
        if (!Writes) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(File)!); System.IO.File.WriteAllText(File + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); System.IO.File.Move(File + ".tmp", File, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private int More(string key, DateTime now) => ExtraDay == Day(now) ? Extra.GetValueOrDefault(key) : 0;
    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    /// <summary>Seconds left for an app, and whether it is the whole day that is limited. Null: no limit.</summary>
    public (double Left, bool Whole)? Left(string id, double used, double all, DateTime now)
    {
        (double, bool)? own = Limits.TryGetValue(id, out int m) ? (m * 60 + More(id, now) - used, false) : null; if (DayLimit == 0 || Always.Contains(id, StringComparer.OrdinalIgnoreCase)) return own;
        double day = DayLimit * 60 + More("*", now) - all; return own is { } o && o.Item1 <= day ? own : (day, true);
    }
    /// <summary>Lets an app, or with "*" the whole day, go on for so many seconds from now.</summary>
    public void Allow(string key, double used, int seconds, DateTime now)
    {
        if (ExtraDay != Day(now)) { ExtraDay = Day(now); Extra.Clear(); } int limit = (key == "*" ? DayLimit : Limits.GetValueOrDefault(key)) * 60; Extra[key] = (int)Math.Ceiling(Math.Max(0, used + seconds - limit)); Save();
    }
}

/// <summary>
/// Decides which time counts. It is told about the app in use whenever that changes, and once a minute. Time without any key or mouse is first kept back:
/// if somebody comes back within five minutes they were reading, and it counts; otherwise it doesn't.
/// </summary>
internal sealed class Meter
{
    public const double Away = 300, Sure = 60, Gap = 150;
    private DateTime _since, _seen, _left; private string? _id; private string _name = ""; private double _idle;
    public bool IsAway { get; private set; } = true;
    /// <summary>App, name, from, to.</summary>
    public Action<string, string, DateTime, DateTime>? Booked;
    /// <summary>Somebody is back after five minutes or more.</summary>
    public Action? Rested;

    public double Pending(DateTime now, string? id) => IsAway || _id == null || id != null && !_id.Equals(id, StringComparison.OrdinalIgnoreCase) || now <= _since ? 0 : (now - _since).TotalSeconds;

    /// <summary>The app in use (null: none), the seconds since the last key or mouse movement, and whether something plays that is watched without them.</summary>
    public void Tick(DateTime now, string? id, string name, double idle, bool busy)
    {
        if (busy) idle = 0;
        if (Slept(now)) Leave(now, idle, true);
        _seen = now; _idle = idle;
        if (idle >= Away) { if (!IsAway) Leave(now, idle); (_id, _name) = (id, name); return; }
        if (IsAway) { IsAway = false; _since = now; (_id, _name) = (id, name); if (_left == default || (now - _left).TotalSeconds >= Away || now < _left) Rested?.Invoke(); return; }
        if (id != _id) { Book(now); (_id, _name) = (id, name); } else if (idle < Sure) Book(now);
    }
    /// <summary>Locked, asleep or closing.</summary>
    public void Stop(DateTime now, double idle) { if (!IsAway) Leave(now, idle >= Sure ? idle : 0, Slept(now)); }
    /// <summary>The PC slept, or its clock was changed: what came after the last look can't count.</summary>
    private bool Slept(DateTime now) => !IsAway && (now < _seen || (now - _seen).TotalSeconds > Gap);
    private void Leave(DateTime now, double idle, bool slept) { if (slept) Leave(_seen, Math.Max(0, now < _seen ? 0 : idle - (now - _seen).TotalSeconds)); else Leave(now, idle); }
    private void Leave(DateTime now, double idle) { Book(now.AddSeconds(-idle)); IsAway = true; _left = now.AddSeconds(-idle); }
    private void Book(DateTime to) { if (to <= _since) return; if (_id != null) Booked?.Invoke(_id, _name, _since, to); _since = to; }
}
