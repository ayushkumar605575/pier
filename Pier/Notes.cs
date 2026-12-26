using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Pier;

public sealed class DayNote { public string Text { get; set; } = ""; public string Time { get; set; } = ""; /* HH:mm, or empty: no reminder */ public bool Told { get; set; } }

/// <summary>Notes on calendar days, in notes.json in the settings folder. They are kept apart from the settings, so an exported profile never contains them.</summary>
internal static class Notes
{
    private static Dictionary<string, List<DayNote>>? _all;
    public static event Action? Changed;
    private static string FilePath => Path.Combine(Settings.Dir, "notes.json");
    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Null if the file is there but can't be read just now. Nothing is written then, so nothing is lost.</summary>
    private static Dictionary<string, List<DayNote>>? All()
    {
        if (_all != null) return _all;
        try
        {
            if (!File.Exists(FilePath)) return _all = new();
            var a = JsonSerializer.Deserialize<Dictionary<string, List<DayNote>>>(File.ReadAllText(FilePath)) ?? new();
            foreach (var k in a.Keys.ToList()) { a[k]?.RemoveAll(n => n == null || string.IsNullOrWhiteSpace(n.Text)); if (a[k] is not { Count: > 0 }) a.Remove(k); else foreach (var n in a[k]) n.Time ??= ""; }
            return _all = a;
        }
        catch (JsonException) { try { File.Copy(FilePath, FilePath + ".bad", true); return _all = new(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    public static IReadOnlyList<DayNote> On(DateTime day) => All()?.GetValueOrDefault(Key(day))?.OrderBy(n => n.Time.Length == 0 ? "99" : n.Time, StringComparer.Ordinal).ToList() ?? new();

    public static bool Add(DateTime day, string text, string time)
    {
        if (All() is not { } a || text.Trim().Length == 0) return false; if (!a.TryGetValue(Key(day), out var list)) a[Key(day)] = list = new();
        list.Add(new DayNote { Text = text.Trim(), Time = time, Told = time.Length > 0 && At(Key(day), time) <= DateTime.Now }); return Save();
    }
    public static bool Remove(DateTime day, DayNote note) { if (All() is not { } a || !a.TryGetValue(Key(day), out var list)) return false; list.Remove(note); if (list.Count == 0) a.Remove(Key(day)); return Save(); }

    private static DateTime? At(string day, string time) => DateTime.TryParseExact(day + " " + time, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    /// <summary>Shows what has come due, also if the PC was off or asleep at the time.</summary>
    public static void Remind()
    {
        if (All() is not { } a) return; bool any = false; var now = DateTime.Now;
        foreach (var (day, list) in a.OrderBy(x => x.Key, StringComparer.Ordinal).ToList())
            foreach (var n in list)
                if (!n.Told && n.Time.Length > 0 && At(day, n.Time) is { } t && t <= now) { n.Told = any = true; Osd.Stay("\uEA8F", (t.Date == now.Date ? t.ToString("t") : t.ToString("g")) + "  " + n.Text); }
        if (any) Save();
    }
    private static bool Save()
    {
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_all, new JsonSerializerOptions { WriteIndented = true })); File.Move(FilePath + ".tmp", FilePath, true); Changed?.Invoke(); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Osd.Message("\uE783", L.T("The note couldn't be saved"), null); return false; }
    }

    /// <summary>The first note that comes due within the given time.</summary>
    public static (DateTime At, DayNote Note)? Next(TimeSpan within, DayNote? but)
    {
        var now = DateTime.Now; (DateTime At, DayNote Note)? first = null;
        foreach (var day in new[] { now.Date, now.Date.AddDays(1) }) foreach (var n in On(day)) if (!n.Told && n != but && n.Time.Length > 0 && At(Key(day), n.Time) is { } t && t > now && t - now <= within && !(first?.At <= t)) first = (t, n);
        return first;
    }
    public static int Minutes(DateTime at) => Math.Max(1, (int)Math.Ceiling((at - DateTime.Now).TotalMinutes - 0.02));

    /// <summary>Reads "9", "9:30", "14.00" or "2 pm". Empty means no time; null means it isn't one.</summary>
    public static string? ReadTime(string s)
    {
        s = s.Trim(); if (s.Length == 0) return ""; if (s.Length < 3 && int.TryParse(s, out int h)) return h is >= 0 and < 24 ? $"{h:00}:00" : null;
        foreach (var c in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture }) if (DateTime.TryParseExact(s.Replace('.', ':'), new[] { "H:mm", "h:mm tt", "h:mmtt", "h tt", "htt" }, c, DateTimeStyles.None, out var t)) return t.ToString("HH:mm", CultureInfo.InvariantCulture);
        return null;
    }
}

/// <summary>The notes of the day chosen in the calendar, and a line to add one.</summary>
internal sealed class DayNotes : StackPanel
{
    private readonly StackPanel _list = new(); private readonly TextBlock _title = Ui.Label("", 12.5); private readonly TextBox _text = new() { MaxLength = 200 }, _time = new() { MaxLength = 8 }; private readonly Action _changed; private DateTime _day; private DayNote? _edit;
    public DayNotes(Action changed)
    {
        _changed = changed; Margin = new Thickness(0, 8, 0, 0); _title.FontWeight = FontWeights.SemiBold; _title.Margin = new Thickness(9, 8, 9, 2);
        Children.Add(new Border { Height = 1 }.Themed(Border.BackgroundProperty, "Hover")); Children.Add(_title); Children.Add(new ScrollViewer { MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = _list });
        var add = Ui.Button(Ui.Glyph("\uE710", 12), Add, new Thickness(8, 7, 8, 7)); AutomationProperties.SetName(add, L.T("Add"));
        var row = new DockPanel { Margin = new Thickness(5, 4, 0, 0) }; DockPanel.SetDock(add, Dock.Right); var time = Hinted(_time, "Time", 62); DockPanel.SetDock(time, Dock.Right); row.Children.Add(add); row.Children.Add(time); var text = Hinted(_text, "Add a note", double.NaN); text.Margin = new Thickness(0, 0, 5, 0); row.Children.Add(text); Children.Add(row);
        _time.ToolTip = L.T("With a time, Pier reminds you"); foreach (var b in new[] { _text, _time }) b.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        _time.TextChanged += (_, _) => _time.SetResourceReference(Control.ForegroundProperty, "Text");
    }
    /// <summary>A box that says what belongs in it while it is empty.</summary>
    private static Grid Hinted(TextBox box, string hint, double width)
    {
        var h = Ui.Label(hint, 12, "SubText"); h.IsHitTestVisible = false; h.Margin = new Thickness(9, 0, 4, 0); AutomationProperties.SetName(box, L.T(hint)); box.Width = width; box.FontSize = 12; box.VerticalContentAlignment = VerticalAlignment.Center;
        box.TextChanged += (_, _) => h.Visibility = box.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; return new Grid { Children = { box, h } };
    }
    public void Show(DateTime day)
    {
        if (day != _day) { _edit = null; _text.Text = _time.Text = ""; } _day = day; _title.Text = day == DateTime.Today ? L.T("Today") : day.ToString("D"); _list.Children.Clear();
        foreach (var m in Appointments.Between(day, day.AddDays(1))) // from calendar files; they can only be read
        {
            var t = new TextBlock { Text = Appointments.When(m) + "  " + Appointments.Name(m), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 4, 4, 4), ToolTip = m.Place.Length > 0 ? m.Place : null }.Themed(TextBlock.ForegroundProperty, "Text"); var line = new DockPanel(); _list.Children.Add(line);
            if (m.Link.Length > 0 && m.End > DateTime.Now) { var join = Ui.Button(Ui.Label("Join", 12, "Accent"), () => Appointments.Join(m), new Thickness(8, 4, 8, 4)); join.VerticalAlignment = VerticalAlignment.Top; join.ToolTip = m.Host; AutomationProperties.SetName(join, L.T("Join") + ": " + m.Host); DockPanel.SetDock(join, Dock.Right); line.Children.Add(join); } line.Children.Add(t);
        }
        foreach (var n in Notes.On(day))
        {
            var t = new TextBlock { Text = (n.Time.Length > 0 ? (DateTime.TryParseExact(n.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due) ? due.ToString("t") : n.Time) + "  " : "") + n.Text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Text");
            var off = Ui.Button(Ui.Glyph("\uE711", 9), () => { Notes.Remove(day, n); if (_edit == n) _edit = null; Show(day); _changed(); }, new Thickness(7, 6, 7, 6)); off.VerticalAlignment = VerticalAlignment.Top; AutomationProperties.SetName(off, L.T("Remove") + ": " + n.Text); DockPanel.SetDock(off, Dock.Right);
            var body = Ui.Button(t, () => { _edit = n; _text.Text = n.Text; _time.Text = n.Time; _text.Focus(); _text.SelectAll(); }, new Thickness(9, 4, 4, 4)); AutomationProperties.SetName(body, t.Text); _list.Children.Add(new DockPanel { Children = { off, body } });
        }
    }
    private void Add()
    {
        if (_text.Text.Trim().Length == 0) { _text.Focus(); return; }
        if (Notes.ReadTime(_time.Text) is not { } time) { _time.Foreground = System.Windows.Media.Brushes.OrangeRed; _time.Focus(); _time.SelectAll(); return; }
        if (!Notes.Add(_day, _text.Text, time)) return; if (_edit != null) { Notes.Remove(_day, _edit); _edit = null; }
        _text.Text = _time.Text = ""; Show(_day); _changed(); _text.Focus();
    }
}
