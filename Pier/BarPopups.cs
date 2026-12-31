using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>One month in Pier's own colours. The arrows or the mouse wheel change the month; its name leads back to today.</summary>
internal sealed class Month : StackPanel
{
    private readonly DayOfWeek _first; private DateTime _month; private readonly TextBlock _name = Ui.Label("", 14); private readonly DayNotes _notes; private DateTime _day = DateTime.Today; private System.Windows.Controls.Primitives.UniformGrid _days = new(); private readonly bool _weeks; private readonly int _columns; private readonly Grid _room = new() { ClipToBounds = true }, _title = new() { ClipToBounds = true };
    public Month(DayOfWeek first, bool weeks)
    {
        _first = first; _weeks = weeks; _columns = weeks ? 8 : 7; Width = _columns * 38; _title.Children.Add(_name); _name.FontWeight = FontWeights.SemiBold; Background = Brushes.Transparent;
        Border Arrow(string glyph, int by, string name) { var b = Ui.Button(Ui.Glyph(glyph, 11), () => Go(by), new Thickness(9, 6, 9, 6)); AutomationProperties.SetName(b, L.T(name)); return b; }
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var next = Arrow("\uE76C", 1, "Next month"); var last = Arrow("\uE76B", -1, "Previous month"); DockPanel.SetDock(next, Dock.Right); DockPanel.SetDock(last, Dock.Right);
        top.Children.Add(next); top.Children.Add(last); var title = Ui.Button(_title, () => { _month = default; Choose(DateTime.Today); }, new Thickness(9, 4, 9, 4)); title.HorizontalAlignment = HorizontalAlignment.Left; top.Children.Add(title);
        _notes = new DayNotes(() => Go(0)); _notes.Show(_day);
        Children.Add(top); Children.Add(Head()); Children.Add(_room); Children.Add(_notes); MouseWheel += (_, e) => { e.Handled = true; Go(e.Delta > 0 ? -1 : 1); }; Go(0);
    }
    private void Choose(DateTime day) { _day = day; if (_month != default) _month = new DateTime(day.Year, day.Month, 1); _notes.Show(day); Go(0); }
    private static TextBlock Cell(string text, string color, double size = 12.5) => new TextBlock { Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, color);
    private UIElement Head()
    {
        var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = _columns, Rows = 1, Height = 32 }; if (_weeks) row.Children.Add(new Grid());
        for (int i = 0; i < 7; i++) row.Children.Add(new Grid { Height = 28, Children = { Cell(System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortestDayNames[((int)_first + i) % 7], "SubText", 11.5) } }); return row;
    }
    private void Go(int by)
    {
        var today = DateTime.Today; if (_month == default) _month = new DateTime(today.Year, today.Month, 1);
        if (by != 0 && (_month.Year + by / 12.0 is < 2 or > 9997)) return; _month = _month.AddMonths(by);
        var c = System.Globalization.CultureInfo.CurrentCulture; bool rolls = by != 0 && IsVisible && Looks.Lively(((App)Application.Current).Settings); string had = _name.Text; var old = _days; _name.Text = _month.ToString("Y", c); _days = new() { Columns = _columns, Rows = 6 };
        var day = _month.AddDays(-(((int)_month.DayOfWeek - (int)_first + 7) % 7)); var meets = Appointments.Between(day, day.AddDays(42)).ToLookup(m => m.Start.Date);
        for (int i = 0; i < 42; i++, day = day.AddDays(1))
        {
            if (_weeks && i % 7 == 0) // the week that most of the row belongs to is the one of its Thursday
            {
                int n = System.Globalization.ISOWeek.GetWeekOfYear(day.AddDays((4 - (int)day.DayOfWeek + 7) % 7)); var w = Cell(n.ToString(c), "SubText", 11); w.Opacity = 0.75; AutomationProperties.SetName(w, L.T("Week {0}", n)); _days.Children.Add(new Grid { Height = 32, ToolTip = L.T("Week {0}", n), Background = Brushes.Transparent, Children = { w } });
            }
            var t = Cell(day.Day.ToString(c), day.Month == _month.Month ? "Text" : "SubText"); if (day.Month != _month.Month) t.Opacity = 0.55; var cell = new Grid { Height = 32, ToolTip = day.ToString("D", c), Background = Brushes.Transparent }; var d = day; cell.MouseLeftButtonUp += (_, e) => { e.Handled = true; Choose(d); };
            var notes = Notes.On(day); if (notes.Count > 0) cell.ToolTip += "\n" + string.Join("\n", notes.Take(5).Select(n => n.Text)); if (meets.Contains(day)) cell.ToolTip += "\n" + string.Join("\n", meets[day].Take(5).Select(m => Appointments.When(m) + "  " + Appointments.Name(m)));
            if (day == _day && day != today) cell.Children.Add(new System.Windows.Shapes.Ellipse { Width = 29, Height = 29, StrokeThickness = 1.5 }.Themed(System.Windows.Shapes.Shape.StrokeProperty, "Accent"));
            if (day == today) { cell.Children.Add(new System.Windows.Shapes.Ellipse { Width = 29, Height = 29 }.Themed(System.Windows.Shapes.Shape.FillProperty, "Accent")); t.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent"); t.FontWeight = FontWeights.SemiBold; }
            cell.Children.Add(t); if (notes.Count > 0 || meets.Contains(day)) { var dot = new System.Windows.Shapes.Ellipse { Width = 4, Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) }; if (day == today) dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, day == today ? "OnAccent" : "Accent"); cell.Children.Add(dot); }
            _days.Children.Add(cell);
        }
        _room.Children.Clear(); _room.Children.Add(_days); while (_title.Children.Count > 1) _title.Children.RemoveAt(1); if (!rolls) return; // a month still on its way is left out
        var gone = new TextBlock { Text = had, FontSize = _name.FontSize, FontWeight = _name.FontWeight, FontFamily = _name.FontFamily, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Text"); _title.Children.Add(gone); _room.Children.Add(old); old.IsHitTestVisible = false; Rolls.Past(_name, gone, 22 * Math.Sign(by), 0.26, () => _title.Children.Remove(gone)); Rolls.Past(_days, old, 6 * 32 * Math.Sign(by), 0.26, () => _room.Children.Remove(old));
    }
}

