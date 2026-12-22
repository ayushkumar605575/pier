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
    private readonly DayOfWeek _first; private DateTime _month; private readonly TextBlock _name = Ui.Label("", 14); private readonly System.Windows.Controls.Primitives.UniformGrid _days = new() { Columns = 7, Rows = 7 };
    public Month(DayOfWeek first)
    {
        _first = first; Width = 266; _name.FontWeight = FontWeights.SemiBold; Background = Brushes.Transparent;
        Border Arrow(string glyph, int by, string name) { var b = Ui.Button(Ui.Glyph(glyph, 11), () => Go(by), new Thickness(9, 6, 9, 6)); AutomationProperties.SetName(b, L.T(name)); return b; }
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; var next = Arrow("\uE76C", 1, "Next month"); var last = Arrow("\uE76B", -1, "Previous month"); DockPanel.SetDock(next, Dock.Right); DockPanel.SetDock(last, Dock.Right);
        top.Children.Add(next); top.Children.Add(last); var title = Ui.Button(_name, () => { _month = default; Go(0); }, new Thickness(9, 4, 9, 4)); title.HorizontalAlignment = HorizontalAlignment.Left; top.Children.Add(title);
        Children.Add(top); Children.Add(_days); MouseWheel += (_, e) => { e.Handled = true; Go(e.Delta > 0 ? -1 : 1); }; Go(0);
    }
    private void Go(int by)
    {
        var today = DateTime.Today; if (_month == default) _month = new DateTime(today.Year, today.Month, 1);
        if (by != 0 && (_month.Year + by / 12.0 is < 2 or > 9997)) return; _month = _month.AddMonths(by);
        var c = System.Globalization.CultureInfo.CurrentCulture; _name.Text = _month.ToString("Y", c); _days.Children.Clear();
        TextBlock Cell(string text, string color, double size = 12.5) => new TextBlock { Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, color);
        for (int i = 0; i < 7; i++) _days.Children.Add(new Grid { Height = 28, Children = { Cell(c.DateTimeFormat.ShortestDayNames[((int)_first + i) % 7], "SubText", 11.5) } });
        var day = _month.AddDays(-(((int)_month.DayOfWeek - (int)_first + 7) % 7));
        for (int i = 0; i < 42; i++, day = day.AddDays(1))
        {
            var t = Cell(day.Day.ToString(c), day.Month == _month.Month ? "Text" : "SubText"); if (day.Month != _month.Month) t.Opacity = 0.55; var cell = new Grid { Height = 32, ToolTip = day.ToString("D", c) };
            if (day == today) { cell.Children.Add(new System.Windows.Shapes.Ellipse { Width = 29, Height = 29 }.Themed(System.Windows.Shapes.Shape.FillProperty, "Accent")); t.Foreground = Brushes.White; t.FontWeight = FontWeights.SemiBold; }
            cell.Children.Add(t); _days.Children.Add(cell);
        }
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
                on.Click += async (_, _) => { bool want = on.IsChecked == true; on.IsEnabled = false; bool ok = await Task.Run(() => Wifi.Switch(want)); note = ok ? "" : L.T("Windows didn't allow this"); await Task.Delay(400); Again(); };
                p.Children.Add(Ends(title, on));
                if (s.Name.Length > 0)
                {
                    var g = Ui.Glyph(s.Bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" }, 16); g.Width = 26;
                    var about = new StackPanel { Children = { Text(s.Name, 13), Text(L.T("Connected") + (s.Mbps > 0 ? $"  ·  {s.Mbps:0} Mbps" : ""), 11.5, "SubText") } }; about.MaxWidth = 150;
                    var off = Named(Ui.Button(Ui.Label("Disconnect", 12), async () => { await Task.Run(Wifi.Disconnect); await Task.Delay(600); Again(); }, new Thickness(7, 4, 7, 4)), L.T("Disconnect"));
                    var row = Ends(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, about } }, off); row.Margin = new Thickness(7, 10, 0, 0); p.Children.Add(row);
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
        Draw(); _app.Status.Changed += Changed; p.Unloaded += (_, _) => { closed = true; _app.Status.Changed -= Changed; }; Popup(_netBox, p);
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
        p.Unloaded += (_, _) => { closed = true; timer.Stop(); first.Stop(); }; List(); Popup(_meterBox, p);
    }
}
