using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Pier;

/// <summary>
/// The look "Soft violet" (Settings.Look): its colours, rounder pop-ups, quick settings as tiles and a music card in the colour of the cover. And how pop-ups spring open, in any look.
/// Colours and corners cost nothing. A movement lasts a third of a second and runs only once.
/// </summary>
internal static class Looks
{
    public const string Violet = "violet";
    private static readonly (string Key, string Dark, string Light)[] Colours =
    {
        ("DockFill", "#C8201F33", "#D0F1EFFC"), ("DockEdge", "#38D9D2FF", "#60FFFFFF"), ("BarFill", "#FF1A1929", "#FFECEAF8"), ("Text", "#FFF3F2FA", "#FF1C1A2B"), ("SubText", "#FFABA9C6", "#FF625F7D"), ("Panel", "#FF201F33", "#FFF8F7FF"), ("Hover", "#24DCD6FF", "#164B3FA0"),
        ("Accent", "#FF8B7BF0", "#FF6A55E0"), ("Page", "#FF191827", "#FFEFEDFA"), ("Card", "#FF262540", "#FFFFFFFF"), ("Line", "#22D9D2FF", "#1C3A2F80"), ("Track", "#FF3E3C5C", "#FFDAD7EC"), ("Off", "#FF6B688F", "#FF9995B8")
    };
    public static void Colour(Settings s, Dictionary<string, string> c, bool dark) { if (s.Look == Violet) foreach (var (k, d, l) in Colours) c[k] = dark ? d : l; }
    /// <summary>Its own highlight colour.</summary>
    public static string Built(bool dark) { var (_, d, l) = Array.Find(Colours, x => x.Key == "Accent"); return dark ? d : l; }
    public static bool On => ((App)Application.Current).Settings.Look == Violet;

    // ---- pop-ups ------------------------------------------------------------------------------------------------

