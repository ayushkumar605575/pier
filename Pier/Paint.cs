using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.UI.Composition;
using WinRT;

namespace Pier;

/// <summary>
/// Hands finished pictures to Windows' compositor, which then moves and scales them on the graphics card: Pier only says where they are. WPF would draw everything again in
/// every frame. The device that carries them over belongs to the processor (WARP) and takes 0.3 MB, where the driver of the graphics card took 11. It stays: each time one was made and closed, a thread was left behind.
/// </summary>
internal static class Paint
{
    [ComImport, Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompositorInterop { void A(); void B(); [PreserveSig] int CreateGraphicsDevice(IntPtr device, out IntPtr made); }
    [ComImport, Guid("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISurface { [PreserveSig] int BeginDraw(IntPtr rect, ref Guid kind, out IntPtr texture, out Native.POINT at); [PreserveSig] int EndDraw(); }
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Front, Right, Bottom, Back; }
    private delegate void UpdateSubresource(IntPtr context, IntPtr texture, uint sub, ref Box box, byte[] pixels, int row, int depth);

    private static IntPtr _device, _context; private static CompositionGraphicsDevice? _maker; private static UpdateSubresource? _update;
    private static void Open()
    {
        if (_maker != null) return;
        Marshal.ThrowExceptionForHR(Native.D3D11CreateDevice(IntPtr.Zero, 5 /* WARP */, IntPtr.Zero, 0x21 /* one thread, colours as WPF has them */, IntPtr.Zero, 0, 7, out _device, out _, out _context));
        Marshal.ThrowExceptionForHR(Glass.Compositor().As<ICompositorInterop>().CreateGraphicsDevice(_device, out var made)); _maker = CompositionGraphicsDevice.FromAbi(made); Marshal.Release(made);
        _update = Marshal.GetDelegateForFunctionPointer<UpdateSubresource>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(_context), 48 * IntPtr.Size)); // ID3D11DeviceContext
    }

    public static CompositionDrawingSurface Surface(BitmapSource s)
    {
        Open(); if (s.Format != PixelFormats.Pbgra32) s = new FormatConvertedBitmap(s, PixelFormats.Pbgra32, null, 0); int w = s.PixelWidth, h = s.PixelHeight; var pixels = new byte[w * h * 4]; s.CopyPixels(pixels, w * 4, 0);
        var made = _maker!.CreateDrawingSurface(new Windows.Foundation.Size(w, h), Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, Windows.Graphics.DirectX.DirectXAlphaMode.Premultiplied);
        var face = made.As<ISurface>(); var kind = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C"); /* ID3D11Texture2D */ Marshal.ThrowExceptionForHR(face.BeginDraw(IntPtr.Zero, ref kind, out var texture, out var at));
        var box = new Box { Left = at.X, Top = at.Y, Right = at.X + w, Bottom = at.Y + h, Back = 1 }; _update!(_context, texture, 0, ref box, pixels, w * 4, 0); Marshal.Release(texture); Marshal.ThrowExceptionForHR(face.EndDraw()); return made;
    }

