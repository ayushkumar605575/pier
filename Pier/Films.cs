using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Small moving pictures that show what a setting does. A sign beside the setting opens one while the pointer is on it, or with a click or key. Each is drawn from a few rectangles when it is opened, moves only
/// until it closes, and leaves nothing behind.
/// </summary>
internal sealed class Film : Canvas
{
    internal const double Wide = 300, High = 172;
    private static readonly DependencyProperty NowProperty = DependencyProperty.Register("Now", typeof(double), typeof(Film), new PropertyMetadata(0.0, (d, e) => ((Film)d)._frame((double)e.NewValue)));
    private Action<double> _frame = _ => { };

    /// <summary>What each one shows, in words.</summary>
    internal static readonly Dictionary<string, string> Says = new()
    {
        ["halves"] = "Place a window in one half, then pick one for the other half.", ["pairs"] = "Change one of the two, and the other fills the rest.", ["grab"] = "Hold the key and drag from anywhere in the window.",
        ["size"] = "With the right button, the nearest corner moves.", ["align"] = "Near another window, the edges click into line.", ["room"] = "Symbols under the island glide to the other side.",
        ["drop"] = "Press the key and the app slides over your work. Press it again and it goes.", ["stage"] = "The app you choose comes to the middle, and the one before goes to the side.",
    };

