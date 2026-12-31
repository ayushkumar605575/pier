using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

/// <summary>The order of the symbols on the right of the top bar. Only a list of keys in the settings; the bar moves what it already has, and nothing runs for it.</summary>
internal static class BarSymbols
{
    /// <summary>Every symbol, in the standard order.</summary>
    internal static readonly (string Key, string Name, string Glyph)[] All =
    {
        ("song", "Music", "\uE8D6"), ("speed", "Network speed", "\uE8CB"), ("meters", "CPU and memory use", "\uE9D9"), ("focus", "Focus timer", "\uE916"), ("time", "Screen time", Wellbeing.Glyph), ("spaces", "Workspaces", "\uE7C4"), ("tray", "Tray icons", "\uE70D"),
        ("awake", "Keep the PC awake", Awake.Glyph), ("eject", "Eject a disk", "\uF847"), ("keys", "Keyboard language", "\uE765"), ("use", "Microphone, camera or location in use", "\uEA18"), ("volume", "Volume", "\uE767"), ("network", "Network", "\uE701"),
        ("battery", "Battery", "\uE83F"), ("devices", "Batteries of devices", "\uE7F6"), ("search", "Search", "\uE721"), ("quick", "Quick settings", "\uE9E9"), ("clock", "Clock", "\uE823"),
    };

    /// <summary>All of them in the order of the user. One that the list doesn't know, because it is newer, comes after the one it follows in the standard order.</summary>
    internal static List<string> Of(IEnumerable<string> saved) => Of(saved, All.Select(a => a.Key).ToArray());
    /// <param name="standard">The keys there are, in the standard order.</param><param name="own">Is this one that the user added?</param>
    internal static List<string> Of(IEnumerable<string> saved, string[] standard, Func<string, bool>? own = null)
    {
        var order = saved.Where(k => standard.Contains(k) || own?.Invoke(k) == true).Distinct().ToList(); if (order.Count == 0) return standard.ToList();
        for (int i = 0; i < standard.Length; i++) if (!order.Contains(standard[i])) order.Insert(i == 0 ? 0 : order.IndexOf(standard[i - 1]) + 1, standard[i]);
        return order;
    }
    /// <summary>What is kept: nothing for the standard order, so that a later change of that still reaches the user.</summary>
    internal static List<string> Kept(IEnumerable<string> order) { var o = Of(order); return o.SequenceEqual(All.Select(a => a.Key)) ? new() : o; }
}

public sealed partial class TopBarWindow
{
    private readonly BarRow _right = new() { Margin = new Thickness(0, 2, 8, 2) }; private readonly Dictionary<string, List<UIElement>> _symbols = new();
    private void Put(string key, UIElement e) { if (!_symbols.TryGetValue(key, out var all)) _symbols[key] = all = new(); all.Add(e); _right.Kind(e, key); }
    /// <summary>Puts the symbols in the order of the settings. Only those that stand elsewhere are moved.</summary>
    internal void Arrange()
    {
        int i = 0; foreach (var key in BarSymbols.Of(_app.Settings.BarOrder)) if (_symbols.TryGetValue(key, out var all)) foreach (var e in all)
        {
            if (i >= _right.Children.Count || _right.Children[i] != e) { _right.Children.Remove(e); _right.Children.Insert(i, e); } i++;
        }
    }
    /// <summary>Can this symbol be seen now?</summary>
    internal bool Shows(string key) => _symbols.TryGetValue(key, out var all) && all.Any(e => e.Visibility == Visibility.Visible && e is not Panel { Children.Count: 0 });
}

