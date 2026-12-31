using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Messages and progress from the user's own scripts and programs, for the island. A program writes a small JSON file into a folder of Pier's,
/// writes it again when something changes, and deletes it when it is over. Pier shows the text and nothing more: it never starts anything a file names,
/// and "app" only chooses which open window a click brings forward. Windows reports changes in the folder, so nothing is asked repeatedly.
/// </summary>
internal sealed class Signals : IDisposable
{
    /// <summary>State: "busy" (it is at work), "wait" (it needs the user), "done", or "info": a level that only informs, such as how much of a plan is used. Until: when that starts again, or null.</summary>
    internal sealed record Item(string Name, string Text, double? Progress, string State, string App, DateTime At, DateTime? Until = null);
    private const int Most = 6, Longest = 120, Largest = 4096; private static readonly TimeSpan Old = TimeSpan.FromHours(2), Stale = TimeSpan.FromMinutes(30);
    public static string Folder => Path.Combine(Settings.Dir, "island");

    private readonly App _app; private readonly Action _changed; private readonly FileSystemWatcher? _watch; private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase); private int _told; private bool _closed, _reading, _again;
    public List<Item> Items { get; private set; } = new();

    public Signals(App app, Action changed)
    {
        _app = app; _changed = changed; _soon.Tick += (_, _) => { _soon.Stop(); Read(); };
        try
        {
            Directory.CreateDirectory(Folder); var w = new FileSystemWatcher(Folder, "*.json") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite, InternalBufferSize = 4096 };
            w.Created += Tell; w.Changed += Tell; w.Deleted += Tell; w.Renamed += (o, e) => Tell(o, e); w.Error += (_, _) => Tell(null, null); w.EnableRaisingEvents = true; _watch = w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        app.Status.Minute += Expire; app.Tracker.ForegroundChanged += Seen; Read();
    }
    /// <summary>A burst of changes comes to the window thread once, and is read and drawn at most four times a second.</summary>
    private void Tell(object? _, FileSystemEventArgs? e) { if (Interlocked.Exchange(ref _told, 1) == 0) _soon.Dispatcher.BeginInvoke(() => { Interlocked.Exchange(ref _told, 0); if (!_closed && !_soon.IsEnabled) _soon.Start(); }); }

    private async void Read()
    {
        if (_reading) { _again = true; return; } _reading = true; string dir = Folder; var all = await Task.Run(() => Files(dir)); _reading = false; if (_closed) return; if (_again) { _again = false; _soon.Start(); }
        _hidden.RemoveWhere(n => !all.Any(i => i.State is "busy" or "info" && Same(Hidden(i), n))); var before = Items; var now = all.Where(i => !_hidden.Contains(Hidden(i))).ToList();
        string? front = null; foreach (var i in now.Where(i => i.State is not ("busy" or "info") && before.All(b => b.Name != i.Name || b.State != i.State || b.Text != i.Text)).ToList())
        {
            if (DateTime.UtcNow - i.At < TimeSpan.FromMinutes(1)) Osd.Message(Glyph(i), i.Text, () => Open(i)); // not those left from before Pier was started
            if (i.App.Length == 0 && i.State == "done" || Same(i.App, front ??= Program(_app.Tracker.Foreground))) { now.Remove(i); Delete(i.Name); } // it was seen
        }
        Items = now.OrderBy(i => i.State switch { "wait" => 0, "done" => 1, "busy" => 2, _ => 3 }).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Take(Most).ToList(); if (!Items.Select(i => i with { At = default }).SequenceEqual(before.Select(i => i with { At = default }))) _changed(); // written again without a change: nothing to draw
    }
    private static List<Item> Files(string dir)
    {
        var all = new List<Item>();
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.json").Take(50))
            {
                if ((f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length > Largest) continue; if (DateTime.UtcNow - f.LastWriteTimeUtc > Old) { Delete(f.Name); continue; }
                if (Parse(f) is { } i && !Over(i)) all.Add(i);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return all;
    }
    /// <summary>Null if it can't be read or isn't one of these. While a program is still writing, another change follows.</summary>
    private static Item? Parse(FileInfo f)
    {
        try
        {
            using var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new StreamReader(s, true); var part = new char[Largest]; int n = r.ReadBlock(part, 0, part.Length);
            using var d = JsonDocument.Parse(part.AsMemory(0, n), new JsonDocumentOptions { AllowTrailingCommas = true, MaxDepth = 4 }); var o = d.RootElement; if (o.ValueKind != JsonValueKind.Object) return null;
            string Get(string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : ""; string text = Plain(Get("text")); if (text.Length == 0) return null;
            double? at = o.TryGetProperty("progress", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out double v) && double.IsFinite(v) ? Math.Round(Math.Clamp(v, 0, 100)) : null;
            DateTime? until = o.TryGetProperty("until", out var u) && u.ValueKind == JsonValueKind.Number && u.TryGetInt64(out long sec) && sec is > 0 and < 253402300800 ? DateTimeOffset.FromUnixTimeSeconds(sec).LocalDateTime : null;
            return new Item(f.Name, text, at, Get("state") is "wait" or "done" or "info" ? Get("state") : "busy", Path.GetFileNameWithoutExtension(Plain(Get("app"))), f.LastWriteTimeUtc, until);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException) { return null; }
    }
    /// <summary>A level counts only while the program that tells it is in use, and until it starts again.</summary>
    private static bool Over(Item i) => i.State == "info" && (DateTime.UtcNow - i.At > Stale || i.Until <= DateTime.Now);
    /// <summary>What stays hidden: a job as long as it is at work, a level until it starts again.</summary>
    private static string Hidden(Item i) => i.State == "info" ? $"{i.Name}|{i.Until?.Ticks}" : i.Name;
    internal static string Say(Item i) => i.Until is { } t ? $"{i.Text}  ·  {L.T("resets {0}", Search.When(t))}" : i.Text;
    /// <summary>One line, without characters that can't be seen or that turn the writing direction.</summary>
    internal static string Plain(string s)
    {
        var line = new string(s.Take(Longest * 4).Select(c => char.IsWhiteSpace(c) || char.IsControl(c) ? ' ' : c).Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim(); return line.Length > Longest ? line[..(Longest - 1)] + "…" : line;
    }
    private static bool Same(string a, string b) => a.Length > 0 && a.Equals(b, StringComparison.OrdinalIgnoreCase);
    private static string Program(IntPtr h) { Native.GetWindowThreadProcessId(h, out var pid); return Path.GetFileNameWithoutExtension(Native.ExePath(pid) ?? ""); }
    private static void Delete(string name) { try { File.Delete(Path.Combine(Folder, name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    /// <summary>Brings the program's window forward, the one used last. If it has none, only the message goes.</summary>
    public void Open(Item i) { if (i.App.Length > 0 && _app.Tracker.ByUse().Find(w => Same(i.App, Program(w.Handle))) is { } w) _app.Restore(w); if (i.State is not ("busy" or "info")) Drop(i); }
    /// <summary>One that is still at work stays hidden until it has something else to say.</summary>
    public void Drop(Item i) { if (i.State is "busy" or "info") _hidden.Add(Hidden(i)); else Delete(i.Name); if (Items.RemoveAll(x => x.Name == i.Name) > 0) _changed(); }
    private void Seen() { if (Items.Count == 0 || Items.All(i => i.State is "busy" or "info" || i.App.Length == 0)) return; string front = Program(_app.Tracker.Foreground); foreach (var i in Items.Where(i => i.State is not ("busy" or "info") && Same(i.App, front)).ToList()) Drop(i); }
    private void Expire() { if (Items.Any(i => DateTime.UtcNow - i.At > Old || Over(i))) Read(); }
    public static string Glyph(Item i) => i.State switch { "wait" => "\uE897", "done" => "\uE73E", "fail" => "\uE783", "hold" => "\uE769", "info" => "\uE9D9", _ => "\uE756" };
    public void Dispose() { _closed = true; _soon.Stop(); _watch?.Dispose(); _app.Status.Minute -= Expire; _app.Tracker.ForegroundChanged -= Seen; Items = new(); }
}

internal sealed partial class IslandWindow
{
    private static Brush Tone(Signals.Item i) => i.State switch { "wait" or "hold" => Orange, "done" => Green, "fail" => Red, "info" => i.Progress switch { >= 95 => Red, >= 80 => Orange, _ => Blue }, _ => Blue };
    private View Job(bool level = false)
    {
        var icon = Ui.Glyph("", 12); var ring = new Ring(13); var text = Line(12, 170); text.Margin = new Thickness(6, 0, 0, 1); var more = Line(12, 40, "SubText"); more.Margin = new Thickness(7, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), icon, ring, text, more), Fill = () => { if ((level ? _state.Fullest : _state.Jobs?.FirstOrDefault()) is not { } i) return; Set(icon, Signals.Glyph(i)); icon.Foreground = Tone(i); ring.Set((i.Progress ?? 0) / 100, Tone(i)); ring.Visibility = i.Progress != null ? Visibility.Visible : Visibility.Collapsed; icon.Visibility = i.Progress != null ? Visibility.Collapsed : Visibility.Visible; Set(text, i.Text); Set(more, i.Progress is { } p ? $"{p}%" : ""); more.Visibility = more.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } };
    }
    private View JobOpen(bool level = false)
    {
        List<Signals.Item> Told() => (level ? _state.Levels : _state.Jobs) ?? new(); const double Long = 330; var rows = new StackPanel { Width = Long, Margin = new Thickness(12, 11, 12, 9) }; string had = ""; var fills = new List<Action<Signals.Item>>();
        return new View { Root = rows, Fill = () =>
        {
            var all = Told().Take(4).ToList(); string now = string.Join("|", all.Select(i => i.Name)); // the rows stay while only their contents change, or a click could miss
            if (now != had) { had = now; rows.Children.Clear(); fills.Clear(); foreach (var i in all) rows.Children.Add(One(i.Name)); }
            for (int n = 0; n < all.Count; n++) fills[n](all[n]);
        } };
        UIElement One(string name)
        {
            Signals.Item? Now() => Told().Find(i => i.Name == name);
            var icon = Ui.Glyph("", 14); icon.Margin = new Thickness(0, 0, 10, 0); var text = Line(13, 200); text.HorizontalAlignment = HorizontalAlignment.Left; var part = Line(12, 44, "SubText"); part.Margin = new Thickness(8, 0, 0, 0);
            var fill = new Border { CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left }; var track = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Child = fill, Margin = new Thickness(24, 5, 0, 1) }.Themed(Border.BackgroundProperty, "Track");
            var line = new DockPanel(); DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(part, Dock.Right); line.Children.Add(icon); line.Children.Add(part); line.Children.Add(text);
            var open = Ui.Button(new StackPanel { Children = { line, track } }, () => { if (Now() is { } i) _state.OpenJob(i); }, new Thickness(8, 6, 8, 6), 12); open.Width = Long - 34; open.HorizontalAlignment = HorizontalAlignment.Left;
            var shut = Do("\uE711", 10, "Hide", () => { if (Now() is { } i) _state.DropJob(i); }); shut.HorizontalAlignment = HorizontalAlignment.Right; shut.VerticalAlignment = VerticalAlignment.Center;
            fills.Add(i => { Set(icon, Signals.Glyph(i)); icon.Foreground = fill.Background = Tone(i); string say = Signals.Say(i); Set(text, say); AutomationProperties.SetName(open, say); Set(part, i.Progress is { } p ? $"{p}%" : ""); track.Visibility = i.Progress != null ? Visibility.Visible : Visibility.Collapsed; fill.Width = (Long - 34 - 16 - 24) * (i.Progress ?? 0) / 100; });
            return new Grid { Children = { open, shut } };
        }
    }
}
