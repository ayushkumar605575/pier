using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The search box above the pages of Settings. When it is first used, every page is drawn once out of sight, with a copy of the settings in which all switches are on, so that
/// it also finds what shows only after something else is turned on. Only the words are kept, and they go with the window.
/// </summary>
public sealed partial class SettingsWindow
{
    /// <summary>One thing to find. More: its choices. Known: the same in English, for somebody who knows it that way.</summary>
    private sealed record Hit(int Page, string Head, string Text, string Known, string More, bool Long);
    private List<Hit>? _index; private bool _listing; private Settings? _pretend; private int _listed, _open; private string _under = "";
    private TextBox _find = null!; private bool _finding;
    private const int Most = 30;

    private FrameworkElement FindBox()
    {
        _find = new TextBox { Width = double.NaN, Height = 32, TextAlignment = TextAlignment.Left, Padding = new Thickness(15, 0, 4, 0) /* counts twice: in the box and in its style */, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 60 }; AutomationProperties.SetName(_find, L.T("Search settings"));
        var glass = Ui.Glyph("\uE721", 13); glass.Margin = new Thickness(10, 0, 0, 0); glass.HorizontalAlignment = HorizontalAlignment.Left; glass.VerticalAlignment = VerticalAlignment.Center; glass.Opacity = 0.6; glass.IsHitTestVisible = false;
        var hint = Ui.Label("Search settings", 13, "SubText"); hint.Margin = new Thickness(32, 0, 8, 1); hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; hint.TextTrimming = TextTrimming.CharacterEllipsis;
        _find.GotKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, MakeIndex); // before the first letter
        _find.TextChanged += (_, _) => { hint.Visibility = _find.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; Find(); };
        _find.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _find.Text.Length > 0) { _find.Text = ""; e.Handled = true; }
            else if (_finding && e.Key is Key.Enter or Key.Down && Buttons(_scroll.Content as DependencyObject).FirstOrDefault() is { } first) { e.Handled = true; if (e.Key == Key.Enter) first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); else first.Focus(); }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox { Tag: KeyOf } /* a box that takes a shortcut key */) { _find.Focus(); _find.SelectAll(); e.Handled = true; } };
        return new Grid { Margin = new Thickness(0, 0, 0, 10), Children = { _find, glass, hint } };
    }
    private static IEnumerable<Button> Buttons(DependencyObject? o) => o == null ? Enumerable.Empty<Button>() : o is Button b ? new[] { b } : LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().SelectMany(Buttons);

    // ---- what there is -------------------------------------------------------------------------------------

    /// <summary>Called by everything that puts a line on a page.</summary>
    private void Listed(string text, string more = "", bool isLong = false, bool head = false)
    {
        if (!_listing) return; if (head) _under = L.T(text); _index!.Add(new Hit(_listed, head ? "" : _under, L.T(text), text, more, isLong));
    }
    private void MakeIndex()
    {
        if (_index != null) return; _index = new(); var (page, card, ready) = (_page, _card, _ready); _pretend = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(_app.Settings)) ?? new(); _listing = true; _ready = false; // nothing drawn here is ever clicked, so nothing is saved
        string[] real = { nameof(Settings.PointerFollows), nameof(Settings.AllMonitors), nameof(Settings.DockOwn) }; // these would show what needs a second screen
        foreach (var p in typeof(Settings).GetProperties().Where(p => p.PropertyType == typeof(bool) && p.CanWrite && !real.Contains(p.Name) && p.GetMethod?.IsStatic == false)) p.SetValue(_pretend, true);
        if (_pretend.StageKeys.Length == 0) _pretend.StageKeys = StageKeys.All.First(k => k.Length > 0); _pretend.StageStrip = "auto";
        try { for (_listed = 0; _listed < _pages.Count; _listed++) { _under = ""; _index.Add(new Hit(_listed, "", L.T(_pages[_listed].Name), _pages[_listed].Name, "", false)); Again(new StackPanel(), _pages[_listed].Fill); } }
        finally { (_page, _card, _ready) = (page, card, ready); _pretend = null; _listing = false; }
    }

    // ---- what fits -----------------------------------------------------------------------------------------

    private static int Fits(Hit h, string q)
    {
        const StringComparison C = StringComparison.CurrentCultureIgnoreCase; if (h.Long) return Starts(h.Text) ? 40 : 0;
        int s = Math.Max(Search.Score(h.Text, q), Search.Score(h.Known, q)); if (h.Head.Length == 0 && s >= 50) s += 5; /* a heading or a page */ return s > 0 ? s : Starts(h.More) ? 45 : 0;
        bool Starts(string t) { for (int i = 0; q.Length > 1 && (i = t.IndexOf(q, i, C)) >= 0; i++) if (i == 0 || !char.IsLetterOrDigit(t[i - 1]) || t[i] > '\u2E80' /* no spaces between words there */) return true; return false; }
    }
    private void Find()
    {
        string q = _find.Text.Trim(); if (q.Length == 0) { if (_finding) { _finding = false; ShowPage(); } return; }
        MakeIndex(); _finding = true; var fit = _index!.Select((h, i) => (h, i, s: Fits(h, q))).Where(x => x.s > 0).OrderByDescending(x => x.s).ThenBy(x => x.i).ToList(); if (fit.Count > 0 && fit[0].s >= 40) fit.RemoveAll(x => x.s < 40); /* a typo is forgiven only if nothing fits as it was typed */ var all = fit.Select(x => x.h).DistinctBy(h => (h.Page, h.Text)).Take(Most).ToList();
        var (page, card) = (_page, _card); _page = new StackPanel { Margin = new Thickness(28, 0, 24, 24), MaxWidth = 720 }; _card = null; var list = _page;
        foreach (var h in all)
        {
            var text = Ui.Label("", 13); text.Text = h.Long && h.Text.Length > 150 ? Around(h.Text, q) : h.Text; text.TextWrapping = TextWrapping.Wrap; var where = Ui.Label("", 11.5, "SubText"); string name = L.T(_pages[h.Page].Name); where.Text = h.Head.Length > 0 && h.Head != h.Text ? name + "  ›  " + h.Head : name; where.Margin = new Thickness(0, 2, 0, 0);
            var b = new Button { Style = (Style)FindResource("RowButton"), Content = new StackPanel { Children = { text, where } }, HorizontalContentAlignment = HorizontalAlignment.Left }; AutomationProperties.SetName(b, text.Text + ", " + where.Text); b.Click += (_, _) => Go(h); Line(b);
        }
        if (all.Count == 0) { var none = Ui.Label("Nothing found", 13, "SubText"); none.Margin = new Thickness(6, 4, 0, 0); list.Children.Add(none); }
        (_page, _card) = (page, card); _scroll.Content = list; _scroll.ScrollToTop(); _title.Text = L.T("Search results");
        static string Around(string t, string q) { int at = Math.Max(0, t.IndexOf(q, StringComparison.CurrentCultureIgnoreCase)), from = at < 60 ? 0 : t.LastIndexOf(' ', at - 50) + 1; string s = t[from..Math.Min(t.Length, from + 150)]; return (from > 0 ? "…" : "") + s + (from + 150 < t.Length ? "…" : ""); }
    }

    // ---- and the way there ---------------------------------------------------------------------------------

    private void Go(Hit h)
    {
        _finding = false; _find.Text = ""; _open = h.Page; if (_pages[h.Page].Tab.IsChecked != true) _pages[h.Page].Tab.IsChecked = true; else ShowPage();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var page = _pages[h.Page].Page; if (h.Head.Length == 0 && h.Text == L.T(_pages[h.Page].Name)) return; if ((At(page, h.Text) ?? (h.Head.Length > 0 ? At(page, h.Head) : null)) is not { } there || !there.IsDescendantOf(page)) return; // it shows only after something else is turned on: then its heading, where that switch is
            _scroll.UpdateLayout(); _scroll.ScrollToVerticalOffset(Math.Max(0, there.TransformToAncestor(page).Transform(default).Y - 110)); Light(there); Within(there)?.Focus();
        });
        static FrameworkElement? At(DependencyObject o, string text)
        {
            foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<FrameworkElement>()) { if (c is TextBlock t && t.Text == text) return t.Parent is DockPanel row ? row : t; if (c is Button { Content: string s } && s == text) return c; if (At(c, text) is { } x) return x; } return null;
        }
        static UIElement? Within(DependencyObject o) => o is Button b ? b : LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().Select(c => c is CheckBox or ComboBox or Slider or Button ? (UIElement)c : c is TextBlock ? null : Within(c)).FirstOrDefault(x => x != null);
    }
    /// <summary>The line lights up for a moment, so that the eye finds it.</summary>
    private void Light(FrameworkElement e)
    {
        var ink = (FindResource("Accent") as SolidColorBrush)?.Color ?? Colors.SteelBlue; var b = new SolidColorBrush(ink) { Opacity = 0.3 }; if (e is Panel p) p.Background = b; else if (e is TextBlock t) t.Background = b; else if (e is Control c) c.Background = b;
        var fade = new DoubleAnimation(0.3, 0, TimeSpan.FromSeconds(0.9)) { BeginTime = TimeSpan.FromSeconds(1.1) }; fade.Completed += (_, _) => { if (e is Panel p) p.Background = null; else if (e is TextBlock t) t.Background = null; }; b.BeginAnimation(Brush.OpacityProperty, fade.Paced());
    }
    /// <summary>For pictures: as if this had been typed.</summary>
    internal void PoseFind(string q, bool go) { _find.Text = q; if (go && Buttons(_scroll.Content as DependencyObject).FirstOrDefault() is { } b) b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
}
