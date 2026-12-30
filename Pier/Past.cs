using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Pier;

/// <summary>
/// The last changes made in Settings, to take them back. Each step holds only the values that changed, before and after, in memory until Pier ends. It looks when something was saved while Settings
/// is open, so it costs nothing otherwise, and a value that was changed elsewhere since is left alone.
/// </summary>
internal sealed class Past
{
    internal sealed class Step { public string Name = ""; public long At; public readonly Dictionary<(int Of, string Value), (string Before, string After)> Values = new(); }
    /// <summary>The settings or the rules of screen time were saved.</summary>
    public static Action? Written;
    private const int Most = 50; private readonly Func<object>[] _of; private Dictionary<(int, string), string>? _seen; private readonly List<Step> _back = new(), _forth = new();
    /// <param name="of">What is watched: objects whose public properties are the values.</param>
    public Past(params Func<object>[] of) => _of = of;

    /// <summary>What Pier notes itself: the user's own Windows settings while they are borrowed, and what isn't chosen in Settings.</summary>
    private static bool Own(string name) => name.StartsWith("Saved", StringComparison.Ordinal) || name is nameof(Settings.Profile) or nameof(Settings.ProfileScreens) or nameof(Settings.ThemeSet) or nameof(Settings.ThemeAt) or nameof(Settings.HintNos) or nameof(Settings.DockScreens) or nameof(Settings.WallColour) or nameof(WellRules.Extra) or nameof(WellRules.ExtraDay);
    private static IEnumerable<PropertyInfo> Of(object o) => o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.CanWrite && !Own(p.Name));
    private Dictionary<(int, string), string> Read() { var all = new Dictionary<(int, string), string>(); for (int i = 0; i < _of.Length; i++) { var o = _of[i](); foreach (var p in Of(o)) all[(i, p.Name)] = JsonSerializer.Serialize(p.GetValue(o), p.PropertyType); } return all; }

    public string? Undoes => _back.Count > 0 ? _back[^1].Name : null; public string? Redoes => _forth.Count > 0 ? _forth[^1].Name : null;
    /// <summary>Settings was opened.</summary>
    public void Start() => _seen = Read();
    /// <summary>Settings was closed. The steps stay.</summary>
    public void Rest() => _seen = null;
    /// <summary>Another profile has other settings.</summary>
    public void Clear() { _back.Clear(); _forth.Clear(); if (_seen != null) Start(); }

    /// <summary>Notes what has changed since the last look.</summary>
    /// <param name="name">What the user changed, or null if it wasn't the user.</param>
    /// <returns>True if there is a new step.</returns>
    public bool Look(string? name, long now)
    {
        if (_seen == null) return false; var was = _seen; _seen = Read(); if (name == null) return false; var step = new Step { Name = name, At = now }; foreach (var (k, v) in _seen) if (was.TryGetValue(k, out var old) && old != v) step.Values[k] = (old, v);
        if (step.Values.Count == 0) return false; _forth.Clear();
        if (_back.Count > 0 && _back[^1] is var last && last.Name == name && now - last.At < 2000 && last.Values.Keys.ToHashSet().SetEquals(step.Values.Keys)) { foreach (var (k, v) in step.Values) last.Values[k] = (last.Values[k].Before, v.After); last.At = now; if (last.Values.All(v => v.Value.Before == v.Value.After)) _back.Remove(last); return true; } // a slider that is still being moved
        _back.Add(step); if (_back.Count > Most) _back.RemoveAt(0); return true;
    }
    /// <summary>The last step taken back or repeated touched the rules of screen time.</summary>
    public bool Ruled { get; private set; }
    public string? Undo() => Go(_back, _forth, false);
    public string? Redo() => Go(_forth, _back, true);
    private string? Go(List<Step> from, List<Step> to, bool forth)
    {
        while (from.Count > 0)
        {
            var s = from[^1]; from.RemoveAt(from.Count - 1); bool any = false;
            foreach (var ((of, name), (before, after)) in s.Values)
            {
                var o = _of[of](); var p = Of(o).FirstOrDefault(p => p.Name == name); if (p == null || JsonSerializer.Serialize(p.GetValue(o), p.PropertyType) != (forth ? before : after)) continue; p.SetValue(o, JsonSerializer.Deserialize(forth ? after : before, p.PropertyType)); any = true;
            }
            if (!any) continue; Ruled = s.Values.Keys.Any(k => k.Of == 1); s.At = 0; to.Add(s); if (_seen != null) Start(); return s.Name;
        }
        return null;
    }
}

