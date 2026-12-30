using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Pier;

/// <summary>The designs of the resting island, which the user chooses in Settings. Only the looks differ: what reacts to the pointer is always the whole height.</summary>
internal sealed partial class IslandWindow
{
    /// <summary>"u": all of it hangs from the edge of the screen. "circle" and "flower": the signs are free of it. "float": the pill is, too. A sign that is alone always looks like those beside the pill.</summary>
    internal static readonly (string Key, string Name)[] Forms = { ("circle", "Circle"), ("u", "U shape"), ("float", "Circle, music too"), ("flower", "Flower") };
    /// <summary>What marks its place while nothing is going on. "": nothing, the window is hidden then.</summary>
    internal static readonly (string Key, string Name)[] Idles = { ("", "Nothing"), ("dot", "Small dot"), ("pill", "Small pill"), ("line", "Thin line") };
    private const double Above = 2, Below = 1; // the room around what is free. In the bar, which is one unit higher than the island, that is the same above and below

    private readonly string _form, _idle; private Spring _lift /* 0: attached to the edge, 1: free of it */, _nap; // 1: only the mark is left
    private readonly RectangleGeometry _brim = new(); // around a free pill, so that the pointer still meets it at the edge of the screen
    private readonly Path _petals = new Path { Visibility = Visibility.Collapsed }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island"); private readonly ScaleTransform _bloom = new(); private readonly TranslateTransform _stem = new();

