using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

/// <summary>A row of thin bars, each with its label below and its value in a tooltip. Only plain elements, so themes and dark mode just work.</summary>
internal sealed class Bars : Grid
{
    public Bars(double height, double most, string top, IReadOnlyList<(string Label, double Value, string Tip)> all, int chosen = -1, Action<int>? click = null)
    {
        const double Foot = 18, Side = 44; Height = height + Foot;
        foreach (double at in new[] { 0, 0.5, 1 }) Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, Math.Round(height * (1 - at)), Side, 0) }.Themed(Border.BackgroundProperty, "Line"));
        var scale = Ui.Label("", 10.5, "SubText"); scale.Text = top; scale.HorizontalAlignment = HorizontalAlignment.Right; scale.VerticalAlignment = VerticalAlignment.Top; scale.Margin = new Thickness(0, -6, 0, 0); scale.MaxWidth = Side - 6; Children.Add(scale);
        var row = new Grid { Margin = new Thickness(0, 0, Side, 0) }; Children.Add(row);
        for (int i = 0; i < all.Count; i++)
        {
            int n = i; var (label, value, tip) = all[i]; row.ColumnDefinitions.Add(new ColumnDefinition()); double h = most <= 0 || value <= 0 ? 0 : Math.Max(2, Math.Min(1, value / most) * height);
            var bar = new Border { Height = h, MaxWidth = 26, Margin = new Thickness(all.Count > 12 ? 1.5 : 8, 0, all.Count > 12 ? 1.5 : 8, Foot), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(Math.Min(4, h), Math.Min(4, h), 0, 0), Opacity = chosen >= 0 && chosen != i ? 0.45 : 1 }.Themed(Border.BackgroundProperty, "Accent"); if (all.Count <= 12) bar.Width = 22;
            var text = Ui.Label("", 10.5, chosen == i ? "Text" : "SubText"); text.Text = label; text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Bottom; text.TextTrimming = TextTrimming.None; if (chosen == i) text.FontWeight = FontWeights.SemiBold;
            var cell = new Grid { Background = Brushes.Transparent, ToolTip = tip, Children = { bar, new Canvas { Height = 14, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Children = { text } } } }; // a canvas, so that a label may be wider than its bar
            text.SizeChanged += (_, _) => Canvas.SetLeft(text, -text.ActualWidth / 2); ToolTipService.SetInitialShowDelay(cell, 150); AutomationProperties.SetName(cell, tip); SetColumn(cell, i); row.Children.Add(cell);
            if (click != null) { cell.Cursor = Cursors.Hand; cell.MouseLeftButtonUp += (_, _) => click(n); }
        }
    }
    /// <summary>The hours of one day.</summary>
    public static Bars Hours(UseDay d, double height) => new(height, 3600, L.T("{0} min", 60), Enumerable.Range(0, 24).Select(h => (h % 6 == 0 ? DateTime.Today.AddHours(h).ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "%H" : "h tt") : "", (double)d.Hour(h), $"{DateTime.Today.AddHours(h):t} – {DateTime.Today.AddHours(h + 1):t}:  {Wellbeing.Text(d.Hour(h))}")).ToList());
}

