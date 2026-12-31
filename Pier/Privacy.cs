using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pier;

/// <summary>What the sign for camera, microphone and location looks like, the same in the island, the top bar and Settings: green while something is really in use, red and crossed out while it is turned off.</summary>
internal static class Uses
{
    internal static readonly Brush On = Ink(0x30, 0xD1, 0x58), Off = Ink(0xFF, 0x5A, 0x4F), OnGreen = Ink(0x06, 0x2B, 0x12), OffGround = Ink(0xFF, 0x5A, 0x4F, 0x3A); private static Brush Ink(byte r, byte g, byte b, byte a = 255) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    internal static string NameOf(string kind) => L.T(InUse.Kinds.First(k => k.Key == kind).Name);
    internal static FrameworkElement Dot(double size, Brush? ink = null) => new Ellipse { Width = size, Height = size, Fill = ink ?? On, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>The symbol of one of the three. The font has a crossed-out microphone, but no camera like that.</summary>
    internal static FrameworkElement Symbol(string kind, bool off, double size, Brush? ink)
    {
        var g = Ui.Glyph(off && kind == InUse.Mic ? Talk.Off : InUse.Kinds.First(k => k.Key == kind).Glyph, size); g.HorizontalAlignment = HorizontalAlignment.Center; if (ink != null) g.Foreground = ink; if (!off || kind == InUse.Mic) return g;
        var line = new Line { X1 = size * 0.08, Y1 = size * 0.12, X2 = size * 0.92, Y2 = size * 0.92, StrokeThickness = Math.Max(1.2, size / 11), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = size, Height = size, Stroke = ink }; if (ink == null) line.Themed(Shape.StrokeProperty, "Text");
        return new Grid { Children = { g, line }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
    /// <summary>What a sign was drawn from: it is drawn again only when this changes.</summary>
    internal static string Look(Status s) => $"{s.Live}|{s.CamOff}|{s.MicOff}|{string.Join(",", s.Using.Select(u => u.Kind).Distinct())}";
    private static IEnumerable<string> Offs(Status s) { if (s.Reds && s.CamOff) yield return InUse.Cam; if (s.Reds && s.MicOff) yield return InUse.Mic; }
    /// <summary>In one small place: the dot, or what is off, with the dot at its corner if something else is still in use.</summary>
    internal static FrameworkElement Mark(Status s, double size)
    {
        var off = Offs(s).ToList(); if (off.Count == 0) return Dot(8); string kind = off.Count > 1 && s.Using.Any(u => u.Kind == InUse.Mic) ? InUse.Mic : off[0]; var g = Symbol(kind, true, size, Off); if (!s.Live) return g;
        var dot = Dot(5); dot.HorizontalAlignment = HorizontalAlignment.Right; dot.VerticalAlignment = VerticalAlignment.Top; dot.Margin = new Thickness(0, -1, -4, 0); return new Grid { Children = { g, dot }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }
    /// <summary>Side by side, where there is room.</summary>
    /// <param name="symbols">The symbols of what is in use instead of the dot.</param>
    internal static void Fill(Panel row, Status s, double size, bool symbols)
    {
        string look = Look(s); if (row.Tag as string == look) return; row.Tag = look; row.Children.Clear(); void Add(FrameworkElement e) { if (row.Children.Count > 0) e.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(e); }
        if (symbols) foreach (var k in InUse.Kinds.Where(k => s.Using.Any(u => u.Kind == k.Key) && !(k.Key == InUse.Cam && s.CamOff) && !(k.Key == InUse.Mic && s.MicOff))) Add(Symbol(k.Key, false, size, On)); else if (s.Live) Add(Dot(8));
        foreach (var k in Offs(s)) Add(Symbol(k, true, size, Off));
    }
    /// <summary>In words, one line for each app and each thing that is off.</summary>
    internal static string Words(Status s) => string.Join("\n", s.Using.GroupBy(u => u.App).Select(a => $"{a.First().Name}: {string.Join(", ", Order(a).Select(NameOf))}").Concat(Offs(s).Select(k => L.T(k == InUse.Cam ? "Camera off" : "Microphone off"))));
    internal static IEnumerable<string> Order(IEnumerable<InUse.Use> all) => InUse.Kinds.Select(k => k.Key).Where(k => all.Any(u => u.Kind == k));
    internal static string Does(IEnumerable<InUse.Use> all) { bool cam = all.Any(u => u.Kind == InUse.Cam), mic = all.Any(u => u.Kind == InUse.Mic); return L.T(cam && mic ? "uses the camera and microphone" : cam ? "uses the camera" : "uses the microphone"); }
    internal static void Page(string kind) => Shell.Open("ms-settings:privacy-" + kind);
}

/// <summary>When something was in use in the last 24 hours, as one thin line.</summary>
internal sealed class Lane : Grid
{
    private sealed class Parts : FrameworkElement
    {
        public List<(double From, double To)> All = new();
        protected override void OnRender(DrawingContext d) { double r = ActualHeight / 2; foreach (var (a, b) in All) { double w = Math.Max(ActualHeight * 0.6, (b - a) * ActualWidth), x = Math.Clamp(a * ActualWidth, 0, Math.Max(0, ActualWidth - w)); d.DrawRoundedRectangle(Uses.On, null, new Rect(x, 0, w, ActualHeight), Math.Min(r, w / 2), r); } }
    }
    public Lane(List<(double From, double To)> parts, string name)
    {
        Height = 7; VerticalAlignment = VerticalAlignment.Center; Children.Add(new Border { CornerRadius = new CornerRadius(3.5) }.Themed(Border.BackgroundProperty, "Track")); Children.Add(new Parts { All = parts });
        var now = DateTime.Now; string At(double x) => now.AddHours((x - 1) * UseLog.Hours).ToString("t"); string says = parts.Count == 0 ? L.T("Not used") : string.Join("\n", parts.TakeLast(12).Select(p => p.To >= 1 ? $"{At(p.From)} – {L.T("now")}" : At(p.From) is var a && At(p.To) is var b && a != b ? $"{a} – {b}" : a));
        ToolTip = says; Background = Brushes.Transparent; AutomationProperties.SetName(this, name + ": " + says.Replace("\n", ", "));
    }
    /// <summary>The times below the lines.</summary>
    internal static Grid Scale(Thickness margin)
    {
        var g = new Grid { Margin = margin }; var now = DateTime.Now; for (int i = 0; i < 5; i++) { var t = Ui.Label("", 10, "SubText"); t.Text = i == 4 ? L.T("now") : now.AddHours(i * 6 - UseLog.Hours).ToString("t"); t.TextTrimming = TextTrimming.None; t.HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center; g.Children.Add(t); if (i is 0 or 4) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) }); Grid.SetColumn(t, i); } else { g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(t, i); } }
        return g;
    }
}

