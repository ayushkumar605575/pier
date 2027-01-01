using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Pier;

/// <summary>
/// Blurred glass behind the dock and top bar. Windows' compositor blurs what is behind the window on the
/// graphics chip; the app never sees those pixels. Clicks pass straight through.
/// </summary>
internal sealed class Glass : IDisposable
{
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorDesktopInterop { [PreserveSig] int CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out IntPtr target); }

    private static IntPtr _queue; private static Compositor? _compositor; private static bool _failed;
    /// <summary>Whether to blur: the graphics card draws that, again whenever something moves behind it, so "Efficient" does without.</summary>
    public static bool For(Settings s) => s.Glass && !Motion.Simple && Works;
    public static bool Works => !_failed && Environment.OSVersion.Version.Build >= 22000;

    private readonly HwndSource _src; private readonly DesktopWindowTarget _target; private readonly ContainerVisual _root; private readonly System.Collections.Generic.List<(SpriteVisual Pane, CompositionRoundedRectangleGeometry Shape)> _panes = new(); private readonly CompositionBrush _blur; private readonly IntPtr _owner;

    /// <summary>Returns null if this PC can't do it; the caller then uses a more solid colour.</summary>
    public static Glass? TryCreate(IntPtr owner)
    {
        if (!Works) return null;
        try { return new Glass(owner); }
        catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or TypeInitializationException or DllNotFoundException) { _failed = true; return null; }
    }

    /// <summary>Windows' drawing engine, shared by everything here that uses it.</summary>
    internal static Compositor Compositor()
    {
        if (_compositor != null) return _compositor;
        if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
            Marshal.ThrowExceptionForHR(Native.CreateDispatcherQueueController(new Native.QUEUEOPTIONS { Size = 12, Thread = 2, Apartment = 0 }, out _queue));
        return _compositor = new Compositor();
    }
    /// <param name="over">Above what the window itself draws, instead of beneath it.</param>
    internal static DesktopWindowTarget Target(IntPtr window, bool over = false)
    {
        Marshal.ThrowExceptionForHR(Compositor().As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(window, over, out var t));
        var target = DesktopWindowTarget.FromAbi(t); Marshal.Release(t); return target;
    }

    private Glass(IntPtr owner)
    {
        var c = Compositor(); _owner = owner;
        _src = new HwndSource(new HwndSourceParameters("Pier Glass") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000) });
        Layer.ClickThrough(_src);
        if (owner != IntPtr.Zero) Native.SetWindowLongPtrW(owner, -8, _src.Handle); // an owned window always stays above its owner, so the glass can never cover it
        int on = 1; Native.DwmSetWindowAttribute(_src.Handle, 17 /* allow host backdrop */, ref on, 4);
        _target = Target(_src.Handle);
        _blur = c.CreateHostBackdropBrush(); _target.Root = _root = c.CreateContainerVisual(); Panes(1);
    }
    /// <summary>How many pieces there are. Each has a shape of its own; Windows blurs what is behind all of them at once.</summary>
    public void Panes(int n)
    {
        if (_gone) return; var c = Compositor();
        while (_panes.Count < n) { var pane = c.CreateSpriteVisual(); pane.Brush = _blur; var shape = c.CreateRoundedRectangleGeometry(); pane.Clip = c.CreateGeometricClip(shape); _root.Children.InsertAtTop(pane); _panes.Add((pane, shape)); }
        while (_panes.Count > n) { var (pane, shape) = _panes[^1]; _panes.RemoveAt(_panes.Count - 1); _root.Children.Remove(pane); pane.Dispose(); shape.Dispose(); }
    }

    internal IntPtr Handle => _src.Handle; internal Visual? Root => _gone ? null : _root;
    /// <summary>Covers the same area as its owner, just beneath it.</summary>
    public void Place(int x, int y, int w, int h, IntPtr under = default) { if (!_gone) Native.SetWindowPos(_src.Handle, under == IntPtr.Zero ? _owner : under, x, y, w, h, Native.SWP_NOACTIVATE | 0x40); }
    public void Shape(double x, double y, double w, double h, double radius, int which = 0, double seen = 1)
    {
        if (_gone || which >= _panes.Count) return; if (which == 0) Still(); var (pane, shape) = _panes[which];
        pane.Offset = new Vector3((float)x, (float)y, 0); pane.Opacity = (float)seen; pane.Size = shape.Size = new Vector2((float)w, (float)h); shape.CornerRadius = new Vector2((float)radius); if (which == 0) _round = (float)radius;
    }
    private float _round;
    // ---- growing out of something (Frost.From) ----------------------------------------------------------------
    // Windows moves it from here on, as a spring: nothing is drawn by Pier meanwhile.
    private SpriteVisual? _tint; private bool _moves;
    /// <summary>A colour over the blur, or none. Usually the window above has the colour, but while this grows that one must stay see-through.</summary>
    public void Tint(System.Windows.Media.Color? c)
    {
        if (_gone) return; if (_tint != null) { _panes[0].Pane.Children.Remove(_tint); _tint.Brush?.Dispose(); _tint.Dispose(); _tint = null; } if (c is not { } x) return;
        _tint = Compositor().CreateSpriteVisual(); _tint.RelativeSizeAdjustment = Vector2.One; _tint.Brush = Compositor().CreateColorBrush(Windows.UI.Color.FromArgb(x.A, x.R, x.G, x.B)); _panes[0].Pane.Children.InsertAtTop(_tint);
    }
    /// <summary>From the shape it has now to another one.</summary>
    /// <param name="swings">It goes a little too far and back. Otherwise it only slows down.</param>
    public void Spring(double x, double y, double w, double h, double radius, bool swings)
    {
        if (_gone) return; var c = Compositor(); var (pane, shape) = _panes[0]; var period = TimeSpan.FromSeconds((swings ? 0.052 : 0.036) * Motion.Length); float damp = swings ? 0.8f : 1; _moves = true; var size = new Vector2((float)w, (float)h);
        using var to = c.CreateSpringVector3Animation(); to.FinalValue = new Vector3((float)x, (float)y, 0); to.Period = period; to.DampingRatio = damp; pane.StartAnimation("Offset", to);
        using var big = c.CreateSpringVector2Animation(); big.FinalValue = size; big.Period = period; big.DampingRatio = damp; pane.StartAnimation("Size", big); shape.StartAnimation("Size", big);
        using var round = c.CreateSpringVector2Animation(); round.FinalValue = new Vector2((float)radius); round.Period = period; round.DampingRatio = 1; shape.StartAnimation("CornerRadius", round);
    }
    // ---- going from place to place (Glider) ----------------------------------------------------------------------
    // Two corners move, each as a spring of its own, and Windows works out place and size from them.
    private CompositionPropertySet? _ends; private Vector2 _a, _b; private ShapeVisual? _edge; private CompositionSpriteShape? _line;
    /// <summary>From where it is now to another place. The side in front goes ahead and the one behind follows, so it stretches a little on the way.</summary>
    public void Glide(double x, double y, double w, double h, double radius)
    {
        if (_gone) return; var c = Compositor(); var (pane, shape) = _panes[0]; bool first = _ends == null; Vector2 a = new((float)x, (float)y), b = new((float)(x + w), (float)(y + h));
        if (_ends == null)
        {
            var o = pane.Offset; _a = new Vector2(o.X, o.Y); _b = _a + pane.Size; _ends = c.CreatePropertySet(); _ends.InsertVector2("A", _a); _ends.InsertVector2("B", _b); _moves = true;
            using var place = c.CreateExpressionAnimation("Vector3(p.A.X, p.A.Y, 0)"); place.SetReferenceParameter("p", _ends); pane.StartAnimation("Offset", place);
            using var size = c.CreateExpressionAnimation("Max(p.B - p.A, Vector2(1, 1))"); size.SetReferenceParameter("p", _ends); pane.StartAnimation("Size", size); shape.StartAnimation("Size", size);
        }
        var way = a - _a + (b - _b); bool ahead = way.X + way.Y > 0; _a = a; _b = b; Go("A", a, !ahead); Go("B", b, ahead);
        using var round = c.CreateVector2KeyFrameAnimation(); if (first) round.InsertKeyFrame(0, new Vector2(_round)); /* or it would begin where its last movement ended, although that was stopped */ round.InsertKeyFrame(1, new Vector2((float)radius)); round.Duration = TimeSpan.FromSeconds(0.2 * Motion.Length); shape.StartAnimation("CornerRadius", round);
        void Go(string which, Vector2 to, bool front) { using var s = c.CreateSpringVector2Animation(); s.FinalValue = to; s.Period = TimeSpan.FromSeconds((front ? 0.038 : 0.056) * Motion.Length); s.DampingRatio = front ? 0.82f : 0.9f; _ends!.StartAnimation(which, s); }
    }
    /// <summary>A line along its edge, or none. It follows the shape by itself.</summary>
    public void Edge(System.Windows.Media.Color? c, double thick = 1)
    {
        if (_gone) return; if (_edge != null) { _panes[0].Pane.Children.Remove(_edge); _line!.StrokeBrush?.Dispose(); _line.Dispose(); _edge.Dispose(); _edge = null; _line = null; } if (c is not { } x) return;
        _edge = Compositor().CreateShapeVisual(); _edge.RelativeSizeAdjustment = Vector2.One; _line = Compositor().CreateSpriteShape(_panes[0].Shape); _line.StrokeBrush = Compositor().CreateColorBrush(Windows.UI.Color.FromArgb(x.A, x.R, x.G, x.B)); _line.StrokeThickness = (float)(2 * thick); _edge.Shapes.Add(_line); _panes[0].Pane.Children.InsertAtTop(_edge); // its outer half is cut off by the shape
    }
    /// <summary>Where it is now is where it stays.</summary>
    private void Still() { if (!_moves) return; _moves = false; _ends?.Dispose(); _ends = null; var (pane, shape) = _panes[0]; pane.StopAnimation("Offset"); pane.StopAnimation("Size"); shape.StopAnimation("Size"); shape.StopAnimation("CornerRadius"); }
    public void Show(bool on) { if (!_gone) Native.ShowWindow(_src.Handle, on ? 8 : 0); }
    /// <summary>Comes or goes in so many seconds. Windows does all of it.</summary>
    /// <param name="fresh">It wasn't there. Otherwise it may still be on its way out, and comes back from there.</param>
    public void Fade(bool on, double lasts, bool fresh = true)
    {
        if (_gone) return; if (on && fresh) _root.Opacity = 0; using var move = Compositor().CreateScalarKeyFrameAnimation(); move.InsertKeyFrame(1, on ? 1 : 0); move.Duration = TimeSpan.FromSeconds(lasts); _root.StartAnimation("Opacity", move);
    }
    private bool _gone;
    public void Dispose() { if (_gone) return; Still(); Tint(null); Edge(null); Panes(0); _gone = true; _root.Dispose(); _blur.Dispose(); _target.Dispose(); _src.Dispose(); }
}
