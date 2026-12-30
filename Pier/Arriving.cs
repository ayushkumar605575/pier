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
    /// <param name="t">Seconds since it came.</param>
    /// <param name="bell">A bell swings from its upper end.</param>
    public void Move(double t, bool bell, double scale)
    {
        if (t >= Lasts) { _grow.ScaleX = _grow.ScaleY = 1; _swing.Angle = 0; _sign.Opacity = 1; foreach (var (of, by) in _lines) { by.X = 0; of.Opacity = 1; } return; }
        double left = 1 - t / Lasts, up = t - 0.05, size = up <= 0 ? 0.4 : 1 - 0.6 * Math.Exp(-9 * up) * Math.Cos(15 * up); _grow.ScaleX = _grow.ScaleY = size; _sign.Opacity = Math.Clamp(t / 0.12, 0, 1);
        if (bell && !Motion.Simple) { _swing.CenterY = -((FrameworkElement)_sign).ActualHeight * 0.4; _swing.Angle = 20 * Math.Exp(-3.2 * t) * left * Math.Sin(21 * t); }
        for (int i = 0; i < _lines.Length; i++) { double at = Math.Max(0, t - 0.07 - i * 0.05); _lines[i].By.X = Math.Round(12 * Math.Exp(-11 * at) * left * scale) / scale; _lines[i].Of.Opacity = Math.Clamp(at / 0.16, 0, 1); }
    }
}