/// <summary>
/// When each app was in use: a line for each app, with a bar from every start to its end. It shows the hours that were used, or two hours from close up.
/// </summary>
internal sealed class Timeline : Grid
{
    private const double Line = 26, Names = 150, Bar = 12; private const int Near = 7200;
    private readonly List<(string Id, AppUse Use)> _apps; private readonly int _from, _to; private readonly Canvas _plot = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand }; private readonly ToolTip _tip;

    public Timeline(List<(string Id, AppUse Use)> apps, int? near, Action<int> click, Action<Image, string> picture)
    {
        _apps = apps; if (near is { } n) (_from, _to) = (n, n + Near);
        else
        {
            _from = apps.Min(a => a.Use.Times.Min()) / 3600 * 3600; _to = (apps.Max(a => a.Use.Times.Max()) + 3599) / 3600 * 3600;
            if (_to - _from < 4 * 3600) { _to = Math.Min(86400, _from + 4 * 3600); _from = _to - 4 * 3600; }
        }
        Height = apps.Count * Line + 20; ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Names) }); ColumnDefinitions.Add(new ColumnDefinition()); SetColumn(_plot, 1); Children.Add(_plot);
        var names = new StackPanel(); Children.Add(names);
        foreach (var (id, use) in apps)
        {
            var im = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) }; picture(im, id); var name = Ui.Label("", 12.5); name.Text = use.Name; name.MaxWidth = Names - 36; var row = new StackPanel { Orientation = Orientation.Horizontal, Height = Line, Children = { im, name } };
            AutomationProperties.SetName(row, use.Name + ": " + string.Join(", ", use.Times.Chunk(2).Take(40).Select(t => Span(t[0], t[1])))); names.Children.Add(row);
        }
        _tip = new ToolTip { PlacementTarget = _plot, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative }; _plot.SizeChanged += (_, _) => Draw(); _plot.MouseMove += (_, e) => Tell(e.GetPosition(_plot)); _plot.MouseLeave += (_, _) => _tip.IsOpen = false; Unloaded += (_, _) => _tip.IsOpen = false;
        _plot.MouseLeftButtonUp += (_, e) => { _tip.IsOpen = false; int at = (int)(_from + e.GetPosition(_plot).X / _plot.ActualWidth * (_to - _from)); click(Math.Clamp((at - Near / 2 + 450) / 900 * 900, 0, 86400 - Near)); };
    }
    private static string Clock(int s) => DateTime.Today.AddSeconds(Math.Min(s, 86399)).ToString("t");
    private static string Span(int from, int to) => Clock(from) + " – " + Clock(to);
    private double X(double s) => (s - _from) / (_to - _from) * _plot.ActualWidth;

    private void Draw()
    {
        _plot.Children.Clear(); double w = _plot.ActualWidth, h = _apps.Count * Line; if (w < 40) return;
        int step = new[] { 900, 1800, 3600, 7200, 10800, 14400, 21600 }.First(s => s == 21600 || w * s / (_to - _from) >= 56);
        for (int t = (_from + step - 1) / step * step; t <= _to; t += step)
        {
            var line = new Border { Width = 1, Height = h }.Themed(Border.BackgroundProperty, "Line"); Canvas.SetLeft(line, Math.Min(w - 1, Math.Round(X(t)))); _plot.Children.Add(line);
            var text = Ui.Label("", 10.5, "SubText"); text.Text = DateTime.Today.AddSeconds(t).ToString("t"); text.TextTrimming = TextTrimming.None; text.Measure(new Size(200, 40)); Canvas.SetLeft(text, Math.Clamp(X(t) - text.DesiredSize.Width / 2, 0, w - text.DesiredSize.Width)); Canvas.SetTop(text, h + 4); _plot.Children.Add(text);
        }
        for (int i = 0; i < _apps.Count; i++)
        {
            var all = new GeometryGroup(); double left = double.NaN, right = 0, top = i * Line + (Line - Bar) / 2; void Put() { if (!double.IsNaN(left)) all.Children.Add(new RectangleGeometry(new Rect(left, top, Math.Max(2, right - left), Bar), 2, 2)); }
            foreach (var t in _apps[i].Use.Times.Chunk(2)) { if (t[1] <= _from || t[0] >= _to) continue; double a = X(Math.Max(t[0], _from)), b = X(Math.Min(t[1], _to)); if (!double.IsNaN(left) && a - right < 1) { right = Math.Max(right, b); continue; } Put(); left = a; right = b; } // a gap thinner than a pixel can't be seen anyway
            Put(); if (all.Children.Count == 0) continue; all.Freeze(); _plot.Children.Add(new System.Windows.Shapes.Path { Data = all, IsHitTestVisible = false }.Themed(System.Windows.Shapes.Shape.FillProperty, "Accent"));
        }
    }
    /// <summary>The bar under the pointer, or one within a few pixels of it.</summary>
    private void Tell(Point p)
    {
        int i = (int)(p.Y / Line); int[]? best = null; double far = 5; if (i >= 0 && i < _apps.Count) foreach (var t in _apps[i].Use.Times.Chunk(2)) { if (t[1] <= _from || t[0] >= _to) continue; double d = Math.Max(0, Math.Max(X(t[0]) - p.X, p.X - X(t[1]))); if (d < far) { far = d; best = t; } }
        if (best == null) { _tip.IsOpen = false; return; }
        int s = best[1] - best[0]; _tip.Content = $"{_apps[i].Use.Name}:  {Span(best[0], best[1])}  ·  {(s < 60 ? L.T("under a minute") : Wellbeing.Text((best[1] / 60 - best[0] / 60) * 60) /* as the times beside it say */)}"; _tip.HorizontalOffset = p.X + 12; _tip.VerticalOffset = (i + 1) * Line; _tip.IsOpen = true;
    }
}

