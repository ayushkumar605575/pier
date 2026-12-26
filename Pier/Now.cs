using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pier;

/// <summary>One line of the user's own in the top bar, until it is ticked off. Kept in now.json, apart from the settings, so an exported profile never contains it.</summary>
internal static class NowLine
{
    private sealed class Line { public string Text { get; set; } = ""; public DateTime Since { get; set; } }
    public const string Glyph = "\uE73E"; private const int Most = 120; private static Line? _line; private static string FilePath => Path.Combine(Settings.Dir, "now.json");
    public static event Action? Changed;

    private static Line Get()
    {
        if (_line != null) return _line; try { _line = File.Exists(FilePath) ? JsonSerializer.Deserialize<Line>(File.ReadAllText(FilePath)) : null; } catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        _line ??= new(); _line.Text = Clean(_line.Text ?? ""); return _line;
    }
    private static string Clean(string s) { s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); return s.Length > Most ? s[..Most].TrimEnd() : s; }
    public static string Text => Get().Text;
    /// <summary>How long it has been there, such as "25 min".</summary>
    public static string Age => Get() is var l && l.Text.Length > 0 && (DateTime.Now - l.Since) is { TotalMinutes: >= 1 } t ? t.TotalDays >= 1 ? L.T("{0} d", (int)t.TotalDays) : Wellbeing.Text((int)t.TotalMinutes * 60) : "";

    public static void Set(string text, DateTime? since = null)
    {
        text = Clean(text); var old = Get(); if (text == old.Text) return; _line = new Line { Text = text, Since = since ?? (text.Length > 0 && old.Text.Length > 0 ? old.Since : DateTime.Now) };
        try { if (text.Length == 0) File.Delete(FilePath); else { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_line)); File.Move(FilePath + ".tmp", FilePath, true); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it is still in the bar until Pier closes
        Changed?.Invoke();
    }
    /// <summary>Ticked off. For a moment a click brings it back.</summary>
    public static void Done() { var l = Get(); if (l.Text.Length == 0) return; Set(""); Osd.Message(Glyph, L.T("Done: {0}. Click to undo.", l.Text), () => Set(l.Text, l.Since)); }
    /// <summary>Asks for the line. An empty one takes it away.</summary>
    public static void Ask() => new NameWindow("What I'm doing now", "One line for the top bar", Text, "It stays in the top bar until you tick it off. Leave it empty to take it away.", t => { Set(t); return true; }, Most).Show();
}

public sealed partial class TopBarWindow
{
    private Border? _nowBox; private readonly TextBlock _nowText = Ui.Label("", 12.5);
    private void AddNow(Panel left)
    {
        if (!_app.Settings.NowLine) return; _nowText.TextTrimming = TextTrimming.CharacterEllipsis; _nowText.MaxWidth = Math.Max(120, _mon.Bounds.Width / _mon.Scale * 0.2); // the middle belongs to the island
        var tick = Named(Ui.Button(Ui.Glyph("\uEA3A", 13), NowLine.Done, new Thickness(6, 2, 4, 2)), L.T("Done")); tick.ToolTip = L.T("Done");
        _nowBox = new Border { Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { tick, Ui.Button(_nowText, NowLine.Ask, new Thickness(3, 2, 7, 2)) } }, Margin = new Thickness(6, 0, 0, 0) };
        left.Children.Add(_nowBox); NowLine.Changed += ShowNow; Closed += (_, _) => NowLine.Changed -= ShowNow; ShowNow();
    }
    private void ShowNow()
    {
        if (_nowBox == null) return; string text = NowLine.Text, age = _app.Settings.NowTime ? NowLine.Age : ""; Set(_nowText, age.Length > 0 ? age + "  ·  " + text : text); _nowText.ToolTip = text; AutomationProperties.SetName(_nowText, text); _nowBox.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
