using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Browser downloads that are under way, seen from the names browsers give to unfinished files in the Downloads folder. Windows reports new and
/// renamed files; the size is looked up every two seconds, only while there is one. Nothing is opened or read.
/// </summary>
internal sealed class Downloads : IDisposable
{
    internal sealed class Item { public string Path = "", Name = ""; public long Size; public int Still; }
    private static readonly string[] Open = { ".crdownload", ".part", ".partial", ".opdownload" };
    private FileSystemWatcher? _watch; private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; private readonly DispatcherTimer _size = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) }; private readonly Action _changed; private bool _closed;
    public List<Item> Items { get; } = new();

    public Downloads(Action changed)
    {
        _changed = changed; _size.Tick += (_, _) => Measure(); Start();
    }
    /// <summary>On another thread: the folder may have been moved to a drive that is asleep or far away.</summary>
    private async void Start()
    {
        var w = await System.Threading.Tasks.Task.Run(Watch); if (_closed) w?.Dispose(); else _watch = w;
    }
    private FileSystemWatcher? Watch()
    {
        try
        {
            string dir = Folder(); if (!Directory.Exists(dir)) return null; var w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName };
            w.Created += (_, e) => Post(() => Begin(e.FullPath)); w.Deleted += (_, e) => Post(() => End(e.FullPath)); w.Renamed += (_, e) => Post(() => Rename(e.OldFullPath, e.FullPath)); w.EnableRaisingEvents = true; return w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }
    private void Post(Action a) => _ui.BeginInvoke(() => { if (!_closed) a(); });
    internal static string Folder()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"); // it may have been moved to another disk
        return k?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string is { Length: > 0 } s ? s : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }
    private static bool Unfinished(string p) => Open.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase);
    /// <summary>"Unconfirmed 1234.crdownload" and Firefox' random names say nothing yet.</summary>
    private static string NameOf(string p) { string n = Path.GetFileNameWithoutExtension(p); if (p.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && n.IndexOf('.') == 8) return ""; return n.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase) || !n.Contains('.') ? "" : n; }

    private void Begin(string path)
    {
        if (!Unfinished(path) || Items.Any(i => i.Path == path)) return;
        Items.Insert(0, new Item { Path = path, Name = NameOf(path) }); _size.Start(); _changed();
    }
    private void End(string path) { if (Items.RemoveAll(i => i.Path == path) > 0) { if (Items.Count == 0) _size.Stop(); _changed(); } }
    private void Rename(string from, string to)
    {
        if (!Unfinished(from)) { Begin(to); return; }
        if (Unfinished(to)) { if (Items.Find(i => i.Path == from) is { } x) { x.Path = to; x.Name = NameOf(to); _changed(); } else Begin(to); return; }
        End(from); string name = Path.GetFileName(to); if (name.Length > 44) name = name[..28] + "…" + name[^14..];
        if ((System.Windows.Application.Current as App)?.Hints?.Downloaded(to, name) != true) Osd.Message("\uE73E", L.T("Downloaded: {0}", name), () => Show(to));
    }
    /// <summary>Shows a file in its folder. It is never started.</summary>
    internal static void Show(string file) => Shell.Open("explorer.exe", $"/select,\"{file}\"");
    private async void Measure()
    {
        bool any = false; _size.Stop(); var paths = Items.Select(i => i.Path).Distinct().ToList(); var sizes = await System.Threading.Tasks.Task.Run(() => paths.ToDictionary(p => p, Size)); if (_closed) return; // on another thread: the folder may be on a slow disk
        foreach (var i in Items.ToList())
        {
            if (!sizes.TryGetValue(i.Path, out long now)) continue; if (now == -1) { Items.Remove(i); any = true; continue; } if (now < 0) continue;
            if (now != i.Size) { i.Size = now; i.Still = 0; any = true; } else if (++i.Still >= 60) { Items.Remove(i); any = true; } // paused, or left behind by a browser that closed
        }
        if (Items.Count > 0) _size.Start(); if (any) _changed();
    }
    /// <summary>-1: it is gone. -2: it can't be read now.</summary>
    private static long Size(string path) { try { var f = new FileInfo(path); return f.Exists ? f.Length : -1; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return -2; } }
    public static string Text(long b) => b < 1e6 ? $"{b / 1e3:0} KB" : b < 1e9 ? $"{b / 1e6:0.0} MB" : $"{b / 1e9:0.00} GB";
    public void Dispose() { _closed = true; _size.Stop(); _watch?.Dispose(); Items.Clear(); }
}