    internal Film(string which)
    {
        Width = Wide; Height = High; ClipToBounds = true; IsHitTestVisible = false; Clip = new RectangleGeometry(new Rect(0, 0, Wide, High), 10, 10); Background = new LinearGradientBrush(Color.FromRgb(0x4A, 0x44, 0x80), Color.FromRgb(0xA8, 0x5C, 0x7A), 40);
        _frame = which switch { "halves" => Halves(), "pairs" => Pairs(), "grab" => Grab(), "size" => Size(), "align" => Align(), "room" => Room(), "drop" => Slides(), _ => Stage() }; _frame(0);
    }
    private AnimationClock? _clock;
    /// <summary>The clock is stopped by hand: taking the animation away isn't enough, because WPF lets an endless one run on, 12% of a core, until memory is cleaned up.</summary>
    internal void Play(bool on)
    {
        _clock?.Controller?.Remove(); _clock = null; if (!on) return; var a = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3.6)) { RepeatBehavior = RepeatBehavior.Forever }; System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(a, Motion.Simple ? 20 : 30); _clock = a.CreateClock(); ApplyAnimationClock(NowProperty, _clock);
    }

    // ---- what they are made of -------------------------------------------------------------------------------

    /// <summary>From 0 to 1 while the time goes from a to b, softly.</summary>
    private static double Way(double t, double a, double b) { double x = Math.Clamp((t - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
    /// <summary>There between a and b, and back at the end, so that it begins anew without a jump.</summary>
    private static double Trip(double t, double a, double b, double back = 0.9) => Way(t, a, b) - Way(t, back, 1);
    private static double Mix(double a, double b, double x) => a + (b - a) * x;
    private static readonly Color Paper = Color.FromRgb(0xF4, 0xF3, 0xF6), Tinted = Color.FromRgb(0xF6, 0xDD, 0xB8), Dark = Color.FromRgb(0x1B, 0x19, 0x22);
    private T Add<T>(T e) where T : UIElement { Children.Add(e); return e; }
    /// <summary>A window with a title bar.</summary>
    private Border Win(Color? paper = null)
    {
        var c = paper ?? Paper; var bar = new Border { Height = 11, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)), CornerRadius = new CornerRadius(6, 6, 0, 0) };
        return Add(new Border { Background = new SolidColorBrush(c), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(0.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), Child = bar });
    }
    private Rectangle Free() => Add(new Rectangle { RadiusX = 6, RadiusY = 6, Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255)) });
    private Path Hand() => Add(new Path { Data = Geometry.Parse("M0,0 L0,15 L3.6,11.8 L6,17 L8.4,15.9 L6,10.9 L10.8,10.6 Z"), Fill = Brushes.Black, Stroke = Brushes.White, StrokeThickness = 1.1 });
    /// <summary>A key, dark while it is held.</summary>
    private Border Key(string says)
    {
        var k = Add(new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 3), Child = new TextBlock { Text = says, FontSize = 11, Foreground = Brushes.White } }); SetLeft(k, 10); SetTop(k, High - 28); return k;
    }
    private static void Held(Border key, bool on) { byte a = on ? (byte)0xD0 : (byte)0x40; if (key.Tag is byte was && was == a) return; key.Tag = a; key.Background = new SolidColorBrush(Color.FromArgb(a, 0x10, 0x10, 0x18)); }
    private static void At(FrameworkElement e, double x, double y, double w = double.NaN, double h = double.NaN, double seen = 1) { SetLeft(e, x); SetTop(e, y); if (!double.IsNaN(w)) { e.Width = Math.Max(0, w); e.Height = Math.Max(0, h); } e.Opacity = seen; }

    // ---- the pictures ----------------------------------------------------------------------------------------

    private Action<double> Halves()
    {
        var free = Free(); var small = Win(Tinted); var other = Win(); SetZIndex(other, 0); var one = Win(); var hand = Hand();
        return t =>
        {
            double a = Trip(t, 0.08, 0.25), b = Way(t, 0.3, 0.38) - Way(t, 0.62, 0.68), c = Trip(t, 0.6, 0.76); At(one, Mix(70, 10, a), Mix(34, 14, a), Mix(130, 137, a), Mix(92, 144, a));
            At(free, 153, 14, 137, 144, b); At(small, Mix(163, 153, c), Mix(50, 14, c), Mix(54, 137, c), Mix(40, 144, c), Math.Max(b, c)); At(other, 226, 50, 54, 40, b); double h = Way(t, 0.38, 0.55) - Way(t, 0.9, 1); At(hand, Mix(250, 188, h), Mix(150, 68, h), seen: b);
        };
    }
    private Action<double> Pairs()
    {
        var left = Win(); var right = Win(Tinted); var hand = Hand();
        return t => { double a = Trip(t, 0.2, 0.5, 0.85), b = Trip(t, 0.56, 0.66, 0.85); At(left, 10, 14, Mix(137, 187, a), 144); At(right, Mix(153, 203, b), 14, Mix(137, 87, b), 144); At(hand, Mix(147, 197, a) - 3, 84); };
    }
    private Action<double> Grab()
    {
        var w = Win(); var hand = Hand(); var key = Key("Alt");
        return t => { double a = Trip(t, 0.2, 0.55), x = Mix(24, 140, a), y = Mix(20, 46, a); At(w, x, y, 132, 86); At(hand, x + 70, y + 54); Held(key, t is > 0.12 and < 0.62); };
    }
    private Action<double> Size()
    {
        var w = Win(); var hand = Hand(); var key = Key("Alt");
        return t => { double a = Trip(t, 0.2, 0.55), x = Mix(110, 180, a), y = Mix(70, 104, a); At(w, 40, 22, Mix(130, 200, a), Mix(82, 116, a)); At(hand, 40 + x - 6, 22 + y - 12); Held(key, t is > 0.12 and < 0.62); };
    }
    private Action<double> Align()
    {
        var still = Win(Tinted); var w = Win(); var line = Add(new Rectangle { Fill = Brushes.White }); var hand = Hand();
        return t => { double a = Trip(t, 0.15, 0.45), b = Trip(t, 0.45, 0.49), x = Mix(Mix(178, 145, a), 137, b), y = Mix(Mix(56, 38, a), 30, b); At(still, 22, 30, 111, 100); At(w, x, y, 118, 82); At(line, 10, 28.5, 280, 1.5, b * (1 - Way(t, 0.75, 0.85))); At(hand, x + 60, y + 4); };
    }
    private Action<double> Room()
    {
        var bar = Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)) }); var signs = new Rectangle[4]; for (int i = 0; i < 4; i++) signs[i] = Add(new Rectangle { RadiusX = 8, RadiusY = 8, Fill = new SolidColorBrush(Color.FromArgb(0xD8, 255, 255, 255)) }); var island = Add(new Border { Background = new SolidColorBrush(Dark), CornerRadius = new CornerRadius(0, 0, 14, 14) });
        return t =>
        {
            double a = Trip(t, 0.15, 0.32), b = Trip(t, 0.18, 0.45), wide = Mix(56, 150, a); At(bar, 0, 0, Wide, 26); At(signs[0], 10, 5, 30, 16); At(signs[1], 260, 5, 30, 16); At(signs[2], 222, 5, 30, 16);
            At(signs[3], Mix(184, 46, b), 5, 32, 16); At(island, (Wide - wide) / 2, 0, wide, Mix(24, 44, a));
        };
    }
    private Action<double> Slides()
    {
        var work = Win(); var app = Win(Color.FromRgb(0x2A, 0x2A, 0x36)); var key = Key("F9");
        return t => { double a = Way(t, 0.18, 0.36) - Way(t, 0.7, 0.86); At(work, 46, 26, 208, 118); At(app, 20, Mix(-96, 0, a), 260, 92); Held(key, t is > 0.12 and < 0.2 or > 0.64 and < 0.72); };
    }
    private Action<double> Stage()
    {
        var third = Win(Color.FromRgb(0xCF, 0xE3, 0xDA)); var a = Win(); var b = Win(Tinted); var hand = Hand();
        return t =>
        {
            double x = Trip(t, 0.32, 0.58), h = Way(t, 0.08, 0.26) - Way(t, 0.4, 0.6); At(third, 12, 116, 46, 32); At(a, Mix(84, 12, x), Mix(24, 66, x), Mix(196, 46, x), Mix(126, 32, x)); At(b, Mix(12, 84, x), Mix(66, 24, x), Mix(46, 196, x), Mix(32, 126, x)); At(hand, Mix(170, 34, h), Mix(120, 80, h));
        };
    }
}

