using System;
using System.Collections.Generic;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using ContainerVisual = Windows.UI.Composition.ContainerVisual;

namespace Pier;

// How the island moves with Windows' help: what it shows becomes a few pictures, and Windows moves those (see Paint). WPF lays everything out as it will be at the end and draws it once, unseen, so that the pointer
// meets what comes. The springs, and with them the movement, are the same either way: at any moment WPF can go on where the pictures are (Land).
internal sealed partial class IslandWindow
{
    private DesktopWindowTarget? _upon; private ContainerVisual? _roof; private Flight? _flight; private readonly List<Flight> _landed = new(); /* landed, but still seen */ private static bool _grounded; private readonly RectangleGeometry _path = new(); private const double Around = 24; // the colour of a cover reaches this far over its view
    /// <summary>What Windows draws in this window, above what WPF draws.</summary>
    private ContainerVisual Roof() { if (_roof != null) return _roof; _upon = Glass.Target(_hwnd, true); return (ContainerVisual)(_upon.Root = _roof = Glass.Compositor().CreateContainerVisual()); }
    private void Fold() { _flight?.Dispose(); _flight = null; foreach (var f in _landed) f.Dispose(); _landed.Clear(); _roof?.Dispose(); _upon?.Dispose(); } // closing what they are in would close them as well
    private static bool Refused(Exception e) => e is System.Runtime.InteropServices.COMException or InvalidOperationException or InvalidCastException or NotSupportedException;

    private sealed class Flight : IDisposable
    {
        public readonly ContainerVisual Root = Glass.Compositor().CreateContainerVisual(), Pill = Glass.Compositor().CreateContainerVisual(); public Sheet? Old, Now; public readonly List<(Sheet Is, Rect At)> Parts = new(); public readonly List<(Spot Of, Sheet Is, Rect At)> Signs = new();
        private readonly CompositionRoundedRectangleGeometry _edge = Glass.Compositor().CreateRoundedRectangleGeometry(); private readonly SpriteVisual _ground = Glass.Compositor().CreateSpriteVisual(); private readonly double _k;
        public Flight(Color ground, double k)
        {
            _k = k; var size = new Vector2((float)(Wide * k), (float)((Tall + Around) * k)); _ground.Size = Pill.Size = size; _ground.Brush = Glass.Compositor().CreateColorBrush(Windows.UI.Color.FromArgb(ground.A, ground.R, ground.G, ground.B)); Pill.Clip = Glass.Compositor().CreateGeometricClip(_edge); Pill.Children.InsertAtTop(_ground); Root.Children.InsertAtTop(Pill);
        }
        public void Cut(Rect r, double round) { _edge.Offset = new((float)(r.X * _k), (float)(r.Y * _k)); _edge.Size = new((float)(r.Width * _k), (float)(r.Height * _k)); _edge.CornerRadius = new((float)(round * _k)); }
        /// <summary>At a place of its own, made smaller or larger around a point of it.</summary>
        public void Put(Sheet s, Rect at, double zoom, Point around, double seen) { s.Put((around.X + (at.X - around.X) * zoom) * _k, (around.Y + (at.Y - around.Y) * zoom) * _k, at.Width * zoom * _k, at.Height * zoom * _k); s.V.Opacity = (float)seen; }
        public void Dispose() { Root.IsVisible = false; Old?.Dispose(); Now?.Dispose(); foreach (var (s, _) in Parts) s.Dispose(); foreach (var (_, s, _) in Signs) s.Dispose(); _ground.Brush?.Dispose(); _ground.Dispose(); _edge.Dispose(); Root.Dispose(); /* and the pill in it */ }
    }

    private static bool Live(View? v) => v?.Key is "prompt" or "mirror";
    private bool CanFly => Glass.Works && !_grounded && !Motion.Simple && !App.Snapping && IsVisible && _form != "flower" && _nap.At == 0 && _nap.To == 0 && _beatUntil == 0 && !Rolls && !_sliding && !Live(_view) && !Live(_old) && (_strip == null || _belt.At == _belt.To);