/// <summary>Who uses what, the two switches, and the last 24 hours if they are kept: in the open island, below the symbol in the top bar, and the switches also in Settings.</summary>
internal sealed class UsePanel : StackPanel
{
    private readonly App _app; private readonly StackPanel _apps = new(), _day = new(); private readonly Border _cam, _mic; private readonly bool _only; private string _said = "", _drawn = "";
    /// <param name="only">Only the switches.</param>
    public UsePanel(App app, double width, bool only = false)
    {
        _app = app; _only = only; Width = width; _cam = Ui.Button(new Grid(), () => Uses.Page(InUse.Cam), new Thickness(12, 9, 12, 9), 14); _mic = Ui.Button(new Grid(), () => { if (_app.Status.MicDenied) Uses.Page(InUse.Mic); else Talk.Toggle(_app, true); }, new Thickness(12, 9, 12, 9), 14); ((Knob)_cam).Filled = ((Knob)_mic).Filled = true;
        _cam.ToolTip = L.T("Only Windows can turn the camera off. A click opens its settings."); _mic.ToolTip = L.T("Turns all microphones off or on in Windows, for all apps"); _cam.Margin = new Thickness(0, 0, 4, 0); _mic.Margin = new Thickness(4, 0, 0, 0);
        var two = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Children = { _cam, _mic } }; if (!only) { Children.Add(_apps); two.Margin = new Thickness(0, 8, 0, 0); } Children.Add(two); if (!only) Children.Add(_day);
    }
    public void Fill()
    {
        var s = _app.Status; string now = Uses.Look(s) + string.Join("|", s.Using.Select(u => u.App + u.Kind)); if (now != _said) { _said = now; Tile(_cam, InUse.Cam, s.CamOff); Tile(_mic, InUse.Mic, s.MicOff); } if (_only) return;
        string drawn = $"{now}|{DateTime.Now:HHmm}|{s.Log?.All.Count}"; if (drawn == _drawn) return; _drawn = drawn; Apps(); Day(); // once a minute, for the times
    }
    private void Tile(Border b, string kind, bool off)
    {
        bool used = _app.Status.Using.Any(u => u.Kind == kind), on = used && !off; Brush? ink = on ? Uses.OnGreen : off ? Uses.Off : null; var name = Ui.Label("", 13); name.Text = Uses.NameOf(kind); var state = Ui.Label("", 11.5, on ? "Text" : "SubText"); state.Text = L.T(off ? "Off" : used ? "In use" : "Not in use"); if (on) name.Foreground = state.Foreground = Uses.OnGreen;
        var icon = Uses.Symbol(kind, off, 18, ink); icon.Margin = new Thickness(0, 0, 11, 0); var row = new DockPanel { Children = { icon } }; if (kind == InUse.Cam || _app.Status.MicDenied) { var away = Ui.Glyph("\uE8A7", 10); away.Opacity = 0.6; if (ink != null && on) away.Foreground = ink; DockPanel.SetDock(away, Dock.Right); row.Children.Add(away); }
        row.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, state } }); b.Child = row; if (on) b.Background = Uses.On; else if (off) b.Background = Uses.OffGround; else b.SetResourceReference(Border.BackgroundProperty, "Hover"); AutomationProperties.SetName(b, name.Text + ": " + state.Text);
    }
    private void Apps()
    {
        var s = _app.Status; _apps.Children.Clear(); void Line(Brush? dot, string text, string end) { var t = Ui.Label("", 14); t.Text = text; t.FontWeight = FontWeights.SemiBold; var e = Ui.Label("", 12, "SubText"); e.Text = end; e.Margin = new Thickness(10, 0, 0, 0); var d = Uses.Dot(8, dot); d.Margin = new Thickness(2, 1, 10, 0); DockPanel.SetDock(e, Dock.Right); _apps.Children.Add(new DockPanel { MinHeight = 24, Children = { d, e, t } }); }
        var all = s.Using.GroupBy(u => u.App).OrderBy(a => a.Min(u => u.Since)).ToList(); foreach (var a in all.Take(3)) Line(a.Any(u => u.Kind == InUse.Place || u.Kind == InUse.Cam && !s.CamOff || u.Kind == InUse.Mic && !s.MicOff) ? Uses.On : Uses.Off, a.First().Name, Long(a.Min(u => u.Since))); if (all.Count > 3) Line(Uses.On, L.T("{0} more", all.Count - 3), "");
        if (all.Count == 0) Line(s.CamOff || s.MicOff ? Uses.Off : Brushes.Gray, L.T(s.CamOff && s.MicOff ? "Camera and microphone are off" : s.CamOff ? "Camera is off for all apps" : s.MicOff ? "Microphone is off for all apps" : "Nothing is in use"), "");
        static string Long(DateTime since) => DateTime.UtcNow - since is { TotalMinutes: >= 1 } t ? Wellbeing.Text(t.TotalSeconds) : "";
    }
    private void Day()
    {
        _day.Children.Clear(); if (_app.Status.Log is not { } log) return; var head = Ui.Label("Last 24 hours", 11.5, "SubText"); head.Margin = new Thickness(2, 11, 0, 4); _day.Children.Add(head);
        foreach (var (key, _, name) in InUse.Kinds) { var icon = Uses.Symbol(key, false, 13, null); ((TextBlock)icon).Themed(TextBlock.ForegroundProperty, "SubText"); icon.Width = 26; var lane = new Lane(UseLog.Lane(log.All.Where(i => i.Kind == key), DateTime.UtcNow), L.T(name)); _day.Children.Add(new DockPanel { Height = 20, Children = { icon, lane } }); }
        _day.Children.Add(Lane.Scale(new Thickness(26, 2, 0, 0)));
    }
    /// <summary>Follows by itself while it is in sight.</summary>
    public UsePanel Following() { Loaded += (_, _) => { Fill(); _app.Status.Changed += Fill; }; Unloaded += (_, _) => _app.Status.Changed -= Fill; Fill(); return this; }
}