/// <summary>A stopwatch with laps. It only remembers when it started; the island asks for the time while it is on screen.</summary>
internal sealed class LapTimer
{
    private readonly Stopwatch _run = new(); public List<TimeSpan> Laps { get; } = new();
    public bool On { get; private set; } public bool Running => _run.IsRunning; public TimeSpan Time => _run.Elapsed;
    public event Action? Changed;
    public void Toggle() { if (_run.IsRunning) _run.Stop(); else { _run.Start(); On = true; } Changed?.Invoke(); }
    public void Lap() { if (!_run.IsRunning) return; Laps.Add(_run.Elapsed); if (Laps.Count > 99) Laps.RemoveAt(0); Changed?.Invoke(); }
    public void Stop() { _run.Reset(); Laps.Clear(); On = false; Changed?.Invoke(); }
    public static string Text(TimeSpan t, bool tenths = false) => (t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}") + (tenths ? "." + t.Milliseconds / 100 : "");
}

/// <summary>The time in other places, under the calendar. It is looked at again each minute, only while it is open.</summary>
internal sealed class WorldClocks : StackPanel
{
    public WorldClocks(App app)
    {
        var rows = new List<(TimeZoneInfo Zone, TextBlock Time)>(); Margin = new Thickness(0, 8, 0, 0); Width = 266; if (app.Settings.Clocks.Count == 0) { Visibility = Visibility.Collapsed; return; }
        Children.Add(new Border { Height = 1, Margin = new Thickness(0, 0, 0, 5) }.Themed(Border.BackgroundProperty, "Hover"));
        foreach (var id in app.Settings.Clocks)
        {
            if (Find(id) is not { } zone) continue; var time = Ui.Label("", 12.5); time.FontWeight = FontWeights.SemiBold; time.Margin = new Thickness(10, 0, 0, 0); var name = Ui.Label("", 12.5); name.Text = Place(zone); name.ToolTip = zone.DisplayName;
            var row = new DockPanel { Margin = new Thickness(9, 3, 9, 3) }; DockPanel.SetDock(time, Dock.Right); row.Children.Add(time); row.Children.Add(name); Children.Add(row); rows.Add((zone, time));
        }
        void Tell()
        {
            foreach (var (zone, time) in rows) { var t = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone); int day = (t.Date - DateTime.Today).Days; time.Text = (day == 0 ? "" : t.ToString("ddd") + "  ") + t.ToString("t"); }
        }
        Loaded += (_, _) => { Tell(); app.Status.Minute += Tell; }; Unloaded += (_, _) => app.Status.Minute -= Tell; Tell();
    }
    public static TimeZoneInfo? Find(string id) { try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or System.Security.SecurityException) { return null; } }
    /// <summary>Windows' own name without the "(UTC+01:00)" before it.</summary>
    public static string Place(TimeZoneInfo z) { string n = z.DisplayName; int i = n.StartsWith('(') ? n.IndexOf(')') : -1; return i > 0 && i + 2 < n.Length ? n[(i + 1)..].Trim() : n; }
}

internal sealed partial class IslandWindow
{
    private static readonly Brush Green = Ink("#FF30D158"); private static readonly Brush Sky = Ink("#FF4C9BFF"); private static Brush _high = Sky; private static Brush Blue => Looks.On ? _high : Sky; // in the look "Soft" the highlight colour

    /// <summary>The small sign of one thing that is going on.</summary>
    private FrameworkElement Mark(string item, double size)
    {
        if (item == "music") return Picture(size + 5, (size + 5) / 2); if (item == "bell" && _state.Unread is > 0 and var many) { var n = Line(size - 1, 40); n.Text = many > 9 ? "9+" : many.ToString(); n.FontWeight = FontWeights.SemiBold; n.Foreground = _state.Quiet ? Violet : Blue; n.HorizontalAlignment = HorizontalAlignment.Center; return n; }
        if (item == "clips" && _state.Newest is { } last) return Token(last, size + 4);
        if (item == "job" && _state.Jobs is { Count: > 0 } jobs && jobs[0].Progress is { } far) { var ring = new Ring(size + 1); ring.Set(far / 100, Tone(jobs[0])); return ring; }
        if (item == "used" && _state.Fullest is { Progress: { } full } most) { var ring = new Ring(size + 1); ring.Set(full / 100, Tone(most)); return ring; }
        var (glyph, ink) = Sign(item); var t = Ui.Glyph(glyph, size); t.Foreground = ink; t.HorizontalAlignment = HorizontalAlignment.Center; return t;
    }
    /// <summary>The symbol and the colour of one thing that is going on.</summary>
    private (string Glyph, Brush Ink) Sign(string item) => item switch { "mic" => _app.Status.MicOff ? (Talk.Off, Red) : (Talk.On, Green), "watch" => ("\uE81C", Green), "down" => ("\uE896", Blue), "job" => _state.Jobs is { Count: > 0 } all ? (Signals.Glyph(all[0]), Tone(all[0])) : ("\uE756", Blue), "used" => _state.Fullest is { } most ? (Signals.Glyph(most), Tone(most)) : ("\uE9D9", Blue), "next" => ("\uEA8F", Orange), "meet" => ("\uE787", Blue), "bell" => (_state.Quiet ? Hush : Bell, _state.Quiet ? Violet : Blue), "todo" => (Todo.Glyph, Blue), "shelf" => ("\uE8B7", Blue), "offer" => (_state.Fitting?.Glyph ?? "\uE77F", Blue), "calm" => (_state.Calm?.Glyph ?? Wellbeing.BedGlyph, Orange), _ => ("\uE916", Orange) };
    private string Called(string item) => L.T(item switch { "music" => "Music", "mic" => _app.Status.MicOff ? "Microphone off" : "Microphone on", "watch" => "Stopwatch", "down" => "Downloads", "job" => _state.Jobs is { Count: > 0 } all && (all[0].Name.StartsWith(Works.Key) || all[0].Name.StartsWith(Waits.Key)) ? "Progress of programs" : "Messages from programs", "used" => "Used so far", "next" => "Next reminder", "meet" => "Next appointment", "bell" => "Notifications", "todo" => "To-do list", "shelf" => "File shelf", "offer" => "Suggestion", "clips" => "Clipboard", "calm" => _state.Calm?.Title ?? "Bedtime mode", _ => "Focus timer" });