    /// <summary>Something else is to be shown: from here on Windows moves it, if it can.</summary>
    private void Fly()
    {
        if (!CanFly || _view == null || TryFindResource("Island") is not SolidColorBrush ground) { Land(); return; }
        var before = _flight; _flight = null; var f = new Flight(ground.Color, _mon.Scale);
        try
        {
            Lower(); Stand(_view); if (_old != null) Stand(_old); _strip?.Move(_belt.At, _mon.Scale); var parts = Arrives ? _view.Enter!.Parts : Array.Empty<FrameworkElement>(); if (parts.Length > 0) _view.Enter!.Move(Arriving.Lasts, false, _mon.Scale);
            foreach (var s in _spots) s.Box.Visibility = s.Size.At > 0.01 || s.Size.To > 0 ? Visibility.Visible : Visibility.Collapsed; UpdateLayout();
            if (_old != null) { f.Old = Take(_old.Root, Around); f.Pill.Children.InsertAtTop(f.Old.V); }
            var made = new List<(Sheet, Rect)>(); foreach (var p in parts) made.Add((Take(p, 0), new Rect(p.TranslatePoint(default, _root), p.RenderSize))); foreach (var p in parts) p.Opacity = 0; f.Now = Take(_view.Root, Around); foreach (var p in parts) p.Opacity = 1;
            f.Pill.Children.InsertAtTop(f.Now.V); f.Parts.AddRange(made); foreach (var (s, _) in made) f.Pill.Children.InsertAtTop(s.V);
            foreach (var s in _spots) if (s.Box.Visibility == Visibility.Visible && s.Box.Child is FrameworkElement sign) { var t = Take(sign, 0); f.Signs.Add((s, t, new Rect(VisualTreeHelper.GetOffset(sign).X, VisualTreeHelper.GetOffset(sign).Y, sign.ActualWidth, sign.ActualHeight))); f.Root.Children.InsertAtTop(t.V); }
            _flight = f; Draw(); Roof().Children.InsertAtTop(f.Root); before?.Dispose(); _view.Root.Opacity = 0;
            int left = 2; void Seen(object? _, EventArgs __) // until Windows shows the pictures, what WPF drew last stays beneath them, or nothing at all is seen for one frame
            {
                if (--left > 0 && _flight == f) return; System.Windows.Media.CompositionTarget.Rendering -= Seen; if (_flight == f) Unpaint(f);
            }
            if (before != null) Unpaint(f); else System.Windows.Media.CompositionTarget.Rendering += Seen;
        }
        catch (Exception e) when (Refused(e)) { _grounded = true; _flight = f; before?.Dispose(); Land(); }
        void Unpaint(Flight f)
        {
            _body.Fill = Faint; _inside.Opacity = 0; foreach (var (s, _, _) in f.Signs) if (s.Box.Child is { } sign) sign.Opacity = 0; Shape(_shape, Wide / 2, Math.Max(0, _w.To), _h.To, _low, _lift.To, 0, _mon.Scale); _brim.Rect = _lift.To > 0 ? new Rect((Wide - _w.To) / 2, 0, _w.To, _h.To) : Rect.Empty;
        }
        void Stand(View v) { v.Root.Opacity = 1; v.Zoom.ScaleX = v.Zoom.ScaleY = 1; Canvas.SetLeft(v.Root, (Wide - v.Size.Width) / 2); Canvas.SetTop(v.Root, _lift.To * (Above - Below) / 2); }
    }
    private Sheet Take(FrameworkElement e, double around)
    {
        var at = VisualTreeHelper.GetOffset(e); double w = e.ActualWidth + 2 * around, h = e.ActualHeight + around; var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X - around, at.Y, w, h) }, null, new Rect(0, 0, w, h));
        var s = new Sheet(); s.Show(Pier.Paint.Of(v, w, h, _mon.Scale)); return s;
    }

    /// <summary>One frame of it. The same numbers as in Draw.</summary>
    private void Fly(Flight f, double w, double h, double mid, double free, double fresh)
    {
        Shape(_path, mid, w, h, _low, free, 0, _mon.Scale); f.Cut(_path.Rect, _path.RadiusX); var top = new Point(mid, _lift.To * (Above - Below) / 2); double seen = _h.To == 0 ? Math.Clamp(h / _low - 0.2, 0, 1) : fresh, zoom = 0.92 + 0.08 * seen;
        if (_view != null && f.Now != null) f.Put(f.Now, Of(_view), zoom, top, seen); if (f.Old != null) { double left = _old == null ? 0 : Math.Max(0, 1 - _mix * 2.6); f.Put(f.Old, _old == null ? default : Of(_old), 0.92 + 0.08 * left, top, left); }
        for (int i = 0; i < f.Parts.Count; i++)
        {
            var (s, at) = f.Parts[i]; at.Offset(_side.At, 0); if (i > 0) { var (by, clear) = Arriving.Line(_age, i - 1, _mon.Scale); at.Offset(by, 0); f.Put(s, at, zoom, top, seen * clear); continue; }
            var (size, angle, there) = Arriving.Sign(_age, Rings); var centre = new Point(at.X + at.Width / 2, at.Y + at.Height / 2); var small = new Rect(centre.X - at.Width * size / 2, centre.Y - at.Height * size / 2, at.Width * size, at.Height * size); f.Put(s, small, zoom, top, seen * there); s.V.CenterPoint = new(s.V.Size.X / 2, s.V.Size.Y * 0.1f, 0); s.V.RotationAngleInDegrees = (float)angle;
        }
        foreach (var (s, sheet, at) in f.Signs) { double x = Place(s, mid, w); f.Put(sheet, new Rect(x + at.X, at.Y, at.Width, at.Height), s.Size.At, new Point(x + s.Wide / 2, _low / 2), s.Size.At > 0.01 ? 1 : 0); }
        Rect Of(View v) => new(mid - v.Root.ActualWidth / 2 + (v.Root.Margin.Left - v.Root.Margin.Right) / 2 - Around, top.Y + v.Root.Margin.Top, v.Root.ActualWidth + 2 * Around, v.Root.ActualHeight + Around);
    }

    /// <summary>WPF has it back, at the end or because something changed on the way. The pictures go when it has drawn, and only then may the window shrink, or nothing at all is seen for one frame.</summary>
    /// <returns>Whether that is still to come.</returns>
    private bool Land()
    {
        if (_flight is not { } f) return false; _flight = null; _body.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Island"); _inside.Opacity = 1; foreach (var s in _spots) if (s.Box.Child is { } sign) sign.Opacity = 1; if (_view?.Enter != null) _view.Enter.Move(_age, Rings, _mon.Scale); Draw();
        _landed.Add(f); int left = 3; void Drawn(object? _, EventArgs __) { if (--left > 0 && !_closed) return; System.Windows.Media.CompositionTarget.Rendering -= Drawn; if (!_landed.Remove(f)) return; f.Dispose(); if (!_ticking && !_closed && IsVisible) Fit(true); } System.Windows.Media.CompositionTarget.Rendering += Drawn; return true;
    }
}