public sealed partial class SettingsWindow
{
    private List<string>? _order; // moved in the list, but not applied yet. Kept here, because the page may be drawn again meanwhile
    /// <summary>The symbols of the top bar, to be dragged or moved with the arrows. The bar follows only with "Apply".</summary>
    private void OrderList()
    {
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent }; var hints = new List<(string Key, TextBlock Text)>(); var order = _order ?? BarSymbols.Of(S.BarOrder); Button apply = null!, reset = null!;
        void Tell() { bool news = !order.SequenceEqual(BarSymbols.Of(S.BarOrder)); _order = news ? order : null; apply.IsEnabled = news; reset.IsEnabled = BarSymbols.Kept(order).Count > 0; }
        void Look() { foreach (var (key, text) in hints) text.Visibility = _app.BarShows(key) ? Visibility.Collapsed : Visibility.Visible; }
        void Fill()
        {
            hints.Clear(); Lines(list, order, key => BarSymbols.All.First(a => a.Key == key) is var (_, name, glyph) ? (L.T(name), Ui.Glyph(glyph, 14)) : default, key =>
            {
                var hint = Ui.Label("Not in the bar now", 11.5, "SubText"); hint.Margin = new Thickness(14, 0, 10, 0); hint.HorizontalAlignment = HorizontalAlignment.Right; hint.TextTrimming = TextTrimming.CharacterEllipsis; hints.Add((key, hint)); return hint; // in a narrow window the name comes first
            }, Tell); Look();
        }
        apply = Choice("Apply", () => { S.BarOrder = BarSymbols.Kept(order); _app.ArrangeBars(); Tell(); Look(); }); reset = Choice("Standard order", () => { order.Clear(); order.AddRange(BarSymbols.Of(Array.Empty<string>())); Fill(); Tell(); });
        Fill(); Line(list); Line(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 14, 8), Children = { reset, apply } }); Tell();
        list.IsVisibleChanged += (_, _) => { if (list.IsVisible) Look(); }; list.MouseEnter += (_, _) => Look(); // symbols come and go by themselves
    }
    /// <summary>Lines that are dragged or moved with their arrows; the list of keys goes along.</summary>
    /// <param name="beside">What stands at the right of the name.</param><param name="more">What stands after the arrows.</param>
    private void Lines(StackPanel list, List<string> order, Func<string, (string Said, FrameworkElement Icon)> of, Func<string, FrameworkElement>? beside, Action moved, Func<string, FrameworkElement[]>? more = null)
    {
        var arrows = new Dictionary<string, (Border Up, Border Down)>(); long scrolled = 0;
        // The others make room, and the line itself stays in the list: taken out, it would lose the mouse and the keyboard.
        void Move(string key, int to)
        {
            int from = order.IndexOf(key); to = Math.Clamp(to, 0, order.Count - 1); if (from == to) return;
            for (int step = Math.Sign(to - from); from != to; from += step) { var other = list.Children[from + step]; list.Children.RemoveAt(from + step); list.Children.Insert(from, other); order[from] = order[from + step]; order[from + step] = key; }
            Ends(); moved(); ((FrameworkElement)list.Children[to]).BringIntoView();
        }
        list.Children.Clear();
        foreach (var key in order)
        {
            var (said, icon) = of(key);
            Border Arrow(string sign, int by, string what)
            {
                Border b = null!; b = Ui.Button(Ui.Glyph(sign, 11), () => Step(by), new Thickness(8, 6, 8, 6)); b.Focusable = true; b.ToolTip = L.T(what); AutomationProperties.SetName(b, L.T(what) + ": " + said);
                b.KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Step(by); } }; return b;
                void Step(int n) { Move(key, order.IndexOf(key) + n); UIElementAutomationPeer.FromElement(b)?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, $"{said}, {order.IndexOf(key) + 1} / {order.Count}", "order"); }
            }
            var up = Arrow("\uE70E", -1, "Move up"); var down = Arrow("\uE70D", 1, "Move down"); arrows[key] = (up, down);
            var grip = Ui.Glyph("\uE76F", 12); grip.Opacity = 0.45; grip.Width = 26; icon.Width = 20; var pic = new Border { Child = icon, Width = 30, HorizontalAlignment = HorizontalAlignment.Left }; icon.HorizontalAlignment = HorizontalAlignment.Left; var hint = beside?.Invoke(key) ?? new FrameworkElement();
            var ends = new StackPanel { Orientation = Orientation.Horizontal, Children = { up, down } }; if (more != null) foreach (var x in more(key)) ends.Children.Add(x); DockPanel.SetDock(ends, Dock.Right); var title = Ui.Label("", 13); title.Text = said; title.ToolTip = more == null ? null : said; title.TextTrimming = TextTrimming.CharacterEllipsis; foreach (var x in new FrameworkElement[] { grip, pic, title }) DockPanel.SetDock(x, Dock.Left);
            var line = new Border { Child = new DockPanel { Children = { ends, grip, pic, title, hint } }, Padding = new Thickness(12, 2, 8, 2), Margin = new Thickness(4, 0, 4, 0), CornerRadius = Looks.R(6), Background = Brushes.Transparent, Cursor = Cursors.SizeNS }; list.Children.Add(line); ends.Cursor = Cursors.Arrow;
            line.MouseLeftButtonDown += (_, e) => { if (ends.IsMouseOver) return; e.Handled = true; if (line.CaptureMouse()) { line.SetResourceReference(Border.BackgroundProperty, "Hover"); } };
            line.MouseMove += (_, e) => { if (!line.IsMouseCaptured) return; double at0 = e.GetPosition(_scroll).Y; if (at0 < 0 || at0 > _scroll.ActualHeight) { if (Environment.TickCount64 - scrolled < 60) return; scrolled = Environment.TickCount64; } /* beyond the edge the page scrolls along, line by line */ double y = e.GetPosition(list).Y, h = line.ActualHeight; int at = order.IndexOf(key); double top = line.TranslatePoint(new Point(), list).Y; if (y < top || y >= top + h) Move(key, at + (int)Math.Floor((y - top) / h)); };
            line.MouseLeftButtonUp += (_, _) => line.ReleaseMouseCapture();
            line.LostMouseCapture += (_, _) => line.Background = Brushes.Transparent;
        }
        Ends();
        void Ends() { for (int i = 0; i < order.Count; i++) { var (up, down) = arrows[order[i]]; up.Opacity = i == 0 ? 0.3 : 1; down.Opacity = i == order.Count - 1 ? 0.3 : 1; } }
    }
}