    /// <summary>A picture as large as it will be shown at most, drawn as WPF would.</summary>
    public static BitmapSource Square(ImageSource s, int px)
    {
        double f = px / Math.Max(s.Width, s.Height), w = s.Width * f, h = s.Height * f; var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen()) dc.DrawImage(s, new Rect((px - w) / 2, (px - h) / 2, w, h)); return Of(v, px, px, 1);
    }
    public static BitmapSource Of(System.Windows.Media.Visual v, double w, double h, double scale) { var o = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * scale)), Math.Max(1, (int)Math.Ceiling(h * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32); o.Render(v); return o; }
    public static Windows.UI.Color Colour(string key) => (Application.Current.Resources[key] as SolidColorBrush)?.Color is { } c ? Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B) : default;

    /// <summary>Moves a number of it from what it is now. Windows does all of it.</summary>
    /// <param name="ease">How far it is (0 to 1, or beyond) at each moment from 0 to 1.</param>
    public static void Go(Windows.UI.Composition.Visual v, string what, double to, double seconds, Func<double, double> ease)
    {
        using var move = Glass.Compositor().CreateScalarKeyFrameAnimation(); move.Duration = TimeSpan.FromSeconds(seconds); move.SetScalarParameter("to", (float)to); using var even = Glass.Compositor().CreateLinearEasingFunction();
        const int Steps = 16; for (int i = 1; i < Steps; i++) move.InsertExpressionKeyFrame(i / (float)Steps, "this.StartingValue + (to - this.StartingValue) * " + ease(i / (double)Steps).ToString("0.0000", CultureInfo.InvariantCulture), even);
        move.InsertKeyFrame(1, (float)to, even); v.StartAnimation(what, move);
    }
}

/// <summary>A picture that Windows shows wherever it is put, in pixels.</summary>
internal sealed class Sheet : IDisposable
{
    public readonly SpriteVisual V = Glass.Compositor().CreateSpriteVisual(); private readonly CompositionSurfaceBrush _brush = Glass.Compositor().CreateSurfaceBrush(); private CompositionDrawingSurface? _is;
    public Sheet() { V.Brush = _brush; _brush.Stretch = CompositionStretch.Fill; _brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear; }
    public void Show(BitmapSource s) { var old = _is; _brush.Surface = _is = Paint.Surface(s); old?.Dispose(); }
    public void Put(double x, double y, double w, double h) { V.Offset = new Vector3((float)x, (float)y, 0); V.Size = new Vector2((float)w, (float)h); }
    public void Dispose() { V.Dispose(); _brush.Dispose(); _is?.Dispose(); }
}

/// <summary>A rounded rectangle with an edge that Windows draws.</summary>
internal sealed class Plate : IDisposable
{
    public readonly ShapeVisual V; private readonly CompositionRoundedRectangleGeometry _line, _full; private readonly CompositionSpriteShape _edge, _fill; private readonly float _thick, _in;
    /// <param name="beside">The colour ends where the edge begins. Otherwise it goes on beneath half of it.</param>
    public Plate(Windows.UI.Color fill, Windows.UI.Color edge, double thick, bool beside = false)
    {
        var c = Glass.Compositor(); _thick = (float)thick; _in = beside ? _thick : _thick / 2; V = c.CreateShapeVisual(); _full = c.CreateRoundedRectangleGeometry(); _line = c.CreateRoundedRectangleGeometry();
        _fill = c.CreateSpriteShape(_full); _fill.FillBrush = c.CreateColorBrush(fill); _edge = c.CreateSpriteShape(_line); if (thick > 0) _edge.StrokeBrush = c.CreateColorBrush(edge); _edge.StrokeThickness = _thick; V.Shapes.Add(_fill); V.Shapes.Add(_edge);
    }
    public Windows.UI.Color Fill { set { if (_fill.FillBrush is CompositionColorBrush b) b.Color = value; } }
    public void Put(double x, double y, double w, double h, double radius)
    {
        V.Offset = new Vector3((float)x, (float)y, 0); var size = new Vector2((float)w, (float)h); if (V.Size == size && _round == radius) return; V.Size = size; _round = radius; Fit(_full, _in); Fit(_line, _thick / 2);
        void Fit(CompositionRoundedRectangleGeometry g, float by) { g.Offset = new Vector2(by); g.Size = Vector2.Max(Vector2.Zero, size - new Vector2(2 * by)); g.CornerRadius = new Vector2(Math.Max(0, (float)radius - by)); }
    }
    private double _round = -1;
    public void Dispose() { V.Dispose(); _fill.FillBrush?.Dispose(); _edge.StrokeBrush?.Dispose(); _fill.Dispose(); _edge.Dispose(); _full.Dispose(); _line.Dispose(); }
}
