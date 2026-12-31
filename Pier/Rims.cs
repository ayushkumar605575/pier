using System;
using System.Collections.Generic;
using System.Numerics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using ContainerVisual = Windows.UI.Composition.ContainerVisual;

namespace Pier;

/// <summary>
/// Round frames around live pictures in the look "Soft". Windows draws a live picture always with square corners, above everything else in its window, so a second window lies over it:
/// it holds nothing but a ring for each picture, which covers the corners. Windows draws that, too, so it needs no memory here and costs nothing while it rests.
/// </summary>
internal sealed class Rims : IDisposable
{
    /// <summary>How wide the ring is and how round its inside, in units. The ring must cover the corner: it has to be at least 0.42 of the rounding wide.</summary>
    internal const double Thick = 4, Inside = 9;
    private sealed record Ring(ShapeVisual Pane, CompositionRoundedRectangleGeometry Shape, CompositionSpriteShape Line, CompositionColorBrush Ink);
    private readonly HwndSource? _live; private readonly HwndSource _src; private readonly DesktopWindowTarget _target; private readonly ContainerVisual _root; private readonly Dictionary<int, Ring> _rings = new(); private readonly double _k; private readonly IntPtr _below; private bool _gone;

    /// <summary>Null in the plain look, or if this PC can't do it: then the pictures stay as they are.</summary>
    /// <param name="own">The live pictures get a window of their own, too, because the one below draws itself see-through (AllowsTransparency).</param>
    public static Rims? Over(IntPtr below, Native.RECT at, double k, bool own)
    {
        if (!Looks.On || !Glass.Works) return null;
        try { return new Rims(below, at, k, own); } catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException or NotSupportedException or TypeInitializationException or DllNotFoundException) { return null; }
    }
    private Rims(IntPtr below, Native.RECT at, double k, bool own)
    {
        _k = k; _below = below; if (own) { _live = Make("Pier Pictures", at, below); below = _live.Handle; } _src = Make("Pier Frames", at, below); _target = Glass.Target(_src.Handle); _target.Root = _root = Glass.Compositor().CreateContainerVisual(); _root.RelativeSizeAdjustment = Vector2.One;
    }
    private static HwndSource Make(string name, Native.RECT at, IntPtr below)
    {
        var s = new HwndSource(new HwndSourceParameters(name) { PositionX = at.Left, PositionY = at.Top, Width = Math.Max(1, at.Width), Height = Math.Max(1, at.Height), WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000) });
        Layer.ClickThrough(s); Native.SetWindowLongPtrW(s.Handle, -8, below); return s; // an owned window always stays above its owner
    }
    /// <summary>The window to register the live pictures for, if they have one of their own.</summary>
    public IntPtr Pictures => _live?.Handle ?? IntPtr.Zero;
    public void Place(int x, int y, int w, int h) { if (_gone) return; foreach (var s in new[] { _live, _src }) if (s != null) Native.SetWindowPos(s.Handle, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); }
    /// <summary>
    /// Shows them exactly one step above their window. Shown in the ordinary way they go to the very front and take that window along, over the top bar and the island.
    /// </summary>
    public void Show()
    {
        if (_gone) return; var under = _below; foreach (var s in new[] { _live, _src })
        {
            if (s == null) continue; var over = Native.GetWindow(under, 3); while (over != IntPtr.Zero && (over == _live?.Handle || over == _src.Handle)) over = Native.GetWindow(over, 3); // 3 = the next one above
            Native.SetWindowPos(s.Handle, over == IntPtr.Zero ? new IntPtr(-1) : over, 0, 0, 0, 0, 0x0253); under = s.Handle; // show, without moving, activating or taking the owner along
        }
    }
    /// <summary>The ring around a picture. All in pixels of the window.</summary>
    public void Put(int which, double x, double y, double w, double h, Color ink)
    {
        if (_gone || w < 1 || h < 1) return; double thick = Thick * _k, inside = Math.Min(Inside * _k, Math.Min(w, h) / 2); if (!_rings.TryGetValue(which, out var r)) _rings[which] = r = Add();
        r.Pane.Offset = new Vector3((float)(x - thick), (float)(y - thick), 0); r.Pane.Size = new Vector2((float)(w + 2 * thick), (float)(h + 2 * thick)); // the line is drawn on both sides of its shape, and its inside lies a hair over the edge of the picture
        r.Shape.Offset = new Vector2((float)(thick / 2)); r.Shape.Size = new Vector2((float)(w + thick), (float)(h + thick)); r.Shape.CornerRadius = new Vector2((float)(inside + thick / 2)); r.Line.StrokeThickness = (float)thick + 1; r.Ink.Color = Windows.UI.Color.FromArgb(ink.A, ink.R, ink.G, ink.B); r.Pane.IsVisible = true;
    }
    private Ring Add()
    {
        var c = Glass.Compositor(); var pane = c.CreateShapeVisual(); var shape = c.CreateRoundedRectangleGeometry(); var line = c.CreateSpriteShape(shape); var ink = c.CreateColorBrush(); line.StrokeBrush = ink; pane.Shapes.Add(line); _root.Children.InsertAtTop(pane); return new(pane, shape, line, ink);
    }
    public void Hide(int which) { if (!_gone && _rings.TryGetValue(which, out var r)) r.Pane.IsVisible = false; }
    // ---- the light behind the chosen one (Halo), on its way to the next ------------------------------------------
    internal const double Way = 0.24; private ShapeVisual? _light; private CompositionPropertySet? _ends; private readonly List<IDisposable> _parts = new(); private long _until; private Vector2 _a, _b;
    /// <summary>The light goes from one place to another, over the pictures between them, and is gone at the end; the one behind the picture is there by then. All in pixels of the window.</summary>
    public void Carry(Rect from, Rect to, double round, Color high)
    {
        if (_gone) return; var c = Glass.Compositor(); double length = Motion.Length; Vector2 a = new((float)to.Left, (float)to.Top), b = new((float)to.Right, (float)to.Bottom); if (_light == null) Light(round, high);
        if (Environment.TickCount64 > _until) { Drop(); _a = new Vector2((float)from.Left, (float)from.Top); _b = new Vector2((float)from.Right, (float)from.Bottom); _ends!.InsertVector2("A", _a); _ends.InsertVector2("B", _b); } // otherwise from where it is just now
        var way = a - _a + (b - _b); bool ahead = way.X + way.Y > 0; _a = a; _b = b; _until = Environment.TickCount64 + (long)(Way * 1000 * length); Go("A", a, !ahead); Go("B", b, ahead); // the side in front goes ahead, so it stretches a little
        using var fade = c.CreateScalarKeyFrameAnimation(); fade.InsertKeyFrame(0, 1); fade.InsertKeyFrame(0.75f, 1); fade.InsertKeyFrame(1, 0); fade.Duration = TimeSpan.FromSeconds(Way * 1.3 * length); _light!.StartAnimation("Opacity", fade);
        void Go(string which, Vector2 where, bool first) { using var ease = c.CreateCubicBezierEasingFunction(new Vector2(0.25f, 0.6f), new Vector2(0.3f, 1)); using var move = c.CreateVector2KeyFrameAnimation(); move.InsertKeyFrame(1, where, ease); move.Duration = TimeSpan.FromSeconds(Way * (first ? 0.68 : 1) * length); _ends!.StartAnimation(which, move); }
    }
    /// <summary>Not on its way any more.</summary>
    public void Drop() { if (_gone || _light == null) return; _until = 0; _light.StopAnimation("Opacity"); _light.Opacity = 0; _ends!.StopAnimation("A"); _ends.StopAnimation("B"); }
    private void Light(double round, Color high)
    {
        var c = Glass.Compositor(); _light = c.CreateShapeVisual(); _light.RelativeSizeAdjustment = Vector2.One; _light.Opacity = 0; _root.Children.InsertAtTop(_light); _ends = c.CreatePropertySet(); _ends.InsertVector2("A", Vector2.Zero); _ends.InsertVector2("B", Vector2.One);
        var shape = c.CreateRoundedRectangleGeometry(); shape.CornerRadius = new Vector2((float)round); using var place = c.CreateExpressionAnimation("p.A"); place.SetReferenceParameter("p", _ends); shape.StartAnimation("Offset", place); using var size = c.CreateExpressionAnimation("Max(p.B - p.A, Vector2(1, 1))"); size.SetReferenceParameter("p", _ends); shape.StartAnimation("Size", size); _parts.Add(shape);
        void Add(byte strong, double wide) { var ink = c.CreateColorBrush(Windows.UI.Color.FromArgb(strong, high.R, high.G, high.B)); var s = c.CreateSpriteShape(shape); if (wide == 0) s.FillBrush = ink; else { s.StrokeBrush = ink; s.StrokeThickness = (float)(wide * _k); } _light!.Shapes.Add(s); _parts.Add(s); _parts.Add(ink); }
        if (!Motion.Simple) foreach (double wide in new[] { 26.0, 18, 11, 6 }) Add(0x0C, wide); Add(0x30, 0); Add(0x90, 1.2);
    }

    /// <summary>All of them come softly, or are gone at once. Windows does the movement.</summary>
    public void Fade(bool on)
    {
        if (_gone) return; _root.StopAnimation("Opacity"); _root.Opacity = 0; if (!on) return; using var move = Glass.Compositor().CreateScalarKeyFrameAnimation(); move.InsertKeyFrame(1, 1); move.Duration = TimeSpan.FromSeconds(0.14 * Motion.Length); _root.StartAnimation("Opacity", move);
    }
    public void Dispose()
    {
        if (_gone) return; _gone = true; foreach (var r in _rings.Values) { r.Pane.Dispose(); r.Line.Dispose(); r.Shape.Dispose(); r.Ink.Dispose(); } _rings.Clear(); _light?.Dispose(); foreach (var p in _parts) p.Dispose(); _ends?.Dispose(); _root.Dispose(); _target.Dispose(); _src.Dispose(); _live?.Dispose();
    }
}