    private const double Way = 16, Lasts = 0.3, Fades = 0.12; private const int Steps = 5;
    public static bool Springs(Settings s) => s.PopSpring && !Power.Read().Saver;
    /// <summary>
    /// The pop-up fades in, drops into its place and swings a little. Windows moves the finished window, so only the few steps of the fade are drawn: moving or enlarging what is
    /// in it instead had to draw all of it for every frame, which took half a processor core. Call it right after the pop-up was opened.
    /// </summary>
    public static void Spring(System.Windows.Controls.Primitives.Popup pop, UIElement inside)
    {
        if (PresentationSource.FromVisual(inside) is not System.Windows.Interop.HwndSource src || !Native.GetWindowRect(src.Handle, out var at)) return; double scale = src.CompositionTarget?.TransformToDevice.M22 ?? 1, length = Lasts * Motion.Length; int drawn = 0, step = 0; long start = 0;
        IEasingFunction ease = Motion.Simple ? new CubicEase { EasingMode = EasingMode.EaseOut } : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 }; Pacer pace = null!; pace = new Pacer(Frame) { Limit = Motion.Rate() }; inside.Opacity = 0; Move(0); pace.Start();
        void Move(double t) { int y = (int)Math.Round((ease.Ease(t) - 1) * Way * scale); if (y == drawn) return; drawn = y; Native.SetWindowPos(src.Handle, IntPtr.Zero, at.Left, at.Top + y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
        void Frame()
        {
            if (!pop.IsOpen || src.IsDisposed) { pace.Stop(); return; } long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (start == 0) start = now; double gone = (now - start) / (double)System.Diagnostics.Stopwatch.Frequency, t = Math.Min(1, gone / length); // counted from the first frame: opening took its time
            int s = Math.Min(Steps, 1 + (int)(gone / Fades * Steps)); if (s != step) { step = s; inside.Opacity = (double)s / Steps; } Move(t); if (t >= 1) pace.Stop();
        }
    }

    // ---- tiles --------------------------------------------------------------------------------------------------

    /// <summary>A wide tile: a round symbol, what it is and how it stands.</summary>
    public static Border Wide(string glyph, string name, string state, bool on, Action act)
    {
        var icon = Ui.Glyph(glyph, 15); icon.HorizontalAlignment = HorizontalAlignment.Center; if (on) icon.Foreground = Brushes.White; var round = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = icon }.Themed(Border.BackgroundProperty, on ? "Accent" : "Track");
        var title = Ui.Label(name, 12.5); title.FontWeight = FontWeights.SemiBold; title.TextTrimming = TextTrimming.CharacterEllipsis; var words = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 88, Children = { title } };
        if (state.Length > 0) words.Children.Add(new TextBlock { Text = state, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "SubText")); return Tile(new StackPanel { Orientation = Orientation.Horizontal, Children = { round, words } }, act, new Thickness(9, 9, 6, 9), state.Length > 0 ? L.T(name) + ", " + state : L.T(name));
    }
    /// <summary>A small tile, filled while the thing is on.</summary>
    public static Border Small(string glyph, string name, bool? on, Action act)
    {
        var icon = Ui.Glyph(glyph, 17); icon.HorizontalAlignment = HorizontalAlignment.Center; var text = Ui.Label(name, 10.5, "SubText"); text.TextAlignment = TextAlignment.Center; text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 28; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(0, 5, 0, 0); if (on == true) icon.Foreground = text.Foreground = Brushes.White;
        var t = Tile(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } }, act, new Thickness(3), on == null ? L.T(name) : L.T(name) + ", " + L.T(on == true ? "On" : "Off"), on == true); t.Height = 68; return t;
    }
    private static Border Tile(UIElement inside, Action act, Thickness pad, string says, bool full = false)
    {
        var over = Ui.Button(inside, act, pad, 14); AutomationProperties.SetName(over, says); return new Border { CornerRadius = new CornerRadius(14), Margin = new Thickness(3), Child = over }.Themed(Border.BackgroundProperty, full ? "Accent" : "Hover");
    }
    /// <summary>The tiles in as many equal columns.</summary>
    public static UIElement Rows(int columns, params UIElement[] all) { var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns }; foreach (var x in all) g.Children.Add(x); return g; }
    /// <summary>A thick slider with its symbol inside.</summary>
    public static FrameworkElement Thick(Slider s, string glyph)
    {
        s.Style = (Style)Application.Current.FindResource("Thick"); s.Width = double.NaN; var icon = Ui.Glyph(glyph, 15); icon.Foreground = Brushes.White; icon.IsHitTestVisible = false; icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(10, 0, 0, 0); return new Grid { Margin = new Thickness(3, 5, 3, 3), Children = { s, icon } };
    }

    // ---- the colour of a cover ----------------------------------------------------------------------------------

    /// <summary>The colour that stands out in a picture, bright enough to be seen on black. Null if it has none, as a black and white one.</summary>
    public static Color? Tint(ImageSource? picture)
    {
        if (picture is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } b) return null;
        try
        {
            var small = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(16.0 / b.PixelWidth, 16.0 / b.PixelHeight)), PixelFormats.Bgr32, null, 0); int w = small.PixelWidth, h = small.PixelHeight; if (w is < 1 or > 40 || h is < 1 or > 40) return null; var p = new byte[w * h * 4]; small.CopyPixels(p, w * 4, 0); return Tint(p);
        }
        catch (Exception e) when (Board.Odd(e)) { return null; }
    }
    /// <summary>Pixels count by how colourful they are, so a grey background doesn't take part. In blue, green, red and an empty one.</summary>
    internal static Color? Tint(byte[] p)
    {
        double r = 0, g = 0, b = 0, sum = 0; for (int i = 0; i + 3 < p.Length; i += 4) { int most = Math.Max(p[i], Math.Max(p[i + 1], p[i + 2])), least = Math.Min(p[i], Math.Min(p[i + 1], p[i + 2])); double n = (most - least) / 255.0; n *= n; b += p[i] * n; g += p[i + 1] * n; r += p[i + 2] * n; sum += n; }
        if (sum < p.Length / 4 * 0.004) return null; r /= sum; g /= sum; b /= sum; double k = 215 / Math.Max(1, Math.Max(r, Math.Max(g, b))); byte To(double v) => (byte)Math.Min(255, v * k + 25); return Color.FromRgb(To(r), To(g), To(b));
    }
    /// <summary>The cover turns over to that of the next song: half of the way with the old picture, half with the new one.</summary>
    public static void Turn(Border b, Action change)
    {
        var t = new ScaleTransform(1, 1); b.RenderTransformOrigin = new Point(0.5, 0.5); b.RenderTransform = t; var half = TimeSpan.FromMilliseconds(170); var away = new DoubleAnimation(1, 0, half) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } }.Paced();
        away.Completed += (_, _) => { change(); t.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, half) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }, FillBehavior = FillBehavior.Stop }.Paced()); t.ScaleX = 1; }; t.BeginAnimation(ScaleTransform.ScaleXProperty, away);
    }
}