public sealed partial class SettingsWindow
{
    private Popup? _film;
    /// <summary>The sign beside a setting that has a picture.</summary>
    private FrameworkElement FilmSign(string which, string about)
    {
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) }; Border b = null!; b = Ui.Button(Ui.Glyph("\uE768", 12), () => { if (_film?.PlacementTarget == b) ShutFilm(); else Open(); }, new Thickness(7, 6, 7, 6), 6); b.Focusable = true; b.VerticalAlignment = VerticalAlignment.Center; b.Margin = new Thickness(0, 0, 4, 0);
        AutomationProperties.SetName(b, L.T("Show how it works") + ": " + L.T(about)); AutomationProperties.SetHelpText(b, L.T(Film.Says[which])); wait.Tick += (_, _) => { wait.Stop(); if (b.IsMouseOver && _film?.PlacementTarget != b) Open(); };
        b.MouseEnter += (_, _) => wait.Start(); b.MouseLeave += (_, _) => { wait.Stop(); if (_film?.PlacementTarget == b) ShutFilm(); }; b.LostKeyboardFocus += (_, _) => { if (_film?.PlacementTarget == b && !b.IsMouseOver) ShutFilm(); }; b.Unloaded += (_, _) => { wait.Stop(); if (_film?.PlacementTarget == b) ShutFilm(); };
        b.KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Space or System.Windows.Input.Key.Enter) { e.Handled = true; if (_film?.PlacementTarget == b) ShutFilm(); else Open(); } else if (e.Key == System.Windows.Input.Key.Escape && _film != null) { e.Handled = true; ShutFilm(); } }; return b;
        void Open()
        {
            ShutFilm(); if (!IsActive && !b.IsMouseOver) return; var film = new Film(which); var says = Ui.Label(Film.Says[which], 12.5); says.TextWrapping = TextWrapping.Wrap; says.Width = Film.Wide; says.Margin = new Thickness(2, 9, 2, 1);
            var box = new Border { Child = new StackPanel { Children = { film, says } }, Padding = new Thickness(11), BorderThickness = new Thickness(1), IsHitTestVisible = false }.Themed(Border.BackgroundProperty, "Panel").Themed(Border.BorderBrushProperty, "Line").Themed(Border.CornerRadiusProperty, "R14");
            _film = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 4, HorizontalOffset = -200, AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false, Child = box, IsOpen = true }; film.Play(true); _film.Closed += (_, _) => film.Play(false);
        }
    }
    private void ShutFilm() { if (_film is not { } f) return; _film = null; f.IsOpen = false; }
}
