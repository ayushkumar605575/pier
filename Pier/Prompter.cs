using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pier;

/// <summary>The user's own text for the teleprompter, in prompter.txt in the settings folder. As private as a note: never in the settings, a log or crash.txt.</summary>
internal static class Script
{
    public const int Most = 60000; private static string FilePath => System.IO.Path.Combine(Settings.Dir, "prompter.txt");
    public static string Read() { try { return File.Exists(FilePath) ? Clean(File.ReadAllText(FilePath)) : ""; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; } }
    private static string Clean(string s) { s = s.Replace("\r\n", "\n").Replace('\r', '\n').Trim(); return s.Length > Most ? s[..Most] : s; }
    public static bool Write(string s)
    {
        s = Clean(s); try { if (s.Length == 0) File.Delete(FilePath); else { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", s); File.Move(FilePath + ".tmp", FilePath, true); } return true; }
        catch (DirectoryNotFoundException) { return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
    /// <summary>How many words it takes to say it. Languages without spaces are counted by their signs.</summary>
    internal static int Words(string s) { int signs = s.Count(c => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF'); return Math.Max(1, s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length + signs / 2); }
}

/// <summary>A reading that is under way. It outlives the island's window, so a change of settings doesn't lose the place.</summary>
internal sealed class Reading(string text)
{
    public string Text { get; } = text; public int Words { get; } = Script.Words(text); public bool Running = true; /// <summary>How far it is, from 0 to 1.</summary>
    public double At; /// <summary>Seconds before it begins to move.</summary>
    public double Wait = 2.5; public bool Over => At >= 1;
}

internal sealed partial class IslandState
{
    public Reading? Reading { get; private set; }
    /// <summary>The teleprompter or the mirror is open. It stays until the user closes it, so messages go to the ordinary pop-up.</summary>
    public bool Holds => Reading != null || Mirror != null;
    /// <summary>The key: begins, stops for a moment, goes on, and closes it at the end.</summary>
    public void Prompt()
    {
        if (Reading is { } r) { if (r.Over) EndPrompt(); else { r.Running = !r.Running; Tell(); } return; }
        string text = Script.Read(); if (text.Length == 0) { ScriptWindow.Open(_app); return; } BeginPrompt(text);
    }
    internal void BeginPrompt(string text) { if (text.Length == 0) return; EndMirror(); _brief.Stop(); Now = null; Reading = new Reading(text); Held(); }
    public void EndPrompt() { if (Reading == null) return; Reading = null; Held(); }
    /// <summary>The teleprompter also stays over a full-screen app, such as a call.</summary>
    private void Held() { _app.IslandHolds(); Tell(); }
}

internal sealed partial class IslandWindow
{
    private const double TextWide = 404, TextHigh = 128;
    /// <summary>The text on its way up. Only the paragraphs in sight are there to be drawn, so a long text costs no more than a short one.</summary>
    private sealed class Roll
    {
        public required Reading Of; public double Long, Pace /* units a second */; public readonly Canvas Sheet = new() { Width = TextWide, Height = TextHigh }; public readonly TranslateTransform Up = new(); public readonly List<(TextBlock Text, double Top, double High)> Parts = new(); public double Drawn = double.NaN; public Action Told = () => { };
        public const double Lead = TextHigh * 0.3;
        public void Step(double dt) { if (!Of.Running) return; if (Of.Wait > 0) { Of.Wait -= dt; return; } Of.At = Math.Min(1, Of.At + dt * Pace / Long); if (Of.Over) { Of.Running = false; Told(); } }
        public void Move(double scale)
        {
            double y = Math.Round(Of.At * Long * scale * 2) / (scale * 2); if (y == Drawn) return; Drawn = y; Up.Y = Lead - y; // half a pixel at a time: at the pace of speech whole ones would look like ticking, and smaller ones cost twice as much
            foreach (var (t, top, high) in Parts) { bool near = top + high > y - Lead - 20 && top < y + TextHigh; if (near == (t.Parent != null)) continue; if (near) Sheet.Children.Add(t); else Sheet.Children.Remove(t); }
        }
    }
    private Roll? _roll;
    private bool Rolls => _roll is { Of.Running: true } && _view?.Key == "prompt";

    private View Prompting()
    {
        var r = _state.Reading!; var s = _app.Settings; var roll = _roll = new Roll { Of = r }; roll.Sheet.RenderTransform = roll.Up; TextOptions.SetTextHintingMode(roll.Sheet, TextHintingMode.Animated); double size = s.PromptSize, y = 0;
        foreach (var p in r.Text.Split('\n'))
        {
            var t = new TextBlock { Text = p, FontSize = size, LineHeight = size * 1.35, Width = TextWide, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }; t.Measure(new Size(TextWide, double.PositiveInfinity)); double high = Math.Max(size * 0.7, t.DesiredSize.Height); if (p.Trim().Length > 0) { Canvas.SetTop(t, y); roll.Parts.Add((t, y, high)); } y += high;
        }
        roll.Long = Math.Max(1, y); double Whole() => r.Words * 60.0 / s.PromptPace; void Paced() => roll.Pace = roll.Long / Whole(); Paced();
        Rectangle Edge(VerticalAlignment at, double from) => new() { Height = 26, Width = TextWide, VerticalAlignment = at, IsHitTestVisible = false, Fill = new LinearGradientBrush(Colors.Black, Color.FromArgb(0, 0, 0, 0), new Point(0, from), new Point(0, 1 - from)) };
        var page = new Grid { Width = TextWide, Height = TextHigh, ClipToBounds = true, Background = Brushes.Transparent, Children = { roll.Sheet, Edge(VerticalAlignment.Top, 0), Edge(VerticalAlignment.Bottom, 1) } }; AutomationProperties.SetName(page, L.T("Teleprompter"));
        var play = Ui.Glyph("", 14); var toggle = Ui.Button(play, () => { if (r.Over) { r.At = 0; r.Wait = 1; r.Running = true; } else r.Running = !r.Running; Decide(); }, new Thickness(11, 6, 11, 6), 14); var left = Line(11.5, 186, "SubText"); left.Margin = new Thickness(6, 0, 0, 0);
        Border Small(string glyph, string name, Action act) { var b = Ui.Button(Ui.Glyph(glyph, 12), act, new Thickness(10, 7, 10, 7), 13); b.ToolTip = L.T(name); AutomationProperties.SetName(b, L.T(name)); return b; }
        void Faster(int by) { s.PromptPace = Math.Clamp(s.PromptPace + by, 60, 260); s.Save(); Paced(); Tell(); }
        void Tell() { Set(play, r.Over ? "\uE72C" : r.Running ? "\uE769" : "\uE768"); string what = L.T(r.Over ? "From the beginning" : r.Running ? "Pause" : "Continue"); AutomationProperties.SetName(toggle, what); toggle.ToolTip = what; int sec = (int)Math.Ceiling((1 - r.At) * Whole()); Set(left, r.Over ? L.T("The end") : $"{sec / 60}:{sec % 60:00}  ·  {L.T("{0} words a minute", s.PromptPace)}"); }
        roll.Told = Tell; var keys = new DockPanel { Margin = new Thickness(0, 3, 0, 0), LastChildFill = false }; void Put(UIElement e, Dock d) { DockPanel.SetDock(e, d); keys.Children.Add(e); }
        Put(toggle, Dock.Left); Put(Small("\uE892", "From the beginning", () => { r.At = 0; r.Wait = 1; Decide(); }), Dock.Left); Put(left, Dock.Left); Put(Small("\uE711", "Close", _state.EndPrompt), Dock.Right); Put(Small("\uE70F", "Edit the text", () => { _state.EndPrompt(); ScriptWindow.Open(_app); }), Dock.Right); Put(Small("\uE710", "Faster", () => Faster(10)), Dock.Right); Put(Small("\uE738", "Slower", () => Faster(-10)), Dock.Right);
        return new View { Root = new StackPanel { Margin = new Thickness(16, 6, 16, 6), Children = { page, keys } }, Second = Tell, Fill = () => { Tell(); roll.Move(_mon.Scale); } };
    }
    /// <summary>The wheel moves the text by lines, also while it runs.</summary>
    private void Turn(int delta) { if (_roll is not { } x) return; x.Of.At = Math.Clamp(x.Of.At - delta / 120.0 * _app.Settings.PromptSize * 1.35 / x.Long, 0, 1); if (!x.Of.Over) x.Of.Wait = Math.Max(x.Of.Wait, 0.4); else x.Of.Running = false; x.Move(_mon.Scale); x.Told(); }

    private bool _unseen;
    /// <summary>While the teleprompter is open, Windows leaves the island out of whatever records or shares the screen. A camera pointed at the screen still sees it.</summary>
    private void Unseen(bool on) { if (on == _unseen) return; _unseen = on; Native.SetWindowDisplayAffinity(_hwnd, on ? 0x11u : 0); }
}

/// <summary>Where the text is written. It is saved when the window closes.</summary>
internal sealed class ScriptWindow : Window
{
    private static ScriptWindow? _open;
    public static void Open(App app) { if (_open == null) { _open = new ScriptWindow(app); _open.Show(); } _open.Activate(); }
    private ScriptWindow(App app)
    {
        Title = L.T("Teleprompter"); Width = 560; Height = 460; MinWidth = 380; MinHeight = 280; Ui.Centre(this); SetResourceReference(BackgroundProperty, "Panel");
        var box = new TextBox { Style = null, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 15, Padding = new Thickness(10), BorderThickness = new Thickness(1), MaxLength = Script.Most, Text = Script.Read() }.Themed(BackgroundProperty, "Card").Themed(ForegroundProperty, "Text").Themed(BorderBrushProperty, "Line").Themed(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "Text"); AutomationProperties.SetName(box, L.T("Text for the teleprompter"));
        var note = Ui.Label("It is saved when you close this window, in a file of its own on this PC.", 12, "SubText"); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 0, 14, 0); var go = new Button { Content = L.T("Start"), Padding = new Thickness(18, 4, 18, 4) }; go.Click += (_, _) => { Close(); if (app.Settings.Island && app.Settings.IslandPrompt) { app.Island.EndPrompt(); app.Island.Prompt(); } };
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(go, Dock.Right); foot.Children.Add(go); foot.Children.Add(note); var head = Ui.Label("Text for the teleprompter"); head.Margin = new Thickness(2, 0, 0, 8);
        var all = new DockPanel { Margin = new Thickness(18) }; DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); all.Children.Add(head); all.Children.Add(foot); all.Children.Add(box); Content = all;
        Loaded += (_, _) => { Activate(); box.Focus(); box.CaretIndex = box.Text.Length; }; PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        string had = box.Text; Closing += (_, e) => { if (box.Text != had && !Script.Write(box.Text)) { e.Cancel = !app.Dispatcher.HasShutdownStarted; Osd.Message("\uE783", L.T("The text couldn't be saved"), null); } }; Closed += (_, _) => _open = null;
    }
}
