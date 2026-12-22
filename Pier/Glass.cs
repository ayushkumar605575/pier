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
    public static bool Works => !_failed && Environment.OSVersion.Version.Build >= 22000;

    private readonly HwndSource _src; private readonly DesktopWindowTarget _target; private readonly SpriteVisual _pane; private readonly CompositionRoundedRectangleGeometry _shape; private readonly IntPtr _owner;

    /// <summary>Returns null if this PC can't do it; the caller then uses a more solid colour.</summary>
    public static Glass? TryCreate(IntPtr owner)
    {
        if (!Works) return null;
        try { return new Glass(owner); }
        catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or TypeInitializationException or DllNotFoundException) { _failed = true; return null; }
    }

    private Glass(IntPtr owner)
    {
        if (_compositor == null)
        {
            if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
                Marshal.ThrowExceptionForHR(Native.CreateDispatcherQueueController(new Native.QUEUEOPTIONS { Size = 12, Thread = 2, Apartment = 0 }, out _queue));
            _compositor = new Compositor();
        }
        _owner = owner;
        _src = new HwndSource(new HwndSourceParameters("Pier Glass") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000) });
        Native.SetWindowLongPtrW(_src.Handle, Native.GWL_EXSTYLE, new IntPtr((long)Native.GetWindowLongPtrW(_src.Handle, Native.GWL_EXSTYLE) | 0x80020)); // click-through
        Native.SetLayeredWindowAttributes(_src.Handle, 0, 255, 2);
        Native.SetWindowLongPtrW(owner, -8, _src.Handle); // an owned window always stays above its owner, so the glass can never cover it
        int on = 1; Native.DwmSetWindowAttribute(_src.Handle, 17 /* allow host backdrop */, ref on, 4);
        Marshal.ThrowExceptionForHR(_compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(_src.Handle, false, out var t));
        _target = DesktopWindowTarget.FromAbi(t); Marshal.Release(t);
        _pane = _compositor.CreateSpriteVisual(); _pane.Brush = _compositor.CreateHostBackdropBrush();
        _shape = _compositor.CreateRoundedRectangleGeometry(); _pane.Clip = _compositor.CreateGeometricClip(_shape); _target.Root = _pane;
    }

    /// <summary>Covers the same area as its owner, just beneath it.</summary>
    public void Place(int x, int y, int w, int h) => Native.SetWindowPos(_src.Handle, _owner, x, y, w, h, Native.SWP_NOACTIVATE | 0x40);
    public void Shape(double x, double y, double w, double h, double radius)
    {
        _pane.Offset = new Vector3((float)x, (float)y, 0); _pane.Size = _shape.Size = new Vector2((float)w, (float)h); _shape.CornerRadius = new Vector2((float)radius);
    }
    public void Show(bool on) => Native.ShowWindow(_src.Handle, on ? 8 : 0);
    public void Dispose() { _pane.Dispose(); _target.Dispose(); _src.Dispose(); }
}