internal sealed partial class IslandWindow
{
    /// <summary>An app begins: who, and what it uses. It stays for five seconds, as on a phone.</summary>
    private View Begins()
    {
        var icons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; var chip = new Border { Background = Uses.On, Height = 34, MinWidth = 34, Padding = new Thickness(9, 0, 9, 0), CornerRadius = new CornerRadius(Looks.On ? 12 : 9), Child = icons, VerticalAlignment = VerticalAlignment.Center };
        var who = Line(14, 260); who.FontWeight = FontWeights.SemiBold; var does = Line(12.5, 260, "SubText"); var words = new StackPanel { Margin = new Thickness(13, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, Children = { who, does } }; IReadOnlyList<InUse.Use>? had = null;
        return new View { Enter = new(chip, who, does), Root = Row(56, new Thickness(12, 0, 20, 0), chip, words), Fill = () =>
        {
            if (_state.Now?.Uses is not { Count: > 0 } all || all == had) return; had = all; Set(who, all[0].Name); Set(does, Uses.Does(all)); icons.Children.Clear();
            foreach (var kind in Uses.Order(all)) { var g = Uses.Symbol(kind, false, 16, Uses.OnGreen); if (icons.Children.Count > 0) g.Margin = new Thickness(10, 0, 0, 0); icons.Children.Add(g); }
        } };
    }
    private View UseSmall()
    {
        var signs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(7, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 10, 0), signs, text), Fill = () => { Uses.Fill(signs, _app.Status, 12, false); Set(text, _app.Settings.MicTime ? Talk.Time(_app.Status) : ""); text.Visibility = text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } };
    }
    private View UseOpen() { var p = new UsePanel(_app, 330) { Margin = new Thickness(16, 11, 16, 12) }; return new View { Root = p, Fill = p.Fill }; }
}

