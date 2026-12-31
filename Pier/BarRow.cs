using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// One side of the top bar. Its symbols stand in a row; in the look "Soft" those that belong together share a rounded ground, with a little room to the next. It is one panel that draws all of
/// them, so a symbol that comes or goes needs no element of its own around it, and the order may be any that the user chose: neighbours of the same kind join, wherever they are.
/// </summary>
internal sealed class BarRow : Panel
{
    private const double Between = 6, Inside = 4; // from ground to ground, and from its end to the first symbol
    private static readonly Dictionary<string, int> Kinds = new()
    {
        ["song"] = 1, ["speed"] = 2, ["meters"] = 2, ["focus"] = 3, ["time"] = 3, ["awake"] = 3, ["spaces"] = 4, ["tray"] = 5, ["eject"] = 6, ["keys"] = 6, ["use"] = 6, ["volume"] = 6, ["network"] = 6, ["battery"] = 6, ["devices"] = 6, ["search"] = 7, ["quick"] = 7, ["clock"] = 8
    };
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(BarRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HighProperty = DependencyProperty.Register("High", typeof(Brush), typeof(BarRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly bool _grouped = Looks.On; private readonly Dictionary<UIElement, int> _kinds = new(); private List<(double From, double To, int Kind)> _grounds = new();

    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register("Edge", typeof(Brush), typeof(BarRow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    private bool? _floats;
    public BarRow() => Float(false);
    /// <summary>Without a strip behind them, the grounds are pills of their own, like the parts of the dock. With one they are only a little lighter than it, and the clock has the highlight colour.</summary>
    public void Float(bool on)
    {
        if (!_grouped || _floats == on) return; _floats = on; this.Themed(FillProperty, on ? "DockFill" : "Hover").Themed(HighProperty, on ? "DockFill" : "Soft"); if (on) this.Themed(EdgeProperty, "DockEdge"); else ClearValue(EdgeProperty);
    }
    /// <summary>Another place or number of grounds.</summary>
    public event Action? Changed;
    internal int Count => _grounds.Count;
    internal IEnumerable<Rect> Grounds => _grounds.Select(g => new Rect(g.From, 0, g.To - g.From, RenderSize.Height));
    // ---- while the bar comes or goes (TopBarWindow.Sweep) -----------------------------------------------------
    private List<TranslateTransform>? _lifts;
    /// <summary>Each ground, with what is on it, can now be moved up and down by itself. Drawn once: afterwards only the places change.</summary>
    internal void Loose()
    {
        if (_lifts?.Count == _grounds.Count) return; _lifts = _grounds.Select(_ => new TranslateTransform()).ToList(); InvalidateVisual();
        foreach (UIElement e in InternalChildren) { double x = VisualTreeHelper.GetOffset(e).X; int i = _grounds.FindIndex(g => x >= g.From && x < g.To); e.RenderTransform = i < 0 || e.DesiredSize.Width == 0 ? Transform.Identity : _lifts[i]; }
    }
    internal void Lift(int ground, double y) { if (_lifts != null && ground < _lifts.Count) _lifts[ground].Y = y; }
    internal double Lifted(int ground) => _lifts != null && ground < _lifts.Count ? _lifts[ground].Y : 0;
    /// <summary>All in one piece again.</summary>
    internal void Fixed() { if (_lifts == null) return; _lifts = null; foreach (UIElement e in InternalChildren) e.RenderTransform = Transform.Identity; InvalidateVisual(); }

    /// <summary>What this belongs to; two of the same kind beside each other share their ground.</summary>
    public void Kind(UIElement e, string key) => _kinds[e] = Kinds.GetValueOrDefault(key);
    private int Of(UIElement e) => _kinds.GetValueOrDefault(e);

    private double Walk(Action<UIElement, double>? put, List<(double, double, int)>? grounds)
    {
        double x = 0, from = 0; int kind = -1; void End() { if (kind < 0) return; x += Inside; grounds?.Add((from, x, kind)); }
        foreach (UIElement e in InternalChildren)
        {
            double w = e.DesiredSize.Width; if (_grouped && w > 0 && Of(e) != kind) { End(); if (kind >= 0) x += Between; from = x; x += Inside; kind = Of(e); } put?.Invoke(e, x); x += w;
        }
        End(); return x;
    }
    protected override Size MeasureOverride(Size room)
    {
        double high = 0; foreach (UIElement e in InternalChildren) { e.Measure(new Size(double.PositiveInfinity, room.Height)); high = Math.Max(high, e.DesiredSize.Height); } return new Size(Walk(null, null), high);
    }
    protected override Size ArrangeOverride(Size size)
    {
        var grounds = new List<(double, double, int)>(); Walk((e, x) => e.Arrange(new Rect(x, 0, e.DesiredSize.Width, size.Height)), grounds); if (!grounds.SequenceEqual(_grounds)) { _grounds = grounds; InvalidateVisual(); Changed?.Invoke(); } return size;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double high = RenderSize.Height, round = high / 2; var edge = GetValue(EdgeProperty) is Brush b && high > 2 ? new Pen(b, 1) : null; double half = edge != null ? 0.5 : 0; // the line lies within the pill
        for (int i = 0; i < _grounds.Count; i++)
        {
            var (from, to, kind) = _grounds[i]; bool loose = _lifts != null && i < _lifts.Count; if (loose) dc.PushTransform(_lifts![i]);
            dc.DrawRoundedRectangle((Brush?)GetValue(kind == 8 ? HighProperty : FillProperty), edge, new Rect(from + half, half, to - from - 2 * half, high - 2 * half), round, round); if (loose) dc.Pop();
        }
    }
}
