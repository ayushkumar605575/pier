using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Pier;

/// <summary>One appointment, in the time of this PC.</summary>
internal sealed record Meeting(string Title, DateTime Start, DateTime End, bool AllDay, string Place, string Link)
{
    /// <summary>Where "Join" leads, such as "teams.microsoft.com". The user sees it before clicking, because the file may come from someone else.</summary>
    public string Host => Uri.TryCreate(Link, UriKind.Absolute, out var u) ? u.Host : "";
}

/// <summary>
/// Reads calendar files (iCalendar, .ics), without files, Windows or the interface, so that it can be tested on its own. It knows repeating appointments (daily, weekly, monthly, yearly, with
/// exceptions and moved ones) and time zones by their Windows or Internet name; for any other the rules in the file itself count.
/// </summary>
internal sealed class Ics
{
    private const int Most = 20000, Turns = 20000;
    private sealed class Entry { public string Uid = "", Title = "", Place = "", Link = ""; public DateTime Start; public Zone At = Zone.Here; public TimeSpan Long; public bool AllDay, Off; public Rule? Rule; public readonly HashSet<DateTime> Not = new(); public readonly List<DateTime> Also = new(); public DateTime? Instead; /* UTC: replaces this one of a series */ }
    internal sealed class Rule { public string Every = ""; public int Step = 1, Count; public DateTime? Until; public bool UntilUtc; public List<(int N, DayOfWeek Day)> Days = new(); public List<int> MonthDays = new(), Months = new(), Places = new(); public DayOfWeek Week = DayOfWeek.Monday; }
    private sealed record Line(string Name, Dictionary<string, string> With, string Value);
    private readonly List<Entry> _all = new();
    public int Count => _all.Count(e => !e.Off && e.Instead == null);

    // ---- reading -------------------------------------------------------------------------------------------