public sealed partial class SettingsWindow
{
    private static Settings? _fresh; private static readonly WellRules _rules = new(); private string _touched = ""; private long _touchedAt; private readonly StackPanel _steps = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 24, 0) }; private Border _undo = null!, _redo = null!;
    private void Touch(string t) { if (_listing || t.Length == 0) return; _touched = t; _touchedAt = Environment.TickCount64; }

    /// <summary>The arrows beside the title, there only while they can do something.</summary>
    private void Steps()
    {
        Border Arrow(string glyph, Action act) { var b = Ui.Button(Ui.Glyph(glyph, 14), act, new Thickness(9, 7, 9, 7), 6); b.Focusable = true; b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; act(); } }; _steps.Children.Add(b); return b; }
        _undo = Arrow("\uE7A7", () => Step(false)); _redo = Arrow("\uE7A6", () => Step(true)); _app.Past.Start(); Past.Written = Saved; Closed += (_, _) => { Past.Written = null; _app.Past.Rest(); };
        PreviewKeyDown += (_, e) => { if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y) || Keyboard.FocusedElement is TextBox) return; e.Handled = true; Step(e.Key == Key.Y); }; Arrows();
    }
    private void Saved() { if (_app.Past.Look(IsActive || Environment.TickCount64 - _touchedAt < 2500 ? _touched.Length > 0 ? _touched : L.T(_pages[_open].Name) : null, Environment.TickCount64)) Arrows(); }
    private void Arrows()
    {
        void Show(Border b, string? what, string text, string keys) { b.Visibility = what == null ? Visibility.Collapsed : Visibility.Visible; if (what == null) return; string t = L.T(text) + ": " + what; b.ToolTip = t + "  (" + keys + ")"; AutomationProperties.SetName(b, t); }
        Show(_undo, _app.Past.Undoes, "Undo", "Ctrl+Z"); Show(_redo, _app.Past.Redoes, "Redo", "Ctrl+Y");
    }
    private void Step(bool forth)
    {
        if (_app.Past.Look(_touched, Environment.TickCount64)) Arrows(); /* a change that isn't saved yet */ var name = forth ? _app.Past.Redo() : _app.Past.Undo(); Arrows(); if (name == null) return; _touched = "";
        _app.ApplySettings(); if (_app.Past.Ruled) W.Edited(); double at = _scroll.VerticalOffset; _order = null; _index = null; foreach (var p in _pages) p.Page.Children.Clear(); if (_finding) return; _scroll.Content = null; ShowPage(); _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(at);
    }

    /// <summary>The standard value of what a control shows, found through the words with which its page asks for it, such as "S.IconSize". Null for what has none.</summary>
    internal static object? Standard(string from)
    {
        var m = Regex.Match(from, @"^(?:Math\.Round\((?<o>S)\.(?<n>\w+) \* (?<by>\d+)\)|(?<o>S|r)\.(?<n>\w+)(?<text>\.ToString\(\))?(?: \? ""(?<yes>\w*)"" : ""(?<no>\w*)"")?)$"); if (!m.Success) return null;
        object of = m.Groups["o"].Value == "S" ? _fresh ??= Settings.Standard() : _rules; if (of.GetType().GetProperty(m.Groups["n"].Value)?.GetValue(of) is not { } v) return null;
        if (m.Groups["by"].Success) return v is double d ? Math.Round(d * int.Parse(m.Groups["by"].Value, CultureInfo.InvariantCulture)) : null; if (m.Groups["yes"].Success) return v is bool b ? m.Groups[b ? "yes" : "no"].Value : null; return m.Groups["text"].Success ? v.ToString() : v;
    }
    /// <summary>A small arrow beside a control that isn't at its standard. It is set back through the control itself, so whatever a change asks or does happens here, too.</summary>
    /// <param name="is">Is it at the standard now?</param>
    private FrameworkElement? Back(string t, string standard, Func<bool> @is, Action back, out Action look)
    {
        look = () => { }; if (_listing) return null; var b = Ui.Button(Ui.Glyph("\uE72C", 11), () => { Touch(L.T(t)); back(); }, new Thickness(7, 6, 7, 6), 6); b.Opacity = 0.7; b.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(0, 0, 6, 0); b.Focusable = true; b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Touch(L.T(t)); back(); } };
        string says = L.T("Back to standard: {0}", standard); b.ToolTip = says; AutomationProperties.SetName(b, L.T(t) + ", " + says); look = () => b.Visibility = @is() ? Visibility.Collapsed : Visibility.Visible; look(); return b;
    }
}
