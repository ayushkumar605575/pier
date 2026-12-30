using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pier;

/// <summary>
/// Appointments from calendar files that the user imported. A copy of each file is kept in "calendar" in the settings folder, apart from the settings, so an exported profile never contains them. They are the
/// user's private matter: never in a log or crash.txt. Changes that somebody makes to an appointment later don't arrive, because Pier asks nobody.
/// </summary>
internal static class Appointments
{
    private const long Largest = 30 << 20; private static readonly Dictionary<string, Ics> _all = new(StringComparer.OrdinalIgnoreCase); private static (DateTime Day, List<Meeting> All)? _near; private static bool _read;
    private static string Folder => Path.Combine(Settings.Dir, "calendar");
    public static event Action? Changed;
    public static bool Any => _all.Count > 0;
    public static List<(string Name, int Count)> Files => _all.OrderBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase).Select(x => (x.Key, x.Value.Count)).ToList();
    private static bool Odd(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Reads the files once, on another thread. Without any it costs nothing.</summary>
    public static async void Load()
    {
        if (_read) return; _read = true; string dir = Folder; if (!Directory.Exists(dir)) return;
        var got = await Task.Run(() => { var l = new List<(string, Ics)>(); try { foreach (var f in Directory.GetFiles(dir, "*.ics")) if (Open(f) is { } c) l.Add((Path.GetFileNameWithoutExtension(f), c)); } catch (Exception e) when (Odd(e)) { } return l; });
        foreach (var (name, c) in got) _all.TryAdd(name, c); if (got.Count > 0) Tell();
    }
    private static Ics? Open(string file) { try { return new FileInfo(file).Length > Largest ? null : Ics.Read(File.ReadAllText(file)); } catch (Exception e) when (Odd(e)) { return null; } }
    private static void Tell() { _near = null; Changed?.Invoke(); }

    /// <summary>Takes a copy of a calendar file. One with the same name is replaced. Null if it isn't a calendar or can't be read, otherwise how many appointments it has.</summary>
    public static async Task<int?> Import(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file), to = Path.Combine(Folder, name + ".ics");
        var c = await Task.Run(() => { var x = Open(file); if (x == null) return null; try { Directory.CreateDirectory(Folder); if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(to), StringComparison.OrdinalIgnoreCase)) { File.Copy(file, to + ".tmp", true); File.SetAttributes(to + ".tmp", FileAttributes.Normal); File.Move(to + ".tmp", to, true); } return x; } catch (Exception e) when (Odd(e)) { return null; } });
        if (c == null) return null; _all[name] = c; Tell(); return c.Count;
    }
    public static bool Remove(string name) { try { File.Delete(Path.Combine(Folder, name + ".ics")); } catch (Exception e) when (Odd(e)) { return false; } _all.Remove(name); Tell(); return true; }

    public static List<Meeting> Between(DateTime from, DateTime to) => _all.Count == 0 ? new() : _all.Values.SelectMany(c => c.Between(from, to)).Distinct().OrderBy(m => m.AllDay ? m.Start : m.Start.AddSeconds(1)).ToList();
    /// <summary>Today and tomorrow. Worked out once a day, because a series may go back for years.</summary>
    private static List<Meeting> Near { get { var today = DateTime.Today; if (_near?.Day != today) _near = (today, Between(today.AddDays(-1), today.AddDays(2)).Where(m => !m.AllDay).ToList()); return _near.Value.All; } }
    /// <summary>After the time zone changed.</summary>
    public static void Again() => _near = null;
    /// <summary>The one to show now: from half an hour before until a quarter of an hour after its start, unless it is over sooner.</summary>
    public static Meeting? Next(DateTime now, ICollection<Meeting> hidden) => _all.Count == 0 ? null : Pick(Near, now, hidden);
    internal static Meeting? Pick(IEnumerable<Meeting> all, DateTime now, ICollection<Meeting> hidden) => all.Where(m => m.Start - now <= TimeSpan.FromMinutes(30) && now < Until(m) && !hidden.Contains(m)).OrderBy(m => (m.Start - now).Duration()) /* one that has just begun stays, with its button, until the next is nearer */.FirstOrDefault();
    private static DateTime Until(Meeting m) { var late = m.Start.AddMinutes(15); return m.End > m.Start && m.End < late ? m.End : late; }
    public static string When(Meeting m) => m.AllDay ? L.T("All day") : m.End > m.Start ? $"{m.Start:t} – {m.End:t}" : m.Start.ToString("t");
    public static string Name(Meeting m) => m.Title.Length > 0 ? m.Title : L.T("Appointment");
    /// <summary>Opens the meeting's page in the user's browser. Only ever after a click on "Join".</summary>
    public static void Join(Meeting m) { if (m.Link.Length > 0) Shell.Open(m.Link); }
}