    /// <summary>Null if this isn't a calendar.</summary>
    public static Ics? Read(string text)
    {
        var lines = Unfold(text); if (!lines.Take(20).Any(l => l.Trim('\uFEFF', ' ').Equals("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))) return null;
        var cal = new Ics(); var zones = Zones(lines); List<Line>? now = null; int inside = 0;
        foreach (var raw in lines)
        {
            if (Split(raw) is not { } l) continue;
            if (l.Name == "BEGIN") { if (l.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) { now = new(); inside = 0; } else if (now != null) inside++; continue; }
            if (l.Name == "END") { if (!l.Value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) { if (now != null && inside > 0) inside--; continue; } if (now != null && Make(now, zones) is { } e && cal._all.Count < Most) cal._all.Add(e); now = null; continue; }
            if (now != null && inside == 0) now.Add(l); // what an alarm inside it says isn't about the appointment
        }
        return cal;
    }
    private static List<string> Unfold(string text)
    {
        var all = new List<string>(); var part = new StringBuilder(); // long lines are broken, and go on with a space
        foreach (var l in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')) if (l.Length > 0 && l[0] is ' ' or '\t') part.Append(l, 1, l.Length - 1); else { if (part.Length > 0) all.Add(part.ToString()); part.Clear().Append(l); }
        if (part.Length > 0) all.Add(part.ToString()); return all;
    }
    private static Line? Split(string s)
    {
        int end = -1; bool quoted = false; var cuts = new List<int>(); for (int i = 0; i < s.Length; i++) { if (s[i] == '"') quoted = !quoted; else if (!quoted && s[i] == ';') cuts.Add(i); else if (!quoted && s[i] == ':') { end = i; break; } }
        if (end <= 0) return null; cuts.Add(end); var with = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < cuts.Count; i++) { string p = s[(cuts[i] + 1)..cuts[i + 1]]; int eq = p.IndexOf('='); if (eq > 0) with[p[..eq]] = p[(eq + 1)..].Trim('"'); }
        return new Line(s[..cuts[0]].Trim('\uFEFF', ' ').ToUpperInvariant(), with, s[(end + 1)..].Trim());
    }
    private static string Words(string s) { var b = new StringBuilder(); for (int i = 0; i < s.Length; i++) if (s[i] == '\\' && i + 1 < s.Length) { i++; b.Append(s[i] is 'n' or 'N' ? '\n' : s[i]); } else b.Append(s[i]); return b.ToString(); }
    private static string OneLine(string s, int most) { s = string.Join(' ', Words(s).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); return s.Length > most ? s[..most].TrimEnd() + "…" : s; }

    private static Entry? Make(List<Line> lines, Dictionary<string, Zone> zones)
    {
        var e = new Entry(); Line? Of(string name) => lines.Find(l => l.Name == name);
        if (Of("DTSTART") is not { } start || Time(start, start.Value, zones) is not { } s) return null; (e.Start, e.At, e.AllDay) = s;
        if (Of("DTEND") is { } end && Time(end, end.Value, zones) is { } t) e.Long = e.AllDay ? t.At - e.Start : t.Zone.Utc(t.At) - e.At.Utc(e.Start); else if (Of("DURATION") is { } d) e.Long = Duration(d.Value); else if (e.AllDay) e.Long = TimeSpan.FromDays(1); if (e.Long < TimeSpan.Zero || e.Long > TimeSpan.FromDays(366)) e.Long = TimeSpan.Zero;
        e.Uid = Of("UID")?.Value ?? ""; e.Title = OneLine(Of("SUMMARY")?.Value ?? "", 160); e.Place = OneLine(Of("LOCATION")?.Value ?? "", 120); e.Off = Of("STATUS")?.Value.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true;
        foreach (var name in new[] { "X-MICROSOFT-SKYPETEAMSMEETINGURL", "X-GOOGLE-CONFERENCE", "CONFERENCE", "URL", "LOCATION", "DESCRIPTION" }) foreach (var l in lines.Where(l => l.Name == name)) if (e.Link.Length == 0) e.Link = Link(Words(l.Value));
        if (Of("RRULE") is { } r) e.Rule = Repeat(r.Value); if (Of("RECURRENCE-ID") is { } id && Time(id, id.Value, zones) is { } old) e.Instead = old.Zone.Utc(old.At);
        foreach (var l in lines.Where(l => l.Name is "EXDATE" or "RDATE")) foreach (var v in l.Value.Split(',')) if (Time(l, v.Split('/')[0], zones) is { } x) { if (l.Name == "RDATE") e.Also.Add(x.Zone.Utc(x.At)); else { e.Not.Add(x.Zone.Utc(x.At)); if (x.AllDay) e.Not.Add(e.At.Utc(x.At + e.Start.TimeOfDay)); } }
        return e;
    }
    private static (DateTime At, Zone Zone, bool AllDay)? Time(Line l, string v, Dictionary<string, Zone> zones)
    {
        v = v.Trim(); bool day = v.Length == 8, utc = v.EndsWith('Z'); if (!DateTime.TryParseExact(v.TrimEnd('Z'), day ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) || t.Year is < 1900 or > 2200) return null;
        return (t, day ? Zone.Here : utc ? Zone.Universal : l.With.TryGetValue("TZID", out var id) ? zones.GetValueOrDefault(id) ?? Zone.Named(id) ?? Zone.Here : Zone.Here, day);
    }
    private static readonly Regex Spans = new(@"^([+-])?P(?:([0-9]{1,4})W)?(?:([0-9]{1,4})D)?(?:T(?:([0-9]{1,5})H)?(?:([0-9]{1,6})M)?(?:([0-9]{1,7})S)?)?$", RegexOptions.CultureInvariant);
    private static TimeSpan Duration(string s) { var m = Spans.Match(s.Trim()); if (!m.Success || m.Groups[1].Value == "-") return TimeSpan.Zero; int N(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0; return new TimeSpan(N(2) * 7 + N(3), N(4), N(5), N(6)); }

    // ---- links ---------------------------------------------------------------------------------------------

    /// <summary>Only the addresses of services for meetings: any other link in an appointment, which may come from anyone, never becomes a button.</summary>
    private static readonly string[] Services = { "teams.microsoft.com", "teams.live.com", "teams.cloud.microsoft", "zoom.us", "zoom.com", "zoomgov.com", "meet.google.com", "webex.com", "gotomeeting.com", "gotomeet.me", "meet.goto.com", "whereby.com", "meet.jit.si", "8x8.vc", "join.skype.com", "meet.lync.com", "chime.aws", "bluejeans.com", "ringcentral.com", "meet.zoho.com", "meet.zoho.in", "meet.zoho.eu", "app.slack.com" };
    private static readonly Regex Address = new(@"https:/{2}[^\s<>""'\\\]]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static string Link(string text)
    {
        foreach (Match m in Address.Matches(text))
            if (Uri.TryCreate(m.Value.TrimEnd('.', ',', ';', ')', '>'), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0 && u.IsDefaultPort && Services.Any(s => u.Host.Equals(s, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + s, StringComparison.OrdinalIgnoreCase))) return u.AbsoluteUri;
        return "";
    }

    // ---- time zones ----------------------------------------------------------------------------------------

    internal abstract class Zone
    {
        public static readonly Zone Here = new Known(null), Universal = new Known(TimeZoneInfo.Utc);
        public abstract DateTime Utc(DateTime t);
        public static Zone? Named(string id)
        {
            id = id.Trim(); var parts = id.Split('/'); foreach (var x in new[] { id, parts.Length > 2 ? string.Join('/', parts[^2..]) : id }) // some programs write a path of their own before "Europe/Berlin"
                try { return new Known(TimeZoneInfo.FindSystemTimeZoneById(x)); } catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException or ArgumentException) { }
            return null;
        }
        /// <param name="z">Null: the zone of this PC, asked each time, because it can change.</param>
        private sealed class Known(TimeZoneInfo? z) : Zone
        {
            public override DateTime Utc(DateTime t)
            {
                var at = z ?? TimeZoneInfo.Local; t = DateTime.SpecifyKind(t, DateTimeKind.Unspecified); if (at.IsInvalidTime(t)) t = t.AddHours(1); // the hour that is left out in spring
                return DateTime.SpecifyKind(t - (at.IsAmbiguousTime(t) ? at.GetAmbiguousTimeOffsets(t).Max() : at.GetUtcOffset(t)), DateTimeKind.Utc);
            }
        }
        /// <summary>A zone that only the file describes: from which moments on which difference to UTC counts.</summary>
        internal sealed class Own(List<(DateTime From, TimeSpan By, TimeSpan Gap, Rule? Again)> parts) : Zone
        {
            private List<(DateTime From, TimeSpan By)> _all = new(); private int _to;
            public override DateTime Utc(DateTime t)
            {
                if (_to <= t.Year) { _to = t.Year + 5; var end = new DateTime(_to, 1, 1).AddDays(1); _all = parts.SelectMany(p => (p.Again == null ? new[] { p.From } : Repeats(p.From, p.Again, end, Universal)).Select(x => (x + p.Gap, p.By))).OrderBy(x => x.Item1).ToList(); } // worked out once, not for each appointment
                int lo = 0, hi = _all.Count; while (lo < hi) { int m = (lo + hi) / 2; if (_all[m].From <= t) lo = m + 1; else hi = m; } return DateTime.SpecifyKind(t - (lo > 0 ? _all[lo - 1].By : parts[0].By), DateTimeKind.Utc);
            }
        }
    }
    private static Dictionary<string, Zone> Zones(List<string> lines)
    {
        var all = new Dictionary<string, Zone>(); string? id = null; var parts = new List<(DateTime, TimeSpan, TimeSpan, Rule?)>(); DateTime? from = null; TimeSpan? by = null, old = null; Rule? again = null; bool part = false;
        foreach (var raw in lines)
        {
            if (id == null && !raw.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase) || Split(raw) is not { } l) continue; string v = l.Value.ToUpperInvariant();
            if (l.Name == "BEGIN" && v == "VTIMEZONE") { id = ""; parts = new(); }
            else if (l.Name == "BEGIN" && v is "STANDARD" or "DAYLIGHT") { part = true; from = null; by = old = null; again = null; }
            else if (l.Name == "END" && v is "STANDARD" or "DAYLIGHT") { part = false; if (from is { } f && by is { } b) parts.Add((f, b, old < b ? b - old.Value : TimeSpan.Zero /* the hour that is left out in spring still counts by the old time */, again)); }
            else if (l.Name == "END" && v == "VTIMEZONE") { if (id is { Length: > 0 } && (Zone.Named(id) ?? (parts.Count > 0 ? new Zone.Own(parts) : null)) is { } z) all[id] = z; id = null; }
            else if (l.Name == "TZID" && !part) id = l.Value;
            else if (part && l.Name == "DTSTART") from = DateTime.TryParseExact(l.Value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null; // often in the year 1601
            else if (part && l.Name is "TZOFFSETTO" or "TZOFFSETFROM" && Regex.Match(l.Value, "^([+-])([0-9]{2})([0-9]{2})") is { Success: true } m) { var off = new TimeSpan(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), 0) * (m.Groups[1].Value == "-" ? -1 : 1); if (l.Name == "TZOFFSETTO") by = off; else old = off; }
            else if (part && l.Name == "RRULE") again = Repeat(l.Value);
        }
        return all;
    }

    // ---- repeating -----------------------------------------------------------------------------------------

    private static readonly string[] Names = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };
    private static Rule? Repeat(string s)
    {
        var r = new Rule(); foreach (var p in s.Split(';'))
        {
            int eq = p.IndexOf('='); if (eq <= 0) continue; string v = p[(eq + 1)..].Trim().ToUpperInvariant(); List<int> Numbers(int most) => v.Split(',').Select(x => int.TryParse(x, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : 0).Where(n => n != 0 && Math.Abs(n) <= most).ToList();
            switch (p[..eq].Trim().ToUpperInvariant())
            {
                case "FREQ": r.Every = v; break;
                case "INTERVAL": r.Step = int.TryParse(v, out int n) ? Math.Clamp(n, 1, 1000) : 1; break;
                case "COUNT": r.Count = int.TryParse(v, out int c) ? Math.Max(1, c) : 0; break;
                case "UNTIL": if (DateTime.TryParseExact(v.TrimEnd('Z'), new[] { "yyyyMMdd", "yyyyMMdd'T'HHmmss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var u)) { r.Until = v.Length == 8 ? u.AddDays(1).AddSeconds(-1) : u; r.UntilUtc = v.EndsWith('Z'); } break;
                case "BYDAY": foreach (var d in v.Split(',')) if (d.Length >= 2 && Array.IndexOf(Names, d[^2..]) is >= 0 and var day) r.Days.Add((int.TryParse(d[..^2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int nth) ? nth : 0, (DayOfWeek)day)); break;
                case "BYMONTHDAY": r.MonthDays = Numbers(31); break; case "BYMONTH": r.Months = Numbers(12); break; case "BYSETPOS": r.Places = Numbers(366); break;
                case "WKST": if (Array.IndexOf(Names, v) is >= 0 and var w) r.Week = (DayOfWeek)w; break;
            }
        }
        return r.Every is "DAILY" or "WEEKLY" or "MONTHLY" or "YEARLY" ? r : null; // every hour or minute isn't an appointment
    }
    /// <summary>The times a rule gives, in the zone of the appointment, up to the given one.</summary>
    /// <param name="near">Those long before this may be left out.</param>
    internal static IEnumerable<DateTime> Repeats(DateTime start, Rule r, DateTime to, Zone zone, DateTime near = default)
    {
        int found = 0, skip = r.Count > 0 || near <= start ? 0 : Math.Max(0, (int)((near - start).TotalDays / r.Every switch { "DAILY" => 1, "WEEKLY" => 7, "MONTHLY" => 31, _ => 366 } / r.Step) - 1); var time = start.TimeOfDay; // a series that is counted has to be gone through from its beginning
        for (int i = skip; i < skip + Turns; i++)
        {
            DateTime first; var days = new List<DateTime>(); long step = (long)i * r.Step;
            switch (r.Every)
            {
                case "DAILY": first = start.Date.AddDays(step); if (first > to) yield break; if ((r.MonthDays.Count == 0 || OnMonthDay(first)) && (r.Days.Count == 0 || r.Days.Any(d => d.Day == first.DayOfWeek))) days.Add(first); break;
                case "WEEKLY": first = start.Date.AddDays(-(((int)start.DayOfWeek - (int)r.Week + 7) % 7) + 7 * step); if (first > to) yield break; for (int d = 0; d < 7; d++) { var x = first.AddDays(d); if (r.Days.Count == 0 ? x.DayOfWeek == start.DayOfWeek : r.Days.Any(y => y.Day == x.DayOfWeek)) days.Add(x); } break;
                case "MONTHLY": first = new DateTime(start.Year, start.Month, 1).AddMonths((int)Math.Min(step, 12000)); if (first > to) yield break; days = Month(first); break;
                default: first = new DateTime(start.Year, 1, 1).AddYears((int)Math.Min(step, 1000)); if (first > to) yield break; if (r.Months.Count == 0 && r.MonthDays.Count == 0 && r.Days.Count > 0) days = Pick(first, first.AddYears(1)); else foreach (int m in (r.Months.Count > 0 ? r.Months : r.MonthDays.Count > 0 ? Enumerable.Range(1, 12).ToList() : new List<int> { start.Month }).Where(m => m > 0).Order()) days.AddRange(Month(first.AddMonths(m - 1))); break;
            }
            if (r.Months.Count > 0) days.RemoveAll(d => !r.Months.Contains(d.Month)); days.Sort(); if (r.Places.Count > 0) days = r.Places.Select(p => p > 0 ? p - 1 : days.Count + p).Where(p => p >= 0 && p < days.Count).Distinct().Order().Select(p => days[p]).ToList();
            foreach (var d in days)
            {
                var t = d + time; if (t < start) continue; if (t > to || r.Until is { } u && (r.UntilUtc ? zone.Utc(t) : t) > u) yield break; yield return t; if (++found == r.Count) yield break;
            }
        }
        bool OnMonthDay(DateTime d) => r.MonthDays.Contains(d.Day) || r.MonthDays.Contains(d.Day - DateTime.DaysInMonth(d.Year, d.Month) - 1);
        List<DateTime> Month(DateTime first)
        {
            int many = DateTime.DaysInMonth(first.Year, first.Month); if (r.Days.Count > 0) { var all = Pick(first, first.AddMonths(1)); if (r.MonthDays.Count > 0) all.RemoveAll(d => !OnMonthDay(d)); return all; }
            if (r.MonthDays.Count > 0) return Enumerable.Range(0, many).Select(d => first.AddDays(d)).Where(OnMonthDay).ToList(); return start.Day <= many ? new() { first.AddDays(start.Day - 1) } : new(); // no 31st in this month: left out
        }
        List<DateTime> Pick(DateTime from, DateTime end)
        {
            var all = new List<DateTime>(); foreach (var (n, day) in r.Days) { var of = new List<DateTime>(); for (var d = from.AddDays(((int)day - (int)from.DayOfWeek + 7) % 7); d < end; d = d.AddDays(7)) of.Add(d); if (n == 0) all.AddRange(of); else if (Math.Abs(n) <= of.Count) all.Add(n > 0 ? of[n - 1] : of[of.Count + n]); }
            return all.Distinct().ToList();
        }
    }

    /// <summary>What begins in this time of the PC, in order.</summary>
    public List<Meeting> Between(DateTime from, DateTime to)
    {
        var all = new List<Meeting>(); var moved = _all.Where(e => e.Instead != null && e.Uid.Length > 0).Select(e => (e.Uid, e.Instead!.Value)).ToHashSet();
        foreach (var e in _all)
        {
            if (e.Off && e.Instead == null) continue; if (e.Start > to.AddDays(2)) continue;
            if (e.Rule == null || e.Instead != null) { if (!e.Off) Add(e, e.Start); }
            else foreach (var t in Repeats(e.Start, e.Rule, to.AddDays(2), e.At, from.AddDays(-2))) if (t >= from.AddDays(-2)) { var u = e.At.Utc(t); if (!e.Not.Contains(u) && !moved.Contains((e.Uid, u))) Add(e, t); }
            if (e.Instead == null) foreach (var u in e.Also) if (!e.Not.Contains(u) && !moved.Contains((e.Uid, u))) Put(e, u.ToLocalTime());
        }
        return all.Distinct().OrderBy(m => m.Start).ThenBy(m => m.Title, StringComparer.CurrentCulture).ToList();
        void Add(Entry e, DateTime t) => Put(e, e.AllDay ? t : e.At.Utc(t).ToLocalTime());
        void Put(Entry e, DateTime t) { if (t >= from && t < to) all.Add(new Meeting(e.Title, DateTime.SpecifyKind(t, DateTimeKind.Unspecified), DateTime.SpecifyKind(t + e.Long, DateTimeKind.Unspecified), e.AllDay, e.Place, e.Link)); }
    }
}