    private static Geometry Flower(double low)
    {
        double size = (low - Above - Below) / 21, x = low / 2, y = (low + Above - Below) / 2; var g = new StreamGeometry();
        using (var c = g.Open()) for (int i = 0; i < 120; i++) { double t = i * Math.PI / 60, r = (10.4 + 0.9 * Math.Cos(8 * t)) * size; var p = new Point(x + r * Math.Cos(t), y + r * Math.Sin(t)); if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, false, true); }
        g.Freeze(); return g;
    }
    // ---- the look "Soft": the island takes the colour of the look, always its dark one -------------------------
    /// <summary>The colours of what is in it. Light text on a dark ground, whatever the theme.</summary>
    internal void Paint()
    {
        void Set(string key, Color c) { if (Resources[key] is SolidColorBrush had && had.Color == c) return; var b = new SolidColorBrush(c); b.Freeze(); Resources[key] = b; }
        if (!Looks.On) { Card = Ink("#FF1D1D20"); CardOver = Ink("#FF2A2A2E"); foreach (var (key, colour) in new[] { ("Text", "#FFFFFFFF"), ("SubText", "#FFA8ABB0"), ("Hover", "#2EFFFFFF"), ("Track", "#FF45484E"), ("Off", "#FF5E626A") }) Resources[key] = Ink(colour); if (!Theme.Dark && _app.Settings.Accent.Length == 0) Resources["Accent"] = Ink("#FF4C9BFF"); return; }
        var high = Looks.High(_app.Settings); foreach (var key in new[] { "Text", "SubText", "Hover", "Track", "Off", "Line" }) Set(key, Looks.Night(key, high)); Set("Accent", high); Set("Soft", Color.FromArgb(0x48, high.R, high.G, high.B)); Set("OnAccent", Theme.Read(Looks.Ink(high)) ?? Colors.White); _high = Ink(Theme.Write(high)); Card = Ink(Theme.Write(Looks.Night("Panel", high))); CardOver = Ink(Theme.Write(Looks.Night("Track", high)));
    }
    /// <summary>A symbol on a ground of its own, as large as the lines beside it.</summary>
    private static FrameworkElement Chip(FrameworkElement icon, double size)
    {
        if (!Looks.On) return icon; icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 3), Child = icon, VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Soft");
    }
    /// <summary>A button as a pill: filled for what one would most likely choose, faint for the rest.</summary>
    private static Border Full(Border b, bool main, params TextBlock[] words)
    {
        if (!Looks.On) return b; ((Knob)b).Filled = true; b.SizeChanged += (_, e) => b.CornerRadius = new CornerRadius(e.NewSize.Height / 2); /* a larger one would make an egg of it */ b.BorderThickness = default; b.SetResourceReference(Border.BackgroundProperty, main ? "Accent" : "Hover"); foreach (var w in words) w.SetResourceReference(TextBlock.ForegroundProperty, main ? "OnAccent" : "Text"); return b;
    }

    /// <summary>The ground of a sign beside the pill.</summary>
    private static FrameworkElement Ground(string form, double low) => form switch
    {
        "u" => new Border { CornerRadius = new CornerRadius(0, 0, low / 2, low / 2) }.Themed(Border.BackgroundProperty, "Island"),
        "flower" => new Path { Data = Flower(low) }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island"),
        _ => new Ellipse { Width = low - Above - Below, Height = low - Above - Below, Margin = new Thickness(0, Above, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island")
    };
    /// <summary>A sign on its ground, in the middle of it.</summary>
    private static Grid Signed(string form, double low, FrameworkElement mark) => new() { Children = { Ground(form, low), new Grid { Margin = new Thickness(0, form == "u" ? 0 : Above - Below, 0, 0), Children = { mark } } } };

    /// <summary>The pill itself. The upper corners of an attached one are above the screen: flat at its edge, so that the pointer meets it there.</summary>
    private static void Shape(RectangleGeometry g, double mid, double w, double h, double low, double free, double petals, double scale)
    {
        double r = Math.Min(h / 2, Radius), alone = free * Math.Clamp((low + 8 - w) / 8, 0, 1), top = -r, bottom = h, side = 0; petals *= alone;
        if (free > 0) { top = (1 - free) * -r + free * Math.Round(Above * scale) / scale + petals; bottom = h - free * Math.Round(Below * scale) / scale - petals; side = alone * (Above + Below) / 2 + petals; }
        double high = Math.Max(0, bottom - top), wide = Math.Max(0, w - 2 * side); g.Rect = new Rect(mid - wide / 2, top, wide, high); g.RadiusX = g.RadiusY = Math.Min(r, high / 2);
    }
    /// <summary>The mark of an idle island, in the middle of the bar or at the edge.</summary>
    private static Rect Mark(string idle, double mid, double low) { double y = (low + Above - Below) / 2; return idle switch { "dot" => new Rect(mid - 3, y - 3, 6, 6), "pill" => new Rect(mid - 18, y - 5, 36, 10), _ => new Rect(mid - 20, -3, 40, 6) }; }
    /// <summary>On the way between the pill and the mark.</summary>
    private static void Nap(RectangleGeometry g, Rect mark, double nap, double grown)
    {
        if (nap <= 0) return; var a = g.Rect; double By(double from, double to) => from + (to - from) * nap; double w = mark.Width * grown, h = mark.Height * grown;
        double wide = By(a.Width, w), high = By(a.Height, h); g.Rect = new Rect(By(a.X, mark.X + (mark.Width - w) / 2), By(a.Y, mark.Y + (mark.Y < 0 ? 0 : (mark.Height - h) / 2)), wide, high); g.RadiusX = g.RadiusY = Math.Min(By(g.RadiusX, Math.Min(w, h) / 2), Math.Min(wide, high) / 2);
    }
    /// <summary>Whether what rests in the pill is free of the edge.</summary>
    private bool Free(bool alone) => _form == "float" || alone && _form != "u";

    private void Grow(double low) { if (_form != "flower") return; _petals.Data = Flower(low); _bloom.CenterX = low / 2; _bloom.CenterY = (low + Above - Below) / 2; _petals.RenderTransform = new TransformGroup { Children = { _bloom, _stem } }; }
    private void Bloom(double mid, double w, double free)
    {
        if (_form != "flower") return; double alone = free * Math.Clamp((_low + 8 - w) / 8, 0, 1) * (1 - Math.Clamp(_nap.At * 2, 0, 1)); _petals.Visibility = alone > 0.01 && _h.At > _low * 0.8 ? Visibility.Visible : Visibility.Collapsed; _bloom.ScaleX = _bloom.ScaleY = alone; _stem.X = mid - _low / 2;
    }

    /// <summary>The same for the mark of an idle island.</summary>
    internal static FrameworkElement SketchIdle(string idle)
    {
        var c = new Canvas { Width = 196, Height = 25, ClipToBounds = true }; if (idle.Length == 0) return c; var r = Mark(idle, 98, 24); double round = Math.Min(r.Width, r.Height) / 2; c.Children.Add(new Path { Data = new RectangleGeometry(r, round, round) }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island")); return c;
    }

    /// <summary>A small picture of a design for Settings, drawn with the same shapes.</summary>
    internal static FrameworkElement Sketch(string form)
    {
        const double low = 24, wide = 196, mid = wide / 2, pill = 96; var c = new Canvas { Width = wide, Height = 25, ClipToBounds = true, SnapsToDevicePixels = true }; void Add(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        void Beside(double x, string glyph, Brush ink) { var t = Ui.Glyph(glyph, form == "flower" ? 11 : 12); t.Foreground = ink; t.HorizontalAlignment = HorizontalAlignment.Center; var g = Signed(form, low, t); g.Width = g.Height = low; Add(g, x, 0); }
        var body = new RectangleGeometry(); double free = form == "float" ? 1 : 0; Shape(body, mid, pill, low, low, free, 0, 1); c.Children.Add(new Path { Data = body }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island")); double left = mid - pill / 2;
        Add(new Border { Width = 17, Height = 17, CornerRadius = new CornerRadius(5), Background = new LinearGradientBrush(Color.FromRgb(255, 138, 61), Color.FromRgb(122, 60, 255), 45) }, left + 5, free > 0 ? 4 : 3);
        Add(new Border { Width = 42, Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, Opacity = 0.85 }, left + 28, free > 0 ? 10.5 : 10); Add(new Beat { Playing = true }, left + 76, free > 0 ? 6.5 : 6);
        Beside(left - 5 - low, "\uE8B7", Blue); Beside(left + pill + 5, "\uE916", Orange); foreach (var x in new[] { left - 5 - low - 10 - 2, left + pill + 5 + low + 10 - 2 }) Add(new Ellipse { Width = 4, Height = 4 }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island"), x, 10);
        return c;
    }
}
