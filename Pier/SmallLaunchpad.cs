using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pier;

/// <summary>
/// Launchpad as one search box that grows with the results. The window keeps its size and only the panel in it grows, because Windows shows an empty
/// strip for a moment when a window itself is resized. Where there is no panel, clicks go to what is below. The processor draws it, so that the
/// graphics driver isn't needed, unlike for the full screen.
/// </summary>
internal sealed class SmallLaunchpad : Window, ILaunchpad
{
    private const double Wide = 660, Head = 62, Row = 52, Most = 430, Room = 8;
    private readonly App _app; private readonly Native.MonitorInfo _mon; private readonly IntPtr _hwnd, _before = Native.GetForegroundWindow(); private readonly Finder _find; private readonly TextBox _box;
    private readonly Border _panel; private readonly StackPanel _next = new() { Orientation = Orientation.Horizontal, Height = Row - 8, Margin = new Thickness(18, 0, 18, 8), Visibility = Visibility.Collapsed }; private double _high = Head; private bool _suggests;
    public bool Leaving { get; private set; }

    public SmallLaunchpad(App app, Native.MonitorInfo mon)
    {
        _app = app; _mon = mon; Title = "Launchpad"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; AllowsTransparency = true; Background = Brushes.Transparent; AutomationProperties.SetName(this, "Launchpad");
        _box = new TextBox { FontSize = 19, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var look = new Look((t, strength) => t.SetResourceReference(TextBlock.ForegroundProperty, strength > 0.9 ? "Text" : "SubText"), (b, on) => { if (on) b.SetResourceReference(Border.BackgroundProperty, "Hover"); else b.Background = Brushes.Transparent; }, _ => { });
        _find = new Finder(app, mon, this, _box, Wide - 36, look); _find.View.Margin = new Thickness(12, 0, 0, 10);
        var hint = Ui.Label("Search", 19, "SubText"); hint.IsHitTestVisible = false; hint.Margin = new Thickness(3, 0, 0, 0); _box.TextChanged += (_, _) => hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var glass = Ui.Glyph("\uE721", 18); glass.Margin = new Thickness(22, 0, 14, 0); glass.Opacity = 0.7;
        var all = Ui.Button(Ui.Glyph("\uE71D", 17), Whole, new Thickness(10, 9, 10, 9), 9); all.Margin = new Thickness(8, 0, 13, 0); all.VerticalAlignment = VerticalAlignment.Center; all.ToolTip = L.T("All apps") + " (Tab)"; AutomationProperties.SetName(all, L.T("All apps"));
        var head = new DockPanel { Height = Head }; DockPanel.SetDock(glass, Dock.Left); DockPanel.SetDock(all, Dock.Right); head.Children.Add(glass); head.Children.Add(all); head.Children.Add(new Grid { Children = { _box, hint } });
        var inside = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_next, Dock.Top); inside.Children.Add(head); inside.Children.Add(_next); inside.Children.Add(_find.View);
        _panel = new Border { Child = inside, Height = Head, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Room), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), ClipToBounds = true }.Themed(Border.BackgroundProperty, "Panel").Themed(Border.BorderBrushProperty, "Line"); Content = _panel;
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd, false); double k = mon.Scale; int w = (int)((Wide + 2 * Room) * k), h = Math.Min((int)((Head + Most + 2 * Room) * k), mon.Work.Height); // the box itself stands a little above the middle, where it stays while the list grows
        Ui.Put(_hwnd, mon.Work.Left + (mon.Work.Width - w) / 2, mon.Work.Top + Math.Min((int)(mon.Work.Height * 0.2), mon.Work.Height - h), w, h);
        _find.Changed += Fit;
        Loaded += (_, _) =>
        {
            if (app.Posing) return;
            Native.TakeKeyboard(_hwnd); Activate(); _box.Focus(); if (Moves) _panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop }.Paced());
            if (app.Settings.Suggested) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { _suggests = _find.Suggest(_next); Fit(); });
        };
        Deactivated += (_, _) => { if (!_find.Busy) Finish(); };
    }

    private static bool Moves => SystemParameters.ClientAreaAnimation && !Power.Read().Saver;
    /// <summary>As high as the results need. It goes on from where it is just now, also in the middle of a movement.</summary>
    private void Fit()
    {
        if (Leaving) return; bool searching = _find.Searching; _next.Visibility = _suggests && !searching ? Visibility.Visible : Visibility.Collapsed; _find.View.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        Native.GetWindowRect(_hwnd, out var r); double high = searching ? Math.Min(Head + _find.Height + 14, Math.Min(Head + Most, r.Height / _mon.Scale - 2 * Room)) : _suggests ? Head + Row : Head; if (Math.Abs(high - _high) < 0.5) return; _high = high;
        if (Moves) _panel.BeginAnimation(HeightProperty, new DoubleAnimation(high, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase() }.Paced()); else { _panel.BeginAnimation(HeightProperty, null); _panel.Height = high; }
    }
    /// <summary>On to the full screen with all apps.</summary>
    private void Whole() { Finish(); _app.ToggleLaunchpad(_mon, true); }

    public void Finish()
    {
        if (Leaving) return; Leaving = true; _find.End();
        if (Native.GetForegroundWindow() == _hwnd && Native.IsWindowVisible(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before); // at once, because commands chosen here act on it
        Close();
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { Leaving = true; _find.End(); base.OnClosing(e); }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: if (_find.Press(Key.Escape)) break; if (_box.Text.Length > 0) _box.Text = ""; else Finish(); break;
            case Key.Tab: Whole(); break;
            default: if (_find.Press(e.Key)) break; base.OnPreviewKeyDown(e); return;
        }
        e.Handled = true;
    }
    /// <summary>For snapshots: as if this had been typed.</summary>
    internal void Pose(string text) { _box.Text = text; _panel.BeginAnimation(HeightProperty, null); _panel.Height = _high; }
}