public sealed partial class SettingsWindow
{
    private Wellbeing W => _app.Well; private DateTime _shown = DateTime.Today, _drawn = DateTime.Today;
    /// <summary>Draws a page again, after a choice that adds or removes lines.</summary>
    private void Again(StackPanel page, Action fill) { page.Children.Clear(); _page = page; _card = null; fill(); }
    private void Plain(FrameworkElement e) { _card = null; _page.Children.Add(e); }

    private async void Picture(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(20 * VisualTreeHelper.GetDpi(this).DpiScaleX));

    private void ScreenTimePage()
    {
        if (_shown == _drawn) _shown = DateTime.Today; _drawn = DateTime.Today; // a new day began meanwhile
        var page = _page; Check("Record how long each app is used", W.Rules.Record, v => { W.Rules.Record = v; _shown = DateTime.Today; Again(page, ScreenTimePage); }, W.Edited);
        Note(L.T("Pier notes when each app was in use, how often it was opened and how often you unlocked the PC. It never notes window titles or websites. Everything stays on this PC and is deleted after {0} days.", UseBook.Keep)); if (!W.Rules.Record) return;
        var box = new StackPanel(); Plain(box); bool all = false; (DateTime Day, int From)? near = null; Draw(); if (_ready) _scroll.ScrollToTop();

        void Draw()
        {
            box.Children.Clear(); var today = DateTime.Today; if (_shown > today) _shown = today; var d = W.Day(_shown); double total = _shown == today ? W.Total : d.Seconds;
            Button Step(string glyph, string name, int by) { var b = new Button { Content = new TextBlock { Text = glyph, FontFamily = Ui.Glyphs, FontSize = 11 }, Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(4, 0, 0, 0), IsEnabled = _shown.AddDays(by) <= today && _shown.AddDays(by) > today.AddDays(-UseBook.Keep) }; AutomationProperties.SetName(b, L.T(name)); b.Click += (_, _) => { _shown = _shown.AddDays(by); Draw(); }; return b; }
            var big = Ui.Label("", 30); big.Text = Wellbeing.Text(total); big.FontWeight = FontWeights.SemiBold; var when = Ui.Label("", 13, "SubText"); when.Text = (_shown == today ? L.T("Today") : _shown == today.AddDays(-1) ? L.T("Yesterday") : _shown.ToString("dddd, d MMMM")) + "  ·  " + L.T("Unlocked: {0}", d.Unlocks);
            var head = new DockPanel { Margin = new Thickness(4, 8, 0, 14) }; var steps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { Step("\uE76B", "Previous day", -1), Step("\uE76C", "Next day", 1) } }; DockPanel.SetDock(steps, Dock.Right); head.Children.Add(steps); head.Children.Add(new StackPanel { Children = { big, when } }); box.Children.Add(head);

            var first = _shown > today.AddDays(-7) ? today.AddDays(-6) : _shown.AddDays(-3); var week = Enumerable.Range(0, 7).Select(i => first.AddDays(i)).ToList(); var sums = week.Select(x => x == today ? W.Total : x > today ? 0 : W.Day(x).Seconds).ToList();
            double top = Math.Max(1, Math.Ceiling(sums.Max() / 3600)); if (top > 1 && top % 2 == 1) top++; // an even number, so that the middle line is a whole hour
            var used = sums.Where(s => s > 0).ToList(); var before = Enumerable.Range(1, 7).Select(i => (double)W.Day(first.AddDays(-i)).Seconds).Where(s => s > 0).ToList(); string average = used.Count == 0 ? "" : L.T("Average: {0} a day", Wellbeing.Text(used.Average()));
            if (used.Count > 0 && before.Count > 0) { int by = (int)Math.Round((used.Average() / before.Average() - 1) * 100); average += "  ·  " + (by == 0 ? L.T("the same as the 7 days before") : L.T(by > 0 ? "{0}% more than the 7 days before" : "{0}% less than the 7 days before", Math.Abs(by))); }
            box.Children.Add(Panel("7 days", average, new Bars(84, top * 3600, L.T("{0} h", top), week.Select((x, i) => (x.ToString("ddd"), sums[i], $"{x:dddd, d MMMM}:  {Wellbeing.Text(sums[i])}")).ToList(), week.IndexOf(_shown), i => { if (week[i] <= today) { _shown = week[i]; Draw(); } })));
            box.Children.Add(Panel("Through the day", "", Bars.Hours(d, 64)));
            if (d.Seconds > 0)
            {
                var lines = d.Apps.Where(a => a.Value.Times.Count > 0).OrderByDescending(a => a.Value.Seconds).Take(all ? int.MaxValue : 8).ToList(); int? close = near is { } n && n.Day == _shown ? n.From : null; FrameworkElement body;
                if (lines.Count > 0) body = new Timeline(lines.Select(a => (a.Key, a.Value)).ToList(), close, at => { near = close == null ? (_shown, at) : null; Draw(); }, (im, id) => { if (Catalog.Find(id) is { } a) Picture(im, a); });
                else { body = Ui.Label("No exact times were recorded on this day.", 12.5, "SubText"); body.Margin = new Thickness(0, 4, 0, 4); }
                box.Children.Add(Panel("Timeline", lines.Count == 0 ? "" : L.T(close == null ? "click for a closer look" : "click for the whole day"), body));
            }

            var rows = new StackPanel(); var apps = d.Apps.Where(a => a.Value.Seconds >= 60 || a.Value.Opened > 0).OrderByDescending(a => a.Value.Seconds).ToList(); double most = Math.Max(1, apps.Count > 0 ? apps[0].Value.Seconds : 1);
            if (apps.Count == 0) { var none = Ui.Label("Nothing recorded on this day.", 12.5, "SubText"); none.Margin = new Thickness(0, 4, 0, 4); rows.Children.Add(none); }
            foreach (var (id, u) in apps.Take(all ? int.MaxValue : 8))
            {
                var g = new Grid { Height = 32, ToolTip = $"{u.Name}:  {Wellbeing.Text(u.Seconds)}  ·  {L.T("Opened: {0}", u.Opened)}" }; foreach (var w in new[] { new GridLength(30), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(96), new GridLength(44) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w }); g.ColumnDefinitions[2].MaxWidth = 170; // in a narrow window half of the room stays for the name
                void Put(FrameworkElement e, int c) { Grid.SetColumn(e, c); g.Children.Add(e); } var pic = new Image { Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left }; if (Catalog.Find(id) is { } a) Picture(pic, a); Put(pic, 0);
                var name = Ui.Label("", 13); name.Text = u.Name; name.Margin = new Thickness(0, 0, 10, 0); Put(name, 1); var part = new Grid(); foreach (double x in new[] { u.Seconds / most, 1 - u.Seconds / most }) part.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, x), GridUnitType.Star) }); part.Children.Add(new Border { Height = 6, MinWidth = u.Seconds > 0 ? 3 : 0, CornerRadius = new CornerRadius(0, 3, 3, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Accent")); Put(part, 2);
                var time = Ui.Label("", 12.5); time.Text = Wellbeing.Text(u.Seconds); time.HorizontalAlignment = HorizontalAlignment.Right; Put(time, 3); var opened = Ui.Label("", 12, "SubText"); opened.Text = u.Opened + "×"; opened.HorizontalAlignment = HorizontalAlignment.Right; Put(opened, 4); AutomationProperties.SetName(g, (string)g.ToolTip); rows.Children.Add(g);
            }
            if (apps.Count > 8) { var more = new Button { Content = L.T(all ? "Show fewer" : "Show all"), Style = (Style)FindResource("RowButton"), Margin = new Thickness(-16, 2, -16, -6) }; more.Click += (_, _) => { all = !all; Draw(); }; rows.Children.Add(more); }
            box.Children.Add(Panel("Apps", L.T("time, and how often opened"), rows));
        }
        Border Panel(string title, string side, FrameworkElement body)
        {
            var t = Ui.Label(title, 13); t.FontWeight = FontWeights.SemiBold; var s = Ui.Label("", 12, "SubText"); s.Text = side; s.HorizontalAlignment = HorizontalAlignment.Right; var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) }; DockPanel.SetDock(t, Dock.Left); head.Children.Add(t); head.Children.Add(s);
            return new Border { Child = new StackPanel { Children = { head, body } }, Padding = new Thickness(16, 12, 16, 12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10) }.Themed(Border.CornerRadiusProperty, "R10").Themed(Border.BackgroundProperty, "Card").Themed(Border.BorderBrushProperty, "Line");
        }

        Check("Show today's time in the top bar", S.ShowScreenTime, v => S.ShowScreenTime = v);
        Push("Save my history as a table…", () => { var d = new Microsoft.Win32.SaveFileDialog { FileName = "pier-screen-time.csv", Filter = "CSV|*.csv" }; if (d.ShowDialog() != true) return; try { File.WriteAllText(d.FileName, W.Book.Table(), new System.Text.UTF8Encoding(true)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, L.T("Couldn't write that file."), "Pier"); } });
        Push("Delete my history…", () => { if (MessageBox.Show(this, L.T("Delete everything Pier has recorded about your screen time? This can't be undone. Your limits stay."), "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return; if (!W.Clear()) MessageBox.Show(this, L.T("Some files couldn't be deleted. Try again in a moment."), "Pier"); Again(page, ScreenTimePage); });
    }

    private static (string, string)[] Minutes(string none) => new[] { ("none", none) }.Concat(new[] { 15, 30, 45, 60, 90, 120, 180, 240, 300, 360, 480, 600 }.Select(m => (m.ToString(), Wellbeing.Text(m * 60)))).ToArray();
    /// <summary>The choices, and the present value among them if it was typed by hand.</summary>
    private static (string, string)[] With((string Key, string Name)[] all, int now) => all.Any(a => a.Key == now.ToString()) ? all : all.Append((now.ToString(), Wellbeing.Text(now * 60))).ToArray();

    private void WellbeingPage()
    {
        var page = _page; var r = W.Rules; void Redo() { W.Edited(); Again(page, WellbeingPage); }
        Head("Daily limits");
        if (!r.Record) { Note("Limits need Screen time, which is off."); Push("Turn on Screen time", () => { r.Record = true; Redo(); if (_pages.FirstOrDefault(p => p.Name == "Screen time") is { Page: { } other }) Again(other, ScreenTimePage); }); }
        else
        {
            Pick("All apps together", With(Minutes("No limit"), r.DayLimit).Select(x => x.Item1 == "none" ? ("0", x.Item2) : x).DistinctBy(x => x.Item1).ToArray(), r.DayLimit.ToString(), v => { bool had = r.DayLimit > 0; r.DayLimit = int.Parse(v); if (had != r.DayLimit > 0) Again(page, WellbeingPage); }, W.Edited);
            var zero = new[] { ("0", "Not at all") }.Concat(Minutes("").Skip(1)).ToArray();
            foreach (var (id, m) in r.Limits.OrderBy(l => Wellbeing.NameOf(l.Key), StringComparer.CurrentCultureIgnoreCase).ToList())
            {
                var pick = new ComboBox { MinWidth = 150 }; var from = With(zero, m); pick.ItemsSource = from.Select(x => L.T(x.Item2)).ToList(); pick.SelectedIndex = Array.FindIndex(from, x => x.Item1 == m.ToString()); pick.SelectionChanged += (_, _) => { if (pick.SelectedIndex >= 0) { r.Limits[id] = int.Parse(from[pick.SelectedIndex].Item1); W.Edited(); } };
                AppRow(id, pick, () => { r.Limits.Remove(id); Redo(); });
            }
            AddApp("Add a limit for an app", r.Limits.Keys, id => { r.Limits[id] = 60; Redo(); });
            if (r.DayLimit > 0) { Head("Always allowed"); Note("These apps can still be used when the time for all apps together is over."); AppList("Add an app", r.Always, Redo); }
            Note("Pier tells you 5 minutes before. Then it minimizes the app until midnight; nothing is closed. File Explorer, Windows' settings and Task Manager always work.");
        }
        Head("Focus"); Note("These apps are minimized while the focus timer runs, or at the times you choose."); AppList("Add an app to pause", r.FocusApps, Redo); Times("Focus at set times", r.FocusTimes, Redo);
        Head("Think first"); Note("Pier waits 10 seconds and asks before it lets you use these apps."); AppList("Add an app", r.Slow, Redo);
        Head("Breaks"); Check("Rest my eyes for 20 seconds", r.EyeBreaks, v => r.EyeBreaks = v, W.Edited); Slide("Minutes between eye breaks", 5, 60, 5, r.EyeEvery, v => r.EyeEvery = (int)v, W.Edited);
        Check("Stand up and move for 5 minutes", r.MoveBreaks, v => r.MoveBreaks = v, W.Edited); Slide("Minutes between moving", 30, 180, 15, r.MoveEvery, v => r.MoveEvery = (int)v, W.Edited); Note("Only time at the PC counts. Pier waits while something is full screen or the microphone or camera is in use.");
        Head("When I come back"); Check("After ten minutes away, show which apps I used last", S.WhereWas, v => S.WhereWas = v, () => { Changed(); Redo(); }); if (S.WhereWas) Row("Leave a note for when I'm back", KeyBox("next"));
        Note("For example \"Before you left: Word, Chrome\". Click it to go to the first one. Pier keeps only the names of the apps, in memory. You can also type in Launchpad: next check table 3. That line waits for you when you unlock the PC, until you click it.");
        Head("Bedtime mode"); Times("Turn on by itself", r.Bedtime, Redo);
        if (r.Bedtime.On) Pick("Remind me before", new[] { ("0", "Never") }.Concat(With(new[] { 5, 15, 30, 60 }.Select(m => (m.ToString(), Wellbeing.Text(m * 60))).ToArray(), Math.Max(5, r.BedRemind))).ToArray(), r.BedRemind.ToString(), v => r.BedRemind = int.Parse(v), W.Edited);
        Check("Use the dark Windows theme", r.BedDark, v => r.BedDark = v, W.Edited); Check("Make the screen black and white", r.BedGrey, v => r.BedGrey = v, W.Edited);
        Button now = null!; now = Push(W.BedOn ? "Turn bedtime mode off" : "Turn bedtime mode on now", () => { W.ToggleBed(); now.Content = L.T(W.BedOn ? "Turn bedtime mode off" : "Turn bedtime mode on now"); }); Push("Do not disturb, in Windows' settings", () => Shell.Open("ms-settings:quiethours"));
        Note("Your own colours and theme come back when it ends, and when Pier closes.");
    }

    private void AppRow(string id, FrameworkElement? middle, Action remove) => NamedRow(Wellbeing.NameOf(id), middle, remove, id);
    /// <summary>A line with a name, perhaps an app's picture, a control, and a button that removes it.</summary>
    private void NamedRow(string text, FrameworkElement? middle, Action remove, string id = "")
    {
        var off = new Button { Content = new TextBlock { Text = "\uE711", FontFamily = Ui.Glyphs, FontSize = 10 }, Padding = new Thickness(9, 8, 9, 8), Margin = new Thickness(8, 0, 0, 0), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(off, L.T("Remove") + ": " + text); off.Click += (_, _) => { Touch(L.T("Remove") + ": " + text); remove(); }; if (middle != null) { middle.PreviewMouseDown += (_, _) => Touch(text); middle.GotKeyboardFocus += (_, _) => Touch(text); }
        var pic = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) }; if (id.Length == 0) pic.Visibility = Visibility.Collapsed; else if (Catalog.Find(id) is { } a) Picture(pic, a); var name = Ui.Label("", 13); name.Text = text; if (middle != null) AutomationProperties.SetName(middle, text);
        var row = new DockPanel { Margin = new Thickness(16, 5, 14, 5), MinHeight = 28 }; DockPanel.SetDock(off, Dock.Right); row.Children.Add(off); if (middle != null) { middle.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(middle, Dock.Right); row.Children.Add(middle); } DockPanel.SetDock(pic, Dock.Left); row.Children.Add(pic); row.Children.Add(name); Line(row);
    }
    private void AddApp(string title, IEnumerable<string> have, Action<string> add, Func<List<(string Id, string Name)>>? from = null)
    {
        var c = new ComboBox { MinWidth = 230, MaxWidth = 330, MaxDropDownHeight = 320 }; List<(string Id, string Name)> all = new(); var skip = have.ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Load() { if (all.Count > 0) return; all = (from ?? W.Choices)().Where(a => !skip.Contains(a.Id)).ToList(); c.ItemsSource = all.Select(a => a.Name).ToList(); } // only once it is needed
        c.DropDownOpened += (_, _) => Load(); c.GotKeyboardFocus += (_, _) => Load(); c.DropDownClosed += (_, _) => { if (c.SelectedIndex >= 0) { string id = all[c.SelectedIndex].Id; Dispatcher.BeginInvoke(() => { Touch(L.T(title)); add(id); }); } }; Row(title, c);
    }
    private void AppList(string title, List<string> list, Action redo) { foreach (var id in list.ToList()) AppRow(id, null, () => { list.Remove(id); redo(); }); AddApp(title, list, id => { list.Add(id); redo(); }); }

    /// <summary>A switch, and once it is on the days and times.</summary>
    private void Times(string title, Schedule s, Action redo)
    {
        Check(title, s.On, v => { s.On = v; }, redo); if (!s.On) return;
        var names = CultureInfo.CurrentCulture.DateTimeFormat; int first = int.TryParse(S.WeekStart, out int w) && w is >= 0 and < 7 ? w : (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek; var days = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < 7; i++)
        {
            int d = (first + i) % 7; var b = new System.Windows.Controls.Primitives.ToggleButton { Content = names.AbbreviatedDayNames[d], IsChecked = s.Days.Contains(d), Style = (Style)FindResource("Day") }; AutomationProperties.SetName(b, names.DayNames[d]);
            Ui.Switched(b, on => { if (on) s.Days.Add(d); else s.Days.Remove(d); W.Edited(); }); days.Children.Add(b);
        }
        Row("Days", days);
        At("From", s.From, v => s.From = v, W.Edited); At("Until", s.To, v => s.To = v, W.Edited);
    }
    /// <summary>A time of day, in steps of 15 minutes.</summary>
    private void At(string t, string now, Action<string> set, Action then, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(now))] string from = "")
    {
        var all = Enumerable.Range(0, 96).Select(i => TimeSpan.FromMinutes(i * 15).ToString(@"hh\:mm")).Append(now).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList(); var c = new ComboBox { MinWidth = 120, MaxDropDownHeight = 320, ItemsSource = all.Select(x => (DateTime.Today + Schedule.Time(x)!.Value).ToString("t")).ToList(), SelectedIndex = all.IndexOf(now) };
        Action look = () => { }; int std = Standard(from) is string usual ? all.IndexOf(usual) : -1; var back = std >= 0 ? Back(t, (DateTime.Today + Schedule.Time(all[std])!.Value).ToString("t"), () => c.SelectedIndex == std, () => c.SelectedIndex = std, out look) : null;
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) { Touch(L.T(t)); look(); set(all[c.SelectedIndex]); then(); } }; Row(t, c, "", back);
    }
}

