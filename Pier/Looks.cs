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
/// The look "Soft" (Settings.Look): all its colours come from one, the highlight colour, which can be that of the wallpaper; rounder corners, a dock in pills, a bar in groups, glass behind
/// pop-ups and menus (Frost.cs), quick settings as tiles and a music card in the colour of the cover. And how pop-ups spring open, in any look.
/// Colours and corners cost nothing. A movement lasts a third of a second and runs only once.
/// </summary>
internal static class Looks
{
    public const string Soft = "violet"; // its first name, which is in the settings of whoever chose it then
    public const string Wall = "wallpaper";
    public static bool On => ((App)Application.Current).Settings.Look == Soft;

    // ---- colours ------------------------------------------------------------------------------------------------

    // Hue comes from the highlight colour. Saturation and lightness, in percent, and how much of it covers what is behind are here.
    private static readonly (string Key, (double S, double L, double A) Dark, (double S, double L, double A) Light)[] Shades =
    {
        ("Page", (20, 12, 1), (45, 95.5, 1)), ("Panel", (24, 16, 1), (60, 98.5, 1)), ("Card", (24, 20, 1), (0, 100, 1)), ("Line", (60, 90, 0.13), (45, 30, 0.12)), ("Hover", (70, 92, 0.13), (45, 43, 0.1)), ("Track", (21, 30, 1), (35, 88, 1)), ("Off", (20, 48, 1), (20, 65, 1)),
        ("Text", (30, 96, 1), (22, 14, 1)), ("SubText", (20, 74, 1), (14, 41, 1)), ("DockFill", (26, 16, 0.7), (60, 97, 0.8)), ("DockEdge", (60, 90, 0.2), (0, 100, 0.4)), ("BarFill", (24, 13, 1), (45, 94, 1)), ("Sheet", (26, 14, 0.72), (60, 97, 0.78)), ("Island", (22, 11.5, 1), (22, 11.5, 1))
    };
    private const double Violet = 250;
    /// <summary>Puts the look's colours over the built-in ones. The highlight colour is the user's own, that of the wallpaper, or violet.</summary>
    public static void Colour(Settings s, Dictionary<string, string> c, bool dark)
    {
        Color? from = Theme.Read(s.Accent == Wall ? s.WallColour : s.Accent == "windows" ? c["Accent"] : s.Accent); bool given = from != null && s.Accent != Wall;
        if (s.Look != Soft) { if (s.Accent == Wall && from is { } w) c["Accent"] = Bright(w, dark); return; }
        var (h, much) = Tone(from); foreach (var (k, d, l) in Shades) { var (sat, light, a) = dark ? d : l; c[k] = Hsl(h, sat * much, light, a); } if (!given) c["Accent"] = from is { } f ? Bright(f, dark) : Built(dark);
    }
    /// <summary>The colours of the look as they are on a dark ground, for the island, which is dark in the light theme, too.</summary>
    public static Color Night(string key, Color accent) { var (h, much) = Tone(accent); var (_, (sat, light, a), _) = Array.Find(Shades, x => x.Key == key); return (Color)ColorConverter.ConvertFromString(Hsl(h, sat * much, light, a)); }
    /// <summary>The highlight colour as it is on a dark ground.</summary>
    public static Color High(Settings s) { var now = (Application.Current.Resources["Accent"] as SolidColorBrush)?.Color ?? Colors.White; return Theme.Dark || s.Accent is not ("" or Wall) ? now : Theme.Read(s.Accent == Wall && Theme.Read(s.WallColour) is { } w ? Bright(w, true) : Built(true)) ?? now; }
    /// <summary>Its own highlight colour.</summary>
    public static string Built(bool dark) => Bright(dark ? Color.FromRgb(0x8F, 0x7B, 0xEF) : Color.FromRgb(0x6A, 0x55, 0xE0), dark);
    /// <summary>Hue, and how colourful the whole look is: a grey highlight colour gives a nearly grey look.</summary>
    private static (double Hue, double Much) Tone(Color? c) { if (c is not { } x) return (Violet, 1); var (h, s, _) = Parts(x); return s < 0.03 ? (225, 0.25) : (h, Math.Clamp(0.25 + s * 1.9, 0.25, 1)); }
    /// <summary>A colour of the same hue that stands out on the dark or the light ground.</summary>
    private static string Bright(Color c, bool dark)
    {
        var (h, s, _) = Parts(c); double sat = Math.Min(dark ? 78 : 68, s * 160), light = dark ? 71 : 56; if (!dark) while (light > 30 && Weight((Color)ColorConverter.ConvertFromString(Hsl(h, sat, light, 1))) > 0.26) light -= 2; // yellow and green are far brighter than blue
        return Hsl(h, sat, light, 1);
    }
    /// <summary>White or a very dark shade, whichever can be read on this colour.</summary>
    public static string Ink(Color on) { if (Weight(on) < 0.34) return "#FFFFFFFF"; var (h, s, _) = Parts(on); return Hsl(h, Math.Min(45, s * 100), 10, 1); }
    /// <summary>How bright it looks, from 0 to 1.</summary>
    private static double Weight(Color c) { static double Line(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * Line(c.R) + 0.7152 * Line(c.G) + 0.0722 * Line(c.B); }
    private static (double H, double S, double L) Parts(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), d = most - least, l = (most + least) / 2; if (d < 0.001) return (0, 0, l);
        return ((most == r ? (g - b) / d + 6 : most == g ? (b - r) / d + 2 : (r - g) / d + 4) % 6 * 60, d / (1 - Math.Abs(2 * l - 1)), l);
    }
    private static string Hsl(double h, double s, double l, double a)
    {
        s = Math.Clamp(s / 100, 0, 1); l = Math.Clamp(l / 100, 0, 1); int At(double n) { double k = (n + h / 30) % 12; return (int)Math.Round(255 * (l - s * Math.Min(l, 1 - l) * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1))); } return $"#{(int)Math.Round(a * 255):X2}{At(0):X2}{At(8):X2}{At(4):X2}";
    }

    // ---- corners ------------------------------------------------------------------------------------------------

    /// <summary>Every radius that Pier uses, and what it is in this look. As resources "R6" and so on, so an open window follows, too.</summary>
    private static readonly (int Plain, double Soft)[] Corners = { (4, 7), (5, 8), (6, 10), (7, 13), (8, 13), (9, 14), (10, 18), (11, 16), (12, 16), (14, 18), (16, 22), (18, 24) };
    /// <summary>For what is made anew each time it is shown.</summary>
    internal static CornerRadius R(int plain) => Application.Current.Resources["R" + plain] is CornerRadius r ? r : new CornerRadius(plain);
    internal static void Round(Settings s)
    {
        foreach (var (plain, soft) in Corners) { var want = new CornerRadius(s.Look == Soft ? soft : plain); if (Application.Current.Resources["R" + plain] is not CornerRadius had || had != want) Application.Current.Resources["R" + plain] = want; }
        object key = SystemParameters.MenuPopupAnimationKey; if (s.Look == Soft) Application.Current.Resources[key] = System.Windows.Controls.Primitives.PopupAnimation.None; else Application.Current.Resources.Remove(key); // menus open like the pop-ups then
    }

    // ---- the colour of the wallpaper ------------------------------------------------------------------------------

    /// <summary>
    /// Works out the colour of the wallpaper, on another thread, and only when there is another one. The picture is read once, tiny, together with the one for Launchpad.
    /// </summary>
    internal static async void Look(App app)
    {
        try
        {
            string? now = await System.Threading.Tasks.Task.Run(static () => LaunchpadWindow.Small() is { } p ? Best(p.Bits) : Plain()); if (now == null || app.Settings.Accent != Wall || Alike(app.Settings.WallColour, now)) return;
            app.Settings.WallColour = now; app.Settings.Save(); app.Recolour();
        }
        catch (Exception e) when (Board.Odd(e)) { }
    }
    /// <summary>Tools that look after OLED screens move the picture by a few pixels again and again, which gives nearly the same colour each time: not worth drawing everything anew.</summary>
    internal static bool Alike(string had, string now) => Theme.Read(had) is { } a && Theme.Read(now) is { } b && Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 30;
    /// <summary>A desktop without a picture has one colour.</summary>
    private static string? Plain()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors"); var p = (k?.GetValue("Background") as string)?.Split(' '); return p is { Length: 3 } && byte.TryParse(p[0], out var r) && byte.TryParse(p[1], out var g) && byte.TryParse(p[2], out var b) ? Theme.Write(Color.FromRgb(r, g, b)) : null;
    }
    /// <summary>
    /// The hue that most of the colourful pixels have, not the average of all, which for a blue sky over red rocks would be a violet that is nowhere in the picture. In blue, green, red and an empty one.
    /// A picture without colours gives a grey.
    /// </summary>
    internal static string Best(byte[] p)
    {
        const int Parts24 = 24; var weight = new double[Parts24]; var red = new double[Parts24]; var green = new double[Parts24]; var blue = new double[Parts24]; double all = 0;
        for (int i = 0; i + 3 < p.Length; i += 4)
        {
            var c = Color.FromRgb(p[i + 2], p[i + 1], p[i]); var (h, _, l) = Parts(c); double most = Math.Max(c.R, Math.Max(c.G, c.B)), n = (most - Math.Min(c.R, Math.Min(c.G, c.B))) / 255; n *= Math.Sqrt(n) * (l < 0.08 ? 0.2 : 1); // how colourful, with nearly black ones hardly counting
            int at = (int)(h / 360 * Parts24) % Parts24; weight[at] += n; red[at] += c.R * n; green[at] += c.G * n; blue[at] += c.B * n; all += n;
        }
        if (all <= p.Length / 4 * 0.003) return "#FF8E9299"; double Near(double[] v, int i) => v[(i + Parts24 - 1) % Parts24] + v[i] + v[(i + 1) % Parts24]; int best = 0; for (int i = 1; i < Parts24; i++) if (Near(weight, i) > Near(weight, best)) best = i;
        double sum = Near(weight, best); return Theme.Write(Color.FromRgb((byte)(Near(red, best) / sum), (byte)(Near(green, best) / sum), (byte)(Near(blue, best) / sum)));
    }

    // ---- live pictures ------------------------------------------------------------------------------------------

    /// <summary>Behind this element of the same canvas, with the same size. Nowhere without one.</summary>
    /// <param name="by">Another one was chosen, so it goes there. Without: the one it is behind has moved.</param>
    public static void Under(this Halo halo, FrameworkElement? e, Rims? by = null) => halo.Put(e == null ? null : new Rect(Canvas.GetLeft(e), Canvas.GetTop(e), e.Width, e.Height), by);
    /// <summary>The icon and name of a window as a pill, for a dark ground.</summary>
    public static Border Named(Settings s, UIElement inside) { var p = Night("Panel", High(s)); p.A = 0xB4; return new Border { Child = inside, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)), Background = new SolidColorBrush(p), Padding = new Thickness(8, 0, 11, 0), HorizontalAlignment = HorizontalAlignment.Center }; }

    // ---- pop-ups ------------------------------------------------------------------------------------------------

    private const double Way = 16, Lasts = 0.3, Fades = 0.12; private const int Steps = 5;
    public static bool Springs(Settings s) => s.PopSpring && !Power.Read().Saver;
    /// <summary>Whether what comes and goes in this look moves: icons of the dock, the top bar, Launchpad.</summary>
    public static bool Lively(Settings s) => On && s.Lively && !Motion.Simple && !Power.Read().Saver;
    /// <summary>
    /// The pop-up fades in, drops into its place and swings a little. Windows moves the finished window, so only the few steps of the fade are drawn: moving or enlarging what is
    /// in it instead had to draw all of it for every frame, which took half a processor core. Call it right after the pop-up was opened.
    /// </summary>
    /// <param name="up">It opens upwards, so it comes from below.</param>
    public static void Spring(Func<bool> open, UIElement inside, bool up = false)
    {
        if (PresentationSource.FromVisual(inside) is not System.Windows.Interop.HwndSource src || !Native.GetWindowRect(src.Handle, out var at)) { inside.Opacity = 1; return; } double scale = src.CompositionTarget?.TransformToDevice.M22 ?? 1, length = Lasts * Motion.Length; int drawn = 0, step = 0; long start = 0;
        IEasingFunction ease = Motion.Simple ? new CubicEase { EasingMode = EasingMode.EaseOut } : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 }; Pacer pace = null!; pace = new Pacer(Frame) { Limit = Motion.Rate() }; inside.Opacity = 0; Move(0); pace.Start();
        void Move(double t) { int y = (int)Math.Round((ease.Ease(t) - 1) * (up ? -Way : Way) * scale); if (y == drawn) return; drawn = y; Native.SetWindowPos(src.Handle, IntPtr.Zero, at.Left, at.Top + y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
        void Frame()
        {
            if (!open() || src.IsDisposed) { pace.Stop(); return; } long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (start == 0) start = now; double gone = (now - start) / (double)System.Diagnostics.Stopwatch.Frequency, t = Math.Min(1, gone / length); // counted from the first frame: opening took its time
            int s = Math.Min(Steps, 1 + (int)(gone / Fades * Steps)); if (s != step) { step = s; inside.Opacity = (double)s / Steps; } Move(t); if (t >= 1) pace.Stop();
        }
    }

    /// <summary>What is in a pop-up whose glass grows (Frost.From) appears once there is room for it, in as few steps as Spring takes.</summary>
    public static void Appear(Func<bool> open, UIElement inside)
    {
        int step = 0; inside.Opacity = 0; var t = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(0.21 * Motion.Length) }; // before that the glass isn't there yet, and it would stand beside it
        t.Tick += (_, _) => { if (!open()) { t.Stop(); return; } t.Interval = TimeSpan.FromSeconds(Fades / Steps); inside.Opacity = (double)++step / Steps; if (step == Steps) t.Stop(); }; t.Start();
    }

    // ---- tiles --------------------------------------------------------------------------------------------------

    /// <summary>A wide tile: a round symbol, what it is and how it stands.</summary>
    /// <param name="flip">What a click on the round symbol does, if that isn't the same.</param>
    public static Border Wide(string glyph, string name, string state, bool on, Action act, Action? flip = null)
    {
        var icon = Ui.Glyph(glyph, 15); icon.HorizontalAlignment = HorizontalAlignment.Center; if (on) icon.Themed(TextBlock.ForegroundProperty, "OnAccent"); var round = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Child = icon }.Themed(Border.BackgroundProperty, on ? "Accent" : "Track"); FrameworkElement sign = round; if (flip != null) { round.Child = null; var k = Ui.Button(icon, flip, new Thickness(0), 17); k.Width = k.Height = 34; ((Knob)k).Filled = true; k.SetResourceReference(Border.BackgroundProperty, on ? "Accent" : "Track"); icon.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetName(k, L.T(name) + ", " + L.T(on ? "On" : "Off")); k.ToolTip = L.T(on ? "Turn off" : "Turn on"); sign = k; }
        var title = Ui.Label(name, 12.5); title.FontWeight = FontWeights.SemiBold; title.TextTrimming = TextTrimming.CharacterEllipsis; var words = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 88, Children = { title } };
        if (state.Length > 0) words.Children.Add(new TextBlock { Text = state, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "SubText")); return Tile(new StackPanel { Orientation = Orientation.Horizontal, Children = { sign, words } }, act, new Thickness(9, 9, 6, 9), state.Length > 0 ? L.T(name) + ", " + state : L.T(name));
    }
    /// <summary>A small tile, filled while the thing is on.</summary>
    /// <param name="name">Translated already.</param>
    public static Border Small(FrameworkElement icon, string name, bool? on, Action act)
    {
        icon.HorizontalAlignment = HorizontalAlignment.Center; var text = Ui.Label("", 10.5, "SubText"); text.Text = name; text.TextAlignment = TextAlignment.Center; text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 28; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(0, 5, 0, 0); if (on == true) { if (icon is TextBlock) icon.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent"); text.Themed(TextBlock.ForegroundProperty, "OnAccent"); }
        var t = Tile(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } }, act, new Thickness(3), on == null ? name : name + ", " + L.T(on == true ? "On" : "Off"), on == true); t.Height = 68; return t;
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
        s.Style = (Style)Application.Current.FindResource("Thick"); s.Width = double.NaN; var icon = Ui.Glyph(glyph, 15); void Ink() => icon.SetResourceReference(TextBlock.ForegroundProperty, s.Value > s.Minimum + (s.Maximum - s.Minimum) * 0.07 ? "OnAccent" : "Text"); Ink(); s.ValueChanged += (_, _) => Ink(); /* nearly at the left the fill no longer reaches it */ icon.IsHitTestVisible = false; icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center; icon.Margin = new Thickness(10, 0, 0, 0); return new Grid { Margin = new Thickness(3, 5, 3, 3), Children = { s, icon } };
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

