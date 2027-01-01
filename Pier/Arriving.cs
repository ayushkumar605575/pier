using System;
using System.Windows;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// How something new arrives in the island: its sign springs up, a bell swings, and the text glides in beside it, one line after the other. It uses the frames in which the island grows
/// anyway and a few more, moves only render transforms, and leaves nothing behind. In "Efficient" the bell keeps still, and without Windows' animation effects or on battery saver all of it stands at once.
/// </summary>
internal sealed class Arriving
{
    internal const double Lasts = 0.75; private readonly ScaleTransform _grow = new(); private readonly RotateTransform _swing = new(); private readonly UIElement _sign; private readonly (UIElement Of, TranslateTransform By)[] _lines;
    public Arriving(FrameworkElement sign, params FrameworkElement[] lines)
    {
        _sign = sign; sign.RenderTransformOrigin = new Point(0.5, 0.5); sign.RenderTransform = new TransformGroup { Children = { _grow, _swing } };
        _lines = Array.ConvertAll(lines, l => { var by = new TranslateTransform(); l.RenderTransform = by; return ((UIElement)l, by); });
    }
    /// <summary>The sign, then the lines.</summary>
    public FrameworkElement[] Parts => [(FrameworkElement)_sign, .. Array.ConvertAll(_lines, l => (FrameworkElement)l.Of)];
    /// <summary>How large the sign is, how far it swings and how much of it is seen.</summary>
    public static (double Size, double Angle, double Seen) Sign(double t, bool bell)
    {
        if (t >= Lasts) return (1, 0, 1); double left = 1 - t / Lasts, up = t - 0.05;
        return (up <= 0 ? 0.4 : 1 - 0.6 * Math.Exp(-9 * up) * Math.Cos(15 * up), bell && !Motion.Simple ? 20 * Math.Exp(-3.2 * t) * left * Math.Sin(21 * t) : 0, Math.Clamp(t / 0.12, 0, 1));
    }
    /// <summary>How far a line still has to go, and how much of it is seen.</summary>
    public static (double By, double Seen) Line(double t, int i, double scale)
    {
        if (t >= Lasts) return (0, 1); double at = Math.Max(0, t - 0.07 - i * 0.05); return (Math.Round(12 * Math.Exp(-11 * at) * (1 - t / Lasts) * scale) / scale, Math.Clamp(at / 0.16, 0, 1));
    }
    /// <param name="t">Seconds since it came.</param>
    /// <param name="bell">A bell swings from its upper end.</param>
    public void Move(double t, bool bell, double scale)
    {
        var (size, angle, seen) = Sign(t, bell); _grow.ScaleX = _grow.ScaleY = size; _sign.Opacity = seen; _swing.CenterY = -((FrameworkElement)_sign).ActualHeight * 0.4; _swing.Angle = angle;
        for (int i = 0; i < _lines.Length; i++) (_lines[i].By.X, _lines[i].Of.Opacity) = Line(t, i, scale);
    }
}