    /// <summary>With several things going on, small signs below the open one lead to the others. The volume and messages take their place for a moment.</summary>
    private View Switched(View v)
    {
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 7), Visibility = Visibility.Collapsed }; var fill = v.Fill; string had = ""; v.Root.HorizontalAlignment = HorizontalAlignment.Center; 
        const double Long = 130; var icon = Ui.Glyph("", 13); var bar = new Border { CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.White }; var track = new Border { Width = Long, Height = 5, CornerRadius = new CornerRadius(2.5), Child = bar, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Track");
        var text = Line(12, 230); text.Margin = new Thickness(10, 0, 0, 1); var news = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, track, text } }, () => { var click = _state.Now?.Click; if (click == null) return; _state.Dismiss(); click(); }, new Thickness(10, 0, 10, 0), 12); news.Height = 27; news.HorizontalAlignment = HorizontalAlignment.Center; news.Margin = new Thickness(0, 0, 0, 7); news.Visibility = Visibility.Collapsed;
        v.Root = new StackPanel { Children = { v.Root, new Grid { Children = { tabs, news } } } }; if (v.Behind != null) v.Root = new Grid { Children = { v.Behind, v.Root } };
        v.Fill = () =>
        {
            fill(); var n = _state.Now is { Clip: null } told ? told : null; /* a copy comes in as a card */ news.Visibility = n != null ? Visibility.Visible : Visibility.Collapsed; tabs.Opacity = n != null ? 0 : 1; tabs.IsHitTestVisible = n == null; news.IsHitTestVisible = n?.Click != null;
            if (n != null) { Set(icon, n.Glyph); Set(text, n.Text); track.Visibility = n.Value != null ? Visibility.Visible : Visibility.Collapsed; bar.Width = Long * (n.Value ?? 0); text.MinWidth = n.Value != null ? 34 : 0; text.TextAlignment = n.Value != null ? TextAlignment.Right : TextAlignment.Left; }
            string now = _items.Count < 2 ? "" : string.Join(" ", _items); if (now == had) return; had = now; tabs.Children.Clear(); tabs.Visibility = now.Length > 0 ? Visibility.Visible : Visibility.Collapsed; if (now.Length == 0) return;
            foreach (var item in _items) { var b = Ui.Button(Mark(item, 12), () => { _pick = item; Decide(); }, new Thickness(9, 5, 9, 5), 12); b.Opacity = v.Key == item + "+" ? 1 : 0.5; b.ToolTip = Called(item); AutomationProperties.SetName(b, Called(item)); tabs.Children.Add(b); }
        };
        return v;
    }

    private View Loading()
    {
        var text = Line(12, 90); text.Margin = new Thickness(6, 0, 0, 1); return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("down", 12), text), Fill = () => { if (_state.Loads is { Count: > 0 } d) Set(text, Downloads.Text(d.Sum(i => i.Size))); } };
    }
    private View LoadingOpen()
    {
        var rows = new StackPanel(); var show = Ui.Button(Ui.Label("Open the Downloads folder", 12), () => Shell.Open("shell:Downloads"), new Thickness(10, 5, 10, 5)); show.HorizontalAlignment = HorizontalAlignment.Center; show.Margin = new Thickness(0, 4, 0, 0);
        return new View { Root = new StackPanel { Width = 300, Margin = new Thickness(16, 13, 16, 7), Children = { rows, show } }, Fill = () =>
        {
            rows.Children.Clear(); foreach (var i in (_state.Loads ?? new()).Take(4)) { var size = Line(12.5, 80, "SubText"); size.Text = Downloads.Text(i.Size); size.Margin = new Thickness(12, 0, 0, 0); var name = Line(13, 220); name.HorizontalAlignment = HorizontalAlignment.Left; name.Text = i.Name.Length > 0 ? i.Name : L.T("Downloading…"); var row = new DockPanel { Margin = new Thickness(4, 2, 4, 2) }; DockPanel.SetDock(size, Dock.Right); row.Children.Add(size); row.Children.Add(name); rows.Children.Add(row); }
        } };
    }

    private View Soon()
    {
        var text = Line(12, 190); text.Margin = new Thickness(6, 0, 0, 1); return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("next", 12), text), Fill = () => { if (_state.Next is { } n) Set(text, L.T("{0} min", Notes.Minutes(n.At)) + "  ·  " + n.Note.Text); } };
    }
    private View SoonOpen()
    {
        var icon = Mark("next", 20); var text = Line(14, 280); text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 80; var when = Line(12, 280, "SubText"); when.Margin = new Thickness(0, 2, 0, 0); var off = Do("\uE711", 11, "Hide", _state.HideNext);
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 12, 8, 12), Children = { Chip(icon, 42), new StackPanel { Margin = new Thickness(14, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Children = { text, when } }, off } }, Fill = () => { if (_state.Next is { } n) { Set(text, n.Note.Text); Set(when, n.At.ToString("t") + "  ·  " + L.T("{0} min", Notes.Minutes(n.At))); } } };
    }

    private View Watch()
    {
        var w = _app.Watch; var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(6, 0, 0, 1);
        void Tell() { string now = LapTimer.Text(w.Time); bool wider = now.Length != text.Text.Length && text.Text.Length > 0; Set(text, now); if (wider) Decide(); else Pace(); }
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("watch", 12), text), Second = Tell, Fill = () => { Set(text, LapTimer.Text(w.Time)); text.MinWidth = text.Text.Sum(c => char.IsDigit(c) ? 6.9 : 2.9); text.Opacity = w.Running ? 1 : 0.5; } };
    }
    private View WatchOpen()
    {
        var w = _app.Watch; var time = Line(27, 170); time.Foreground = Green; time.MinWidth = 108; var name = Ui.Label("Stopwatch", 12, "SubText"); var run = Ui.Glyph("", 17); var toggle = Ui.Button(run, w.Toggle, new Thickness(11, 9, 11, 9), 19); Full(toggle, true, run); if (Looks.On) toggle.Margin = new Thickness(0, 0, 4, 0); var laps = new StackPanel { Margin = new Thickness(18, 0, 18, 6) }; int had = -1;
        void Tell() => Set(time, LapTimer.Text(w.Time, true));
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 10, 10, 9), Children = { new StackPanel { Children = { name, time } }, new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), Children = { toggle, Do("\uE7C1", 16, "Lap", w.Lap), Do("\uE71A", 16, "Stop", w.Stop) } } } };
        return new View { Root = new StackPanel { Children = { top, laps } }, Second = Tell, Fill = () =>
        {
            Tell(); time.Opacity = w.Running ? 1 : 0.5; Set(run, w.Running ? "\uE769" : "\uE768"); AutomationProperties.SetName(toggle, L.T(w.Running ? "Pause" : "Continue")); if (had == w.Laps.Count) return; had = w.Laps.Count; laps.Children.Clear();
            for (int i = w.Laps.Count - 1; i >= Math.Max(0, w.Laps.Count - 4); i--) { var all = Line(12, 90, "SubText"); all.Text = LapTimer.Text(w.Laps[i], true); var one = Line(12, 160); one.HorizontalAlignment = HorizontalAlignment.Left; one.Text = L.T("Lap {0}", i + 1) + "   " + LapTimer.Text(w.Laps[i] - (i > 0 ? w.Laps[i - 1] : default), true); var row = new DockPanel { Margin = new Thickness(0, 1, 0, 2) }; DockPanel.SetDock(all, Dock.Right); row.Children.Add(all); row.Children.Add(one); laps.Children.Add(row); }
        } };
    }
    /// <summary>How often the time on screen is told: at each full second, or ten times a second while the stopwatch is open.</summary>
    private void Pace()
    {
        bool watch = _view?.Key is "watch" or "watch+"; if (_view?.Second == null || watch && !_app.Watch.Running) { _second.Stop(); return; }
        _second.Interval = TimeSpan.FromMilliseconds(!watch ? 1000 : _view.Key == "watch+" ? 100 : 1010 - _app.Watch.Time.Milliseconds); _second.Start();
    }
}