internal sealed partial class IslandState
{
    private readonly HashSet<Meeting> _skipped = new(); private Meeting? _began;
    public Meeting? Meet { get; private set; }
    /// <summary>Asked once a minute, and when a file came or went. An appointment that begins is told once.</summary>
    private bool LookMeet()
    {
        var now = DateTime.Now; var next = _app.Settings.Island && _app.Settings.IslandMeet ? Appointments.Next(now, _skipped) : null; _skipped.RemoveWhere(m => m.Start < now.AddDays(-2));
        if (next != null && next != _began && now >= next.Start && now - next.Start < TimeSpan.FromMinutes(1.5)) { _began = next; var m = next; Osd.Message("\uE787", L.T("{0} begins now", Appointments.Name(m)) + (m.Link.Length > 0 ? "  ·  " + L.T("Click to join") : ""), m.Link.Length > 0 ? () => Appointments.Join(m) : null); }
        bool other = next != Meet; Meet = next; return other || next != null; // the minutes left have changed
    }
    public void HideMeet() { if (Meet is { } m) _skipped.Add(m); Look(); }
}

internal sealed partial class IslandWindow
{
    private static string Until(Meeting m) => m.Start > DateTime.Now ? L.T("{0} min", Notes.Minutes(m.Start)) : L.T("Now");
    private View MeetSmall()
    {
        var text = Line(12, 190); text.Margin = new Thickness(6, 0, 0, 1); return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("meet", 12), text), Fill = () => { if (_state.Meet is { } m) Set(text, Until(m) + "  ·  " + Appointments.Name(m)); } };
    }
    private View MeetOpen()
    {
        var icon = Mark("meet", 20); var title = Line(14, 230); title.FontWeight = FontWeights.SemiBold; title.TextWrapping = TextWrapping.Wrap; title.MaxHeight = 60; var when = Line(12, 230, "SubText"); when.Margin = new Thickness(0, 2, 0, 0); var where = Line(12, 230, "SubText"); where.Margin = new Thickness(0, 1, 0, 0);
        var word = Line(13, 110); word.Text = L.T("Join"); word.FontWeight = FontWeights.SemiBold; word.Foreground = Blue; var join = Ui.Button(word, () => { if (_state.Meet is { } m) Appointments.Join(m); }, new Thickness(13, 8, 13, 9), 17); var off = Do("\uE711", 11, "Hide", _state.HideMeet); Full(join, true, word); join.VerticalAlignment = off.VerticalAlignment = VerticalAlignment.Center;
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 12, 8, 12), Children = { Chip(icon, 42), new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, when, where } }, join, off } }, Fill = () =>
        {
            if (_state.Meet is not { } m) return; Set(title, Appointments.Name(m)); Set(when, Appointments.When(m) + "  ·  " + Until(m)); string place = m.Link.Length > 0 ? m.Host : m.Place; Set(where, place); where.Visibility = place.Length > 0 ? Visibility.Visible : Visibility.Collapsed; // the address "Join" leads to is always in sight
            join.Visibility = m.Link.Length > 0 ? Visibility.Visible : Visibility.Collapsed; AutomationProperties.SetName(join, L.T("Join") + ": " + m.Host);
        } };
    }
}