public sealed partial class TopBarWindow
{
    private readonly TextBlock _timeText = Ui.Label("", 12); private Border _timeBox = null!;
    private void ShowTime() { bool on = _app.Well.Rules.Record && _app.Settings.ShowScreenTime; _timeBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (on) Set(_timeText, Wellbeing.Text(_app.Well.Total)); }
    private void TimePopup() => Popup(_timeBox, TimeMenu());
    internal FrameworkElement TimeMenu()
    {
        var w = _app.Well; var p = new StackPanel { Width = 290 }; var d = w.Day(DateTime.Today); var now = DateTime.Now; var big = Text(Wellbeing.Text(w.Total), 24); big.FontWeight = FontWeights.SemiBold; p.Children.Add(Ends(big, Ui.Label("Today", 12.5, "SubText")));
        p.Children.Add(new Border { Margin = new Thickness(7, 12, 7, 6), Child = Bars.Hours(d, 48) });
        foreach (var (id, u) in d.Apps.Where(a => a.Value.Seconds >= 60).OrderByDescending(a => a.Value.Seconds).Take(5)) { string left = w.Rules.Limits.TryGetValue(id, out int m) ? " / " + Wellbeing.Text(m * 60) : ""; var row = Ends(Text(u.Name, 12.5), Text(Wellbeing.Text(u.Seconds) + left, 12, "SubText")); row.Height = 24; p.Children.Add(row); }
        p.Children.Add(new Border { Height = 1, Margin = new Thickness(7, 8, 7, 4) }.Themed(Border.BackgroundProperty, "Hover"));
        void Link(string glyph, string t, Action a) { var g = Ui.Glyph(glyph); g.Width = 26; p.Children.Add(Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, Ui.Label(t) } }, a, new Thickness(7, 6, 7, 6)), L.T(t))); }
        if (w.PauseUntil > now) Link(Wellbeing.FocusGlyph, "End the break from focus", w.EndRest); else if (w.FocusUntil(now) != null) Link(Wellbeing.FocusGlyph, "End focus", w.SkipFocus);
        Link(Wellbeing.MoveGlyph, "Take a break", () => w.Break(true)); Link(Wellbeing.BedGlyph, w.BedOn ? "Turn bedtime mode off" : "Turn bedtime mode on now", w.ToggleBed); Link("\uE9D9", "Screen time", () => { _app.ShowSettings(); _app.OpenSettings("Screen time"); });
        return p;
    }
}
