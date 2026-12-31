using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pier;

/// <summary>A short list of what is to be done. The texts are private: only in todo.json, never in the settings, a profile, a log or crash.txt. What is ticked off is in memory only, until the island closes.</summary>
internal static class Todo
{
    public sealed class Item { public string Text = ""; public bool Done; }
    public const string Glyph = "\uE9D5"; private const int Longest = 120, Most = 100; private static List<Item>? _all; private static string FilePath => Path.Combine(Settings.Dir, "todo.json");
    public static event Action? Changed;

    /// <summary>Null if the file is there but can't be read just now. Nothing is written then, so nothing is lost.</summary>
    private static List<Item>? Get()
    {
        if (_all != null) return _all;
        try { return _all = File.Exists(FilePath) ? Read(File.ReadAllText(FilePath)) : new(); }
        catch (JsonException) { try { File.Copy(FilePath, FilePath + ".bad", true); return _all = new(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    internal static List<Item> Read(string json) => (JsonSerializer.Deserialize<List<string?>>(json) ?? new()).Select(t => Clean(t ?? "")).Where(t => t.Length > 0).Take(Most).Select(t => new Item { Text = t }).ToList();
    internal static string Clean(string s) { s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); return s.Length > Longest ? s[..Longest].TrimEnd() : s; }
    public static IReadOnlyList<Item> All => Get() ?? (IReadOnlyList<Item>)Array.Empty<Item>(); public static int Left => All.Count(i => !i.Done);

    public static void Add(string text)
    {
        text = Clean(text); if (text.Length == 0) return; if (Get() is not { } all) { Osd.Message("\uE783", L.T("The note couldn't be saved"), null); return; }
        if (all.Count >= Most) { Osd.Message("\uE783", L.T("The list can hold up to {0} things", Most), null); return; } all.Add(new Item { Text = text }); if (Save()) Osd.Message(Glyph, L.T("On your to-do list"), null); // not the text: others may see the screen
    }
    /// <summary>Ticks it off, or takes that back.</summary>
    public static void Tick(Item i) { i.Done = !i.Done; Save(); }
    /// <summary>The island has closed: what was ticked off goes.</summary>
    public static void Tidy() { if (_all?.RemoveAll(i => i.Done) > 0) Changed?.Invoke(); }
    private static bool Save()
    {
        bool done = true;
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_all!.Where(i => !i.Done).Select(i => i.Text))); File.Move(FilePath + ".tmp", FilePath, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { done = false; Osd.Message("\uE783", L.T("The note couldn't be saved"), null); } // it is still there until Pier closes
        Changed?.Invoke(); return done;
    }
    public static void Ask() => new NameWindow("Add to my to-do list", "What needs to be done", "", "It stays in the island until you tick it off, also after a restart.", t => { Add(t); return true; }, Longest).Show();
    internal static void Demo(params string[] all) { _all = all.Select((t, n) => new Item { Text = t, Done = n == 1 }).ToList(); Changed?.Invoke(); }
}

internal sealed partial class IslandWindow
{
    private const int MostTodo = 6;
    /// <summary>Only how many: the texts are for the open island.</summary>
    private View TodoSmall() { var text = Line(12, 120); text.Margin = new Thickness(6, 0, 0, 1); return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("todo", 12), text), Fill = () => Set(text, L.T("{0} to do", Todo.Left)) }; }
    private View TodoOpen()
    {
        const double Long = 330; var rows = new StackPanel { Width = Long }; var more = Line(12, Long - 40, "SubText"); more.Margin = new Thickness(40, 2, 0, 2); more.HorizontalAlignment = HorizontalAlignment.Left; List<Todo.Item> had = new(); var fills = new List<Action>();
        var plus = Ui.Glyph("\uE710", 12); plus.Width = 20; plus.TextAlignment = TextAlignment.Center; var word = Ui.Label("Add…", 13, "SubText"); word.Margin = new Thickness(12, 0, 0, 1); var add = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { plus, word } }, Todo.Ask, new Thickness(8, 6, 8, 6), 12); add.ToolTip = L.T("Or type it in Launchpad, for example: todo Buy milk"); AutomationProperties.SetName(add, L.T("Add to my to-do list"));
        return new View { Root = new StackPanel { Margin = new Thickness(12, 9, 12, 5), Children = { rows, more, add } }, Fill = () =>
        {
            var now = Todo.All.Take(MostTodo).ToList(); if (!now.SequenceEqual(had)) { had = now; rows.Children.Clear(); fills.Clear(); foreach (var i in now) rows.Children.Add(One(i)); } // the rows stay while only their marks change, or a click could miss
            foreach (var f in fills) f(); int rest = Todo.All.Count - now.Count; Set(more, rest > 0 ? L.T("{0} more", rest) : ""); more.Visibility = rest > 0 ? Visibility.Visible : Visibility.Collapsed;
        } };
        Border One(Todo.Item i)
        {
            var tick = Ui.Glyph("\uE73E", 11); tick.HorizontalAlignment = HorizontalAlignment.Center; tick.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent"); var ring = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.6), Child = tick }.Themed(Border.BorderBrushProperty, "Accent");
            var text = Line(13.5, Long - 56); text.Text = i.Text; text.Margin = new Thickness(12, 0, 0, 1); var b = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { ring, text } }, () => Todo.Tick(i), new Thickness(8, 6, 8, 6), 12); b.ToolTip = i.Text.Length > 44 ? i.Text : null;
            fills.Add(() => { tick.Visibility = i.Done ? Visibility.Visible : Visibility.Hidden; if (i.Done) ring.SetResourceReference(Border.BackgroundProperty, "Accent"); else ring.Background = Faint; text.TextDecorations = i.Done ? TextDecorations.Strikethrough : null; text.Opacity = i.Done ? 0.5 : 1; AutomationProperties.SetName(b, i.Done ? L.T("Done") + ": " + i.Text : i.Text); });
            return b;
        }
    }
}