public sealed partial class TopBarWindow
{
    /// <summary>Below the symbol: the same as in the open island.</summary>
    private void UsePopup() { var p = new UsePanel(_app, 300); p.Fill(); _app.Status.Changed += p.Fill; Popup(_useBox, p, () => _app.Status.Changed -= p.Fill); }
    private void ShowUse()
    {
        var s = _app.Status; bool on = s.Signs && !(_app.IslandShows && _app.Island.HasUse); _useBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (!on) return;
        Uses.Fill(_use, s, 13, true); string time = _app.Settings.MicTime ? Talk.Time(s) : ""; Set(_useTime, time); _useTime.Visibility = time.Length > 0 ? Visibility.Visible : Visibility.Collapsed; string says = Uses.Words(s); _useBox.ToolTip = says; AutomationProperties.SetName(_useBox, says.Replace("\n", ", "));
    }
}

public sealed partial class SettingsWindow
{
    private void PrivacyPage()
    {
        var page = _page; void Redo() { Changed(); Again(page, PrivacyPage); }
        Head("Camera, microphone and location"); Check("Show when an app uses them", S.ShowInUse, v => S.ShowInUse = v, Redo);
        if (S.ShowInUse) { Check("Show for how long", S.MicTime, v => S.MicTime = v); Check("Keep a red sign while the camera or microphone is off", S.UseOff, v => S.UseOff = v); }
        Note("The island names an app that begins to use the camera or microphone. A green dot then stays for as long as it does. Point at the dot to see which app it is. Without the island, the symbols are in the top bar. Pier never listens or watches; it only asks Windows who does.");
        if (S.ShowInUse)
        {
            Head("Turn off for all apps"); Plain(new UsePanel(_app, 400, true) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) }.Following());
            Note("A click on the microphone turns all of them off or on in Windows. The button in Teams or Zoom is separate, and Pier can't see it. Windows lets only its own settings turn the camera off, so a click opens them; Pier then shows that it is off. Windows Hello can still use the camera, and some desktop apps may, too."); Row("Shortcut key for the microphone", KeyBox("micmute"));
        }
        Head("Last 24 hours"); Check("Keep a list of which app used what", S.UseHistory, v => S.UseHistory = v, Redo); Note("Names of apps and times only, in a file on this PC. Pier deletes everything older than 24 hours, and the whole list when you turn this off.");
        if (S.UseHistory && !_listing) Days();
        Head("In Windows"); foreach (var (key, text) in new[] { (InUse.Cam, "Camera access of each app…"), (InUse.Mic, "Microphone access of each app…"), (InUse.Place, "Location access of each app…") }) Push(text, () => Uses.Page(key));
    }
    /// <summary>One line for each app that used something, the last one first.</summary>
    private void Days()
    {
        var log = _app.Status.Log; var now = DateTime.UtcNow; var apps = log?.All.GroupBy(i => i.App).OrderByDescending(a => a.Max(i => i.To ?? DateTime.MaxValue)).ToList(); if (apps == null || apps.Count == 0) { Note("Nothing has been used since the list began."); return; }
        const double Names = 150, Signs = 66, End = 62; var rows = new StackPanel { Margin = new Thickness(16, 10, 16, 10) };
        foreach (var a in apps.Take(30))
        {
            var name = Ui.Label("", 13); name.Text = a.Last().Name; name.Width = Names; var signs = new StackPanel { Orientation = Orientation.Horizontal, Width = Signs }; foreach (var k in InUse.Kinds.Where(k => a.Any(i => i.Kind == k.Key))) { var g = Uses.Symbol(k.Key, false, 13, null); g.Margin = new Thickness(0, 0, 7, 0); g.ToolTip = L.T(k.Name); signs.Children.Add(g); }
            var last = a.Any(i => i.To == null) ? L.T("now") : a.Max(i => i.To!.Value).ToLocalTime().ToString("t"); var end = Ui.Label("", 12, "SubText"); end.Text = last; end.Width = End; end.TextAlignment = TextAlignment.Right; DockPanel.SetDock(end, Dock.Right); rows.Children.Add(new DockPanel { Height = 28, Children = { name, signs, end, new Lane(UseLog.Lane(a, now), a.Last().Name) } });
        }
        rows.Children.Add(Lane.Scale(new Thickness(Names + Signs, 2, End, 0))); Line(rows); Button b = null!; b = Push("Clear the list", () => { log!.Clear(); Again(_pages[_open].Page, PrivacyPage); });
    }
}