/// <summary>What lies behind the chosen picture or row: a tinted ground that glows a little. The glow is some fine lines, each fainter than the last, because the processor would blur a real one again for each choice.</summary>
internal sealed class Halo : FrameworkElement
{
    private const int Lines = 9; private const double Step = 1.8; private Rect _is; private Rims? _by; private System.Windows.Threading.DispatcherTimer? _wait; private readonly Color _high; private readonly Brush _fill; private readonly Pen _edge; private readonly Pen[] _glow; private readonly double _round;
    public Halo(Color high, double round, bool glows = true)
    {
        _round = round; _high = high; IsHitTestVisible = false; Visibility = Visibility.Collapsed; Brush Of(double a) { var b = new SolidColorBrush(Color.FromArgb((byte)a, high.R, high.G, high.B)); b.Freeze(); return b; }
        _fill = Of(0x3C); _edge = new Pen(Of(0x78), 1); _edge.Freeze(); _glow = Enumerable.Range(0, glows ? Lines : 0).Select(i => { var p = new Pen(Of(0x30 * Math.Pow(1 - (i + 0.5) / Lines, 2)), Step + 0.1); p.Freeze(); return p; }).ToArray();
    }
    /// <summary>A shape that the ground leaves free: a picture that lies beneath instead of above. Counted from the corner of the light.</summary>
    public Geometry? Hole;
    /// <summary>Where it is, in its canvas. Null: nowhere.</summary>
    /// <param name="by">Another one was chosen, and these carry the light there: Windows draws it on the way. Drawing it here for each frame took two thirds of a core in a window as large as the screen.</param>
    public void Put(Rect? at, Rims? by = null)
    {
        _wait?.Stop(); if (at is not { } r) { _by?.Drop(); Visibility = Visibility.Collapsed; return; } double k = VisualTreeHelper.GetDpi(this).DpiScaleX; double On(double v) => Math.Round(v * k) / k; r = new Rect(new Point(On(r.Left), On(r.Top)), new Point(On(r.Right), On(r.Bottom)));
        bool there = Visibility != Visibility.Collapsed && _is.Width > 0; var from = _is; if (_is != r || Hole != null) { _is = r; InvalidateVisual(); }
        if (by == null || !there || !Looks.Lively(((App)Application.Current).Settings)) { _by?.Drop(); Visibility = Visibility.Visible; return; }
        Visibility = Visibility.Hidden; _by = by; by.Carry(new Rect(from.X * k, from.Y * k, from.Width * k, from.Height * k), new Rect(r.X * k, r.Y * k, r.Width * k, r.Height * k), _round * k, _high);
        if (_wait == null) { _wait = new(System.Windows.Threading.DispatcherPriority.Render); _wait.Tick += (_, _) => { _wait.Stop(); Visibility = Visibility.Visible; }; } _wait.Interval = TimeSpan.FromSeconds(Rims.Way * 0.85 * Motion.Length); _wait.Start();
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w = _is.Width, h = _is.Height; if (w < 4 || h < 4) return; dc.PushTransform(new TranslateTransform(_is.X, _is.Y)); for (int i = 0; i < _glow.Length; i++) { double by = (i + 0.5) * Step; dc.DrawRoundedRectangle(null, _glow[i], new Rect(-by, -by, w + 2 * by, h + 2 * by), _round + by, _round + by); }
        var ground = new Rect(0.5, 0.5, w - 1, h - 1); if (Hole == null) dc.DrawRoundedRectangle(_fill, _edge, ground, _round, _round); else { dc.DrawGeometry(_fill, null, new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { new RectangleGeometry(ground, _round, _round), Hole } }); dc.DrawRoundedRectangle(null, _edge, ground, _round, _round); } dc.Pop();
    }
}
