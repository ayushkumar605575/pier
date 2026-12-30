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
    internal static DesktopWindowTarget Target(IntPtr window)
    {
        Marshal.ThrowExceptionForHR(Compositor().As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(window, false, out var t));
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

    internal IntPtr Handle => _src.Handle;
    /// <summary>Covers the same area as its owner, just beneath it.</summary>
    public void Place(int x, int y, int w, int h, IntPtr under = default) { if (!_gone) Native.SetWindowPos(_src.Handle, under == IntPtr.Zero ? _owner : under, x, y, w, h, Native.SWP_NOACTIVATE | 0x40); }
    public void Shape(double x, double y, double w, double h, double radius, int which = 0)
    {
        if (_gone || which >= _panes.Count) return; var (pane, shape) = _panes[which];
        pane.Offset = new Vector3((float)x, (float)y, 0); pane.Size = shape.Size = new Vector2((float)w, (float)h); shape.CornerRadius = new Vector2((float)radius);
    }
    public void Show(bool on) { if (!_gone) Native.ShowWindow(_src.Handle, on ? 8 : 0); }
    /// <summary>Comes or goes in so many seconds. Windows does all of it.</summary>
    public void Fade(bool on, double lasts)
    {
        if (_gone) return; if (on) _root.Opacity = 0; using var move = Compositor().CreateScalarKeyFrameAnimation(); move.InsertKeyFrame(1, on ? 1 : 0); move.Duration = TimeSpan.FromSeconds(lasts); _root.StartAnimation("Opacity", move);
    }
    private bool _gone;
    public void Dispose() { if (_gone) return; Panes(0); _gone = true; _root.Dispose(); _blur.Dispose(); _target.Dispose(); _src.Dispose(); }
}