/// <summary>A filled line of the last minute or so.</summary>
internal sealed class Chart : FrameworkElement
{
    private readonly List<double> _v = new(); private const int Room = 40;
    public Chart() { Height = 44; Margin = new Thickness(7, 4, 7, 4); }
    public void Add(double v) { _v.Add(Math.Clamp(v, 0, 1)); if (_v.Count > Room) _v.RemoveAt(0); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; dc.DrawRoundedRectangle((Brush)FindResource("Hover"), null, new Rect(0, 0, w, h), 5, 5); if (_v.Count < 2) return;
        Point At(int i) => new(w - (_v.Count - 1 - i) * w / (Room - 1), h - 2 - _v[i] * (h - 4)); var ink = (Brush)FindResource("Accent");
        StreamGeometry Shape(bool filled) { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(At(0), filled, filled); for (int i = 1; i < _v.Count; i++) c.LineTo(At(i), true, true); if (filled) { c.LineTo(new Point(w, h), false, false); c.LineTo(new Point(At(0).X, h), false, false); } } g.Freeze(); return g; }
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 5, 5)); dc.PushOpacity(0.25); dc.DrawGeometry(ink, null, Shape(true)); dc.Pop(); dc.DrawGeometry(null, new Pen(ink, 1.5), Shape(false)); dc.Pop();
    }
}

