using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pier;

/// <summary>Shown once, the first time Pier runs. Every choice takes effect straight away behind it.</summary>
internal sealed class WelcomeWindow : Window
{
    private readonly App _app; private readonly StackPanel _body = new() { Margin = new Thickness(32, 26, 32, 26) };
    private Settings S => _app.Settings;

    public WelcomeWindow(App app)
    {
        _app = app; Title = L.T("Welcome to Pier"); Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; SetResourceReference(BackgroundProperty, "Page");
        var title = Ui.Label("Welcome to Pier", 24); title.FontWeight = FontWeights.SemiBold; _body.Children.Add(title);
        var sub = Ui.Label("Pick what you like. It changes straight away, and everything is in Settings later.", 13, "SubText"); sub.TextWrapping = TextWrapping.Wrap; sub.Margin = new Thickness(0, 4, 0, 14); _body.Children.Add(sub);
        Cards("Where should the dock be?", new[] { ("bottom", "Bottom"), ("left", "Left"), ("right", "Right") }, S.DockEdge, v => S.DockEdge = v, (key, c) => Screen(c, key, "#FF7FA7D8", "#FF35506F", "#F0F2F2F2"));
        Cards("Light or dark?", new[] { ("system", "Match Windows"), ("light", "Light"), ("dark", "Dark") }, S.Appearance, v => S.Appearance = v, (key, c) => { if (key != "dark") Screen(c, "bottom", "#FFDCE6F2", "#FFB9CCE4", "#FFFFFFFF"); if (key != "light") { var half = key == "dark" ? c : new Canvas { Width = 118, Height = 70, Clip = new RectangleGeometry(new Rect(59, 0, 59, 70)) }; Screen(half, "bottom", "#FF2B3340", "#FF161A21", "#FF4A505A"); if (half != c) c.Children.Add(half); } });
        var card = new StackPanel(); _body.Children.Add(new Border { Child = card, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(0, 16, 0, 0) }.Themed(Border.BackgroundProperty, "Card").Themed(Border.BorderBrushProperty, "Line"));
        void Check(string t, string more, bool v, Action<bool> set)
        {
            if (card.Children.Count > 0) card.Children.Add(new Border { Height = 1, Margin = new Thickness(16, 0, 0, 0) }.Themed(Border.BackgroundProperty, "Line")); var c = new CheckBox { IsChecked = v, VerticalAlignment = VerticalAlignment.Center }; Ui.Switched(c, on => { set(on); _app.ApplySettings(); }); System.Windows.Automation.AutomationProperties.SetName(c, L.T(t));
            var row = new DockPanel { Margin = new Thickness(16, 9, 14, 9) }; DockPanel.SetDock(c, Dock.Right); row.Children.Add(c); var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) }; text.Children.Add(Ui.Label(t)); var m = Ui.Label(more, 11.5, "SubText"); m.TextWrapping = TextWrapping.Wrap; text.Children.Add(m); row.Children.Add(text); card.Children.Add(row);
        }
        Check("Hide the Windows taskbar while Pier runs", "It comes back when you quit Pier.", S.HideTaskbar, v => S.HideTaskbar = v);
        Check("Show the top bar", "Clock, volume, battery and quick settings.", S.TopBar, v => S.TopBar = v);
        Check("Stage Manager", "One app in front, the others as live pictures at the side.", S.Stage, v => S.Stage = v);
        Check("Window shortcuts", "Ctrl+Alt with an arrow key puts a window on half the screen.", Snapper.Suggested.All(x => S.Hotkeys.GetValueOrDefault(x.Action) == x.Keys), v => { if (v) Snapper.UseSuggested(S); else foreach (var (a, k) in Snapper.Suggested) if (S.Hotkeys.GetValueOrDefault(a) == k) S.Hotkeys.Remove(a); });
        Check("Start when I sign in", "Pier opens by itself after you sign in to Windows.", Startup.Enabled, v => Startup.Enabled = v);
        var foot = new DockPanel { Margin = new Thickness(0, 18, 0, 0) }; var done = new Button { Content = L.T("Done"), IsDefault = true, Padding = new Thickness(26, 7, 26, 8) }; done.Click += (_, _) => Close(); DockPanel.SetDock(done, Dock.Right); foot.Children.Add(done);
        var note = Ui.Label("Pier never connects to the internet.", 12, "SubText"); foot.Children.Add(note); _body.Children.Add(foot); Content = _body;
        void Frame() { int dark = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(Ui.Handle(this), 20, ref dark, 4); } SourceInitialized += (_, _) => Frame(); Activated += (_, _) => Frame();
    }

    private void Cards(string head, (string Key, string Name)[] all, string now, Action<string> set, Action<string, Canvas> draw)
    {
        var h = Ui.Label(head, 13.5); h.FontWeight = FontWeights.SemiBold; h.Margin = new Thickness(0, 12, 0, 8); _body.Children.Add(h); var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, name) in all)
        {
            var pic = new Canvas { Width = 118, Height = 70, Clip = new RectangleGeometry(new Rect(0, 0, 118, 70), 6, 6) }; draw(key, pic); var t = new TextBlock { Text = L.T(name), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) }.Themed(TextBlock.ForegroundProperty, "Text");
            var b = new RadioButton { GroupName = head, IsChecked = key == now, Style = (Style)FindResource("Choice"), Margin = new Thickness(0, 0, 12, 0), Content = new StackPanel { Children = { pic, t } } }; System.Windows.Automation.AutomationProperties.SetName(b, L.T(name)); Ui.Switched(b, on => { if (!on) return; set(key); _app.ApplySettings(); }); row.Children.Add(b);
        }
        _body.Children.Add(row);
    }
    /// <summary>A tiny drawing of a desktop with the dock on one side.</summary>
    private static void Screen(Canvas c, string edge, string from, string to, string dock)
    {
        static Color C(string s) => (Color)ColorConverter.ConvertFromString(s);
        c.Children.Add(new Rectangle { Width = 118, Height = 70, Fill = new LinearGradientBrush(C(from), C(to), 60) }); bool side = edge != "bottom"; var d = new Border { Width = side ? 12 : 62, Height = side ? 46 : 12, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(C(dock)) }; var icons = new StackPanel { Orientation = side ? Orientation.Vertical : Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var k in new[] { "#FF4C9BFF", "#FFFF9A3C", "#FF3DBE6B", "#FFF0569B", "#FF9B6BFF" }.Take(side ? 4 : 5)) icons.Children.Add(new Rectangle { Width = 7, Height = 7, RadiusX = 2, RadiusY = 2, Margin = new Thickness(side ? 0 : 2, side ? 2 : 0, side ? 0 : 2, side ? 2 : 0), Fill = new SolidColorBrush(C(k)) });
        d.Child = icons; Canvas.SetLeft(d, edge switch { "left" => 4, "right" => 102, _ => 28 }); Canvas.SetTop(d, side ? 12 : 54); c.Children.Add(d);
    }
}