/// <summary>The battery level over the last hours. Times plugged in are green; a gap means the PC was asleep or off.</summary>
internal sealed class BatteryChart : FrameworkElement
{
    private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x3D, 0xBE, 0x6B)); private readonly List<(DateTime At, int Percent, bool Plugged)> _p = Power.History.ToList(); public DateTime From { get; } public DateTime To { get; } = DateTime.Now;
    public BatteryChart() { Height = 84; Margin = new Thickness(7, 6, 7, 2); double h = _p.Count == 0 ? 1 : Math.Clamp(Math.Ceiling((To - _p[0].At).TotalHours), 1, 24); From = To.AddHours(-h); }
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, span = (To - From).TotalSeconds; var line = (Brush)FindResource("Hover"); dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 5, 5)); dc.DrawRectangle(line, null, new Rect(0, 0, w, h));
        for (int i = 1; i < 4; i++) dc.DrawRectangle(line, null, new Rect(0, Math.Round(h * i / 4), w, 1));
        Point At((DateTime At, int Percent, bool Plugged) p) => new((p.At - From).TotalSeconds / span * w, h - 2 - p.Percent / 100.0 * (h - 4)); var ink = (Brush)FindResource("Accent");
        for (int i = 0; i < _p.Count;)
        {
            int j = i; while (j + 1 < _p.Count && _p[j + 1].Plugged == _p[i].Plugged && (_p[j + 1].At - _p[j].At).TotalMinutes < 5) j++; // one stretch of the same kind
            var pts = Enumerable.Range(i, j - i + 1).Select(n => At(_p[n])).ToList(); if (j + 1 < _p.Count && (_p[j + 1].At - _p[j].At).TotalMinutes < 5) pts.Add(At(_p[j + 1])); if (pts.Count == 1) pts.Add(new Point(pts[0].X + 1.5, pts[0].Y));
            StreamGeometry Shape(bool filled) { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(pts[0], filled, false); c.PolyLineTo(pts.Skip(1).ToList(), true, true); if (filled) { c.LineTo(new Point(pts[^1].X, h), false, false); c.LineTo(new Point(pts[0].X, h), false, false); } } g.Freeze(); return g; }
            var b = _p[i].Plugged ? Green : ink; dc.PushOpacity(0.22); dc.DrawGeometry(b, null, Shape(true)); dc.Pop(); dc.DrawGeometry(null, new Pen(b, 1.8), Shape(false)); i = j + 1;
        }
        dc.Pop();
    }
}

/// <summary>Which apps use the most processor time and memory. Read only while the pop-up is open, and never stored.</summary>
internal sealed class Usage
{
    internal sealed record Row(string Name, double Cpu, double Memory);
    private Dictionary<int, (string Name, TimeSpan Time)> _last = new(); private readonly HashSet<int> _closed = new(); private long _at;
    public List<Row> Read()
    {
        long now = Stopwatch.GetTimestamp(); double span = _at == 0 ? 0 : Stopwatch.GetElapsedTime(_at, now).TotalSeconds * Environment.ProcessorCount; _at = now;
        var times = new Dictionary<int, (string, TimeSpan)>(); var sum = new Dictionary<string, (double Cpu, double Mem)>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (p.Id is 0 or 4) continue; string name; double cpu = 0, mem;
                try { name = p.ProcessName; mem = Math.Min(p.WorkingSet64, p.PrivateMemorySize64); } catch (InvalidOperationException) { continue; }
                if (!_closed.Contains(p.Id)) // Windows keeps the times of its own and other users' processes to itself
                    try { var t = p.TotalProcessorTime; times[p.Id] = (name, t); if (span > 0 && _last.TryGetValue(p.Id, out var old) && old.Name == name) cpu = Math.Max(0, (t - old.Time).TotalSeconds / span); }
                    catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { _closed.Add(p.Id); }
                var s = sum.GetValueOrDefault(name); sum[name] = (s.Cpu + cpu, s.Mem + mem);
            }
        _last = times; return sum.Select(x => new Row(x.Key, Math.Min(1, x.Value.Cpu), x.Value.Mem)).ToList();
    }
}

public sealed partial class TopBarWindow
{
    private static TextBlock Text(string t, double size = 12.5, string color = "Text") => new TextBlock { Text = t, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, color);
    private static Border Named(Border b, string name) { AutomationProperties.SetName(b, name); return b; }
    private static DockPanel Ends(UIElement left, UIElement right) { DockPanel.SetDock(right, Dock.Right); return new DockPanel { Margin = new Thickness(7, 0, 7, 0), Children = { right, left } }; }

    private async void WifiPopup()
    {
        if (_open) return; var s = await Task.Run(Wifi.Read); if (_open) return;
        var p = new StackPanel { Width = 270 }; string busy = "", note = ""; bool closed = false;
        void Head(string t) { var l = Ui.Label(t, 12, "SubText"); l.Margin = new Thickness(7, 10, 0, 2); p.Children.Add(l); }
        void Link(string glyph, string t, string to) { var g = Ui.Glyph(glyph); g.Width = 26; p.Children.Add(Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, Ui.Label(t) } }, () => Shell.Open(to), new Thickness(7, 6, 7, 6)), L.T(t))); }
        void Draw()
        {
            p.Children.Clear();
            if (s.Present)
            {
                var title = Ui.Label("Wi-Fi", 14); title.FontWeight = FontWeights.SemiBold; var on = new CheckBox { IsChecked = s.On, IsEnabled = !s.HardwareOff }; AutomationProperties.SetName(on, L.T("Wi-Fi"));
                Ui.Switched(on, async want => { on.IsEnabled = false; bool ok = await Task.Run(() => Wifi.Switch(want)); note = ok ? "" : L.T("Windows didn't allow this"); await Task.Delay(400); Again(); });
                p.Children.Add(Ends(title, on));
                if (s.Name.Length > 0)
                {
                    var g = Ui.Glyph(s.Bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" }, 16); var signal = new Grid { Width = 26, Children = { g } }; if (Weak(g.Text)) signal.Children.Add(Waves(16));
                    var about = new StackPanel { Children = { Text(s.Name, 13), Text(L.T("Connected") + (s.Mbps > 0 ? $"  ·  {s.Mbps:0} Mbps" : ""), 11.5, "SubText") } }; about.MaxWidth = 150;
                    var off = Named(Ui.Button(Ui.Label("Disconnect", 12), async () => { await Task.Run(Wifi.Disconnect); await Task.Delay(600); Again(); }, new Thickness(7, 4, 7, 4)), L.T("Disconnect"));
                    var row = Ends(new StackPanel { Orientation = Orientation.Horizontal, Children = { signal, about } }, off); row.Margin = new Thickness(7, 10, 0, 0); p.Children.Add(row);
                }
                else { var none = Ui.Label(s.HardwareOff ? "Wi-Fi is switched off on the device" : s.On ? "Not connected" : "Wi-Fi is off", 12.5, "SubText"); none.Margin = new Thickness(7, 10, 0, 0); p.Children.Add(none); }
                if (note.Length > 0) { var n = Text(note, 12, "SubText"); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(7, 8, 7, 0); p.Children.Add(n); }
                var others = s.Saved.Where(x => x != s.Profile).ToList();
                if (s.On && others.Count > 0)
                {
                    Head("Saved networks"); var rows = new StackPanel(); p.Children.Add(new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = rows });
                    foreach (var x in others)
                    {
                        var name = Text(busy == x ? $"{x}  ·  {L.T("Connecting…")}" : x); name.MaxWidth = 245;
                        rows.Children.Add(Named(Ui.Button(name, async () =>
                        {
                            if (busy.Length > 0) return; busy = x; note = ""; Draw(); bool ok = await Wifi.Connect(x);
                            busy = ""; note = ok ? "" : L.T("Couldn't connect to {0}. It may be out of range.", x); Again();
                        }, new Thickness(7, 5, 7, 5)), x));
                    }
                }
            }
            else { var t = Ui.Label(_app.Status.NetText.Length > 0 ? _app.Status.NetText : "Not connected"); t.Margin = new Thickness(7, 0, 7, 0); p.Children.Add(t); }
            p.Children.Add(new Border { Height = 1, Margin = new Thickness(7, 10, 7, 4) }.Themed(Border.BackgroundProperty, "Hover"));
            if (s.Present) Link("\uE701", "Other networks…", "ms-availablenetworks:"); // Windows' own list
            Link("\uE713", "Network settings", s.Present ? "ms-settings:network-wifi" : "ms-settings:network-status");
        }
        async void Again() { if (closed) return; s = await Task.Run(Wifi.Read); if (!closed) Draw(); }
        string seen = _app.Status.NetGlyph + _app.Status.NetText; void Changed() { string now = _app.Status.NetGlyph + _app.Status.NetText; if (now != seen) { seen = now; if (busy.Length == 0) Again(); } }
        Draw(); _app.Status.Changed += Changed; Popup(_netBox, p, () => { closed = true; _app.Status.Changed -= Changed; });
    }

    private static string Span(double hours) { int m = Math.Max(1, (int)Math.Round(hours * 60)); return m < 60 ? L.T("{0} min", m) : L.T("{0} h", m / 60) + (m % 60 > 0 ? " " + L.T("{0} min", m % 60) : ""); }
    /// <summary>One line on how things stand: how long it lasts, or when it is full.</summary>
    internal static string BatteryState((bool HasBattery, int Percent, bool Charging, bool Saver, int Seconds) p, (double Watts, double Now, double Full, double New) d)
    {
        if (!p.Charging)
        {
            double h = p.Seconds > 0 ? p.Seconds / 3600.0 : d.Watts < -0.1 && d.Now > 0 ? d.Now / -d.Watts : 0; // Windows needs a few minutes before it says; until then, by the present use
            return h is > 0 and < 100 ? L.T("{0} left", Span(h)) : L.T("On battery");
        }
        if (p.Percent >= 100) return L.T("Fully charged"); if (d.Watts > 0.1 && d.Full > d.Now) { double h = (d.Full - d.Now) / d.Watts; if (h < 24) return L.T("Full in {0}", Span(h)); }
        return L.T("Plugged in");
    }
    private void BatteryPopup()
    {
        var p = new StackPanel { Width = 280 }; var big = Text("", 24); big.FontWeight = FontWeights.SemiBold; var state = Text("", 12.5, "SubText"); p.Children.Add(Ends(big, state)); var graph = new ContentControl { Focusable = false }; p.Children.Add(graph); var rows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; p.Children.Add(rows);
        void Fill()
        {
            Power.Sample(); var now = Power.Read(); var d = Power.Detail(); big.Text = now.Percent + "%"; state.Text = BatteryState(now, d); var c = new BatteryChart(); AutomationProperties.SetName(c, L.T("Battery level"));
            var from = Text(c.From.ToString("t"), 11, "SubText"); var ends = Ends(from, Ui.Label("Now", 11, "SubText")); graph.Content = new StackPanel { Children = { c, ends } }; rows.Children.Clear();
            void Line(string name, string value) { var r = Ends(Ui.Label(name, 12), Text(value, 12, "SubText")); r.Height = 22; rows.Children.Add(r); }
            if (Math.Abs(d.Watts) > 0.1) Line(d.Watts < 0 ? "Power in use" : "Charging with", $"{Math.Abs(d.Watts):0.0} W");
            var hour = Power.History.Where(x => x.At >= DateTime.Now.AddMinutes(-61)).ToList(); if (hour.Count > 1 && (hour[^1].At - hour[0].At).TotalMinutes >= 10) Line("Last hour", $"{hour[^1].Percent - hour[0].Percent:+0;-0;0}%");
            if (d.Full > 0 && d.New > 0) Line("Holds, compared to new", $"{Math.Min(100, d.Full / d.New * 100):0}%");
            if (Power.History.Count == 0 || (DateTime.Now - Power.History[0].At).TotalMinutes < 5) { var n = Ui.Label("The graph fills while Pier runs. It is never saved.", 11.5, "SubText"); n.TextWrapping = TextWrapping.Wrap; n.Margin = new Thickness(7, 4, 7, 2); rows.Children.Add(n); }
        }
        var others = new StackPanel(); p.Children.Add(others); var end = Devices(others, n => { if (n == 0) return null; var l = Ui.Label("Connected devices", 11.5, "SubText"); l.Margin = new Thickness(7, 10, 7, 3); return l; });
        p.Children.Add(new Border { Height = 1, Margin = new Thickness(7, 8, 7, 4) }.Themed(Border.BackgroundProperty, "Hover"));
        void Link(string glyph, string t, string to) { var g = Ui.Glyph(glyph); g.Width = 26; p.Children.Add(Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, Ui.Label(t) } }, () => Shell.Open(to), new Thickness(7, 6, 7, 6)), L.T(t))); }
        Link("\uE9D9", "Battery use by app", "ms-settings:batterysaver-usagedetails"); Link("\uE713", "Battery settings", "ms-settings:batterysaver");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) }; timer.Tick += (_, _) => Fill(); timer.Start(); Fill(); Popup(_batBox, p, () => { timer.Stop(); end(); }); // read again only while it is open
    }

    private void FocusPopup()
    {
        var p = new StackPanel { Width = 250 }; var f = _app.Focus; var s = _app.Settings; var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; TextBlock? left = null;
        Border Do(string t, Action a) => Named(Ui.Button(Ui.Label(t, 12.5), a, new Thickness(10, 6, 10, 6)), L.T(t));
        void Fill()
        {
            p.Children.Clear(); left = null; var title = Ui.Label("Focus timer", 13); title.FontWeight = FontWeights.SemiBold; title.Margin = new Thickness(7, 0, 7, 6); p.Children.Add(title);
            if (f.Running)
            {
                left = Text("", 30); left.HorizontalAlignment = HorizontalAlignment.Center; left.Margin = new Thickness(0, 2, 0, 6); p.Children.Add(left); Tell();
                p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { Do(f.Paused ? "Continue" : "Pause", () => { f.Pause(); Fill(); }), Do("5 more minutes", () => { f.Add(5); Tell(); }), Do("Stop", () => { f.Stop(); Fill(); }) } });
            }
            else
            {
                var min = Text(L.T("{0} min", (int)s.FocusMinutes), 13); var length = new Slider { Minimum = 5, Maximum = 120, Value = s.FocusMinutes, TickFrequency = 5, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Width = 165, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(length, L.T("Length"));
                length.ValueChanged += (_, _) => { s.FocusMinutes = length.Value; min.Text = L.T("{0} min", (int)length.Value); }; length.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(Ends(length, min)); var go = Do("Start", () => { s.Save(); f.Start(s.FocusMinutes); Fill(); }); go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 8, 0, 2); ((TextBlock)go.Child).SetResourceReference(TextBlock.ForegroundProperty, "Accent"); ((TextBlock)go.Child).FontWeight = FontWeights.SemiBold; p.Children.Add(go);
            }
            if (Glass.Works) { var dim = new CheckBox { IsChecked = s.FocusDim }; AutomationProperties.SetName(dim, L.T("Darken everything but the window in use")); Ui.Switched(dim, on => { s.FocusDim = on; s.Save(); f.Follow(); }); var text = Ui.Label("Darken everything but the window in use", 12); text.TextWrapping = TextWrapping.Wrap; text.Margin = new Thickness(0, 0, 8, 0); var row = Ends(text, dim); row.Margin = new Thickness(7, 8, 7, 2); p.Children.Add(row); }
            if (s.Island) { var watch = Do(Actions.Names["stopwatch"], () => Actions.Run("stopwatch")); watch.Margin = new Thickness(-3, 6, 0, 0); p.Children.Add(watch); }
        }
        void Tell() { if (left == null) return; if (!f.Running) { Fill(); return; } var t = f.Left; left.Text = $"{(int)t.TotalMinutes}:{t.Seconds:00}"; }
        timer.Tick += (_, _) => Tell(); timer.Start(); Fill(); Popup(_focusBox, p, () => { timer.Stop(); _app.Settings.Save(); /* not s: the profile may have changed */ });
    }

    private void UsagePopup()
    {
        if (_open) return;
        var p = new StackPanel { Width = 280 }; var meters = new Meters(); meters.Read(); var usage = new Usage(); bool byCpu = false, closed = false, reading = false; List<Usage.Row> rows = new();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["svchost"] = "Windows services", ["MsMpEng"] = "Windows Security", ["dwm"] = "Windows display", ["explorer"] = "File Explorer", ["msedge"] = "Microsoft Edge", ["chrome"] = "Google Chrome" }; foreach (var w in _app.Tracker.Windows) if (w.App.Exe is { } exe) names[System.IO.Path.GetFileNameWithoutExtension(exe)] = w.App.Name;
        TextBlock Value() { var t = Text("", 13); t.FontWeight = FontWeights.SemiBold; return t; } var cpu = Value(); var mem = Value(); var cpuLine = new Chart(); var memLine = new Chart();
        p.Children.Add(Ends(Ui.Label("Processor"), cpu)); p.Children.Add(cpuLine); var second = Ends(Ui.Label("Memory"), mem); second.Margin = new Thickness(7, 6, 7, 0); p.Children.Add(second); p.Children.Add(memLine);
        var cpuTab = Ui.Label("By processor", 12); var memTab = Ui.Label("By memory", 12); var list = new StackPanel { MinHeight = 6 * 22 };
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 2), Children = { Named(Ui.Button(memTab, () => { byCpu = false; List(); }), L.T("By memory")), Named(Ui.Button(cpuTab, () => { byCpu = true; List(); }), L.T("By processor")) } }); p.Children.Add(list);
        void List()
        {
            cpuTab.SetResourceReference(TextBlock.ForegroundProperty, byCpu ? "Accent" : "SubText"); memTab.SetResourceReference(TextBlock.ForegroundProperty, byCpu ? "SubText" : "Accent"); list.Children.Clear();
            foreach (var r in rows.OrderByDescending(r => byCpu ? r.Cpu : r.Memory).Take(6)) { var n = Text(names.GetValueOrDefault(r.Name, r.Name), 12); var row = Ends(n, Text(byCpu ? $"{r.Cpu * 100:0.0}%" : r.Memory >= 1e9 ? $"{r.Memory / (1 << 30):0.0} GB" : $"{r.Memory / (1 << 20):0} MB", 12, "SubText")); row.Height = 22; list.Children.Add(row); }
        }
        async void Tick()
        {
            if (reading || closed) return; reading = true; var (c, _) = meters.Read(); var m = new Native.MEMORYSTATUSEX { Length = System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() }; Native.GlobalMemoryStatusEx(ref m); double gb = 1 << 30;
            cpu.Text = c + "%"; mem.Text = $"{(m.Total - m.Avail) / gb:0.0} / {m.Total / gb:0.0} GB  ·  {m.Load}%"; cpuLine.Add(c / 100.0); memLine.Add(m.Load / 100.0);
            rows = await Task.Run(usage.Read); reading = false; if (!closed) List();
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; timer.Tick += (_, _) => Tick(); timer.Start(); // only while the pop-up is open
        var first = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; first.Tick += (_, _) => { first.Stop(); Tick(); }; first.Start(); // a processor reading needs a short span to measure
        var g = Ui.Glyph("\uE9D9"); g.Width = 26; p.Children.Add(new Border { Height = 1, Margin = new Thickness(7, 8, 7, 4) }.Themed(Border.BackgroundProperty, "Hover"));
        p.Children.Add(Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, Ui.Label("Task Manager") } }, () => Shell.Open("taskmgr.exe"), new Thickness(7, 6, 7, 6)), L.T("Task Manager")));
        List(); Popup(_meterBox, p, () => { closed = true; timer.Stop(); first.Stop(); });
    }
}
