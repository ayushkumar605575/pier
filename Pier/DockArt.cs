using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using ContainerVisual = Windows.UI.Composition.ContainerVisual;
using Visual = Windows.UI.Composition.Visual;

namespace Pier;

/// <summary>
/// The dock as Windows draws it (see Paint): all that moves is a picture or a shape of its own in the same window, above what WPF draws there. LayoutIcons works out the places as always and
/// passes them on. WPF keeps the mouse, the keyboard and Narrator, and draws only a sheet that nobody sees, because a window gets the mouse only where something is drawn. In "Efficient", on
/// Windows 10 and for the pictures of --snapshot, WPF draws the dock itself.
/// </summary>
public sealed partial class DockWindow
{
    private static bool _failed;
    internal static bool ByWindows => Glass.Works && !_failed && !Motion.Simple && !App.Snapping;

    private Art? _art; private readonly Rectangle _touch = new() { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) }; private readonly Grid _unseen = new() { Opacity = 0, IsHitTestVisible = false }; private string _told = "";

    private sealed class Art : IDisposable
    {
        private readonly DesktopWindowTarget _target; private readonly ContainerVisual _root, _back, _mirrors, _icons, _top; private readonly InsetClip _clip;
        public readonly List<Plate> Pills = new(); public Plate? Glow, Frame; public readonly Sheet Tip = new(); public Visual Root => _root;
        public Art(IntPtr window)
        {
            var c = Glass.Compositor(); _target = Glass.Target(window, true); ContainerVisual In(ContainerVisual? of) { var v = c.CreateContainerVisual(); of?.Children.InsertAtTop(v); return v; }
            _target.Root = _root = In(null); _back = In(_root); _mirrors = In(_root); _icons = In(_root); _top = In(_root); _mirrors.Clip = _clip = c.CreateInsetClip(); Tip.V.IsVisible = false; _top.Children.InsertAtTop(Tip.V);
        }
        /// <summary>New plates, in the colours of now, and the icons in their order.</summary>
        public void Set(int parts, bool soft, double scale, IEnumerable<Look> icons)
        {
            _back.Children.RemoveAll(); foreach (var p in Pills) p.Dispose(); Pills.Clear(); Glow?.Dispose(); Glow = null; Frame?.Dispose(); Frame = null;
            for (int i = 0; i < parts; i++) { var p = new Plate(Paint.Colour("DockFill"), Paint.Colour("DockEdge"), scale, !soft); Pills.Add(p); _back.Children.InsertAtTop(p.V); }
            if (soft) { Glow = new Plate(Paint.Colour("Hover"), Paint.Colour("Line"), scale); Glow.V.Opacity = 0; _back.Children.InsertAtTop(Glow.V); } Frame = new Plate(Paint.Colour("Hover"), Paint.Colour("Accent"), 2 * scale); Frame.V.IsVisible = false; _back.Children.InsertAtTop(Frame.V);
            _mirrors.Children.RemoveAll(); _icons.Children.RemoveAll(); foreach (var x in icons) { if (x.Mirror != null) _mirrors.Children.InsertAtTop(x.Mirror.V); _icons.Children.InsertAtTop(x.Box); }
        }
        public void Cut(double x, double y, double w, double h) { _mirrors.Size = new((float)(x + w), (float)(y + h)); _clip.LeftInset = (float)x; _clip.TopInset = (float)y; }
        public void Dispose() { foreach (var p in Pills) p.Dispose(); Glow?.Dispose(); Frame?.Dispose(); Tip.Dispose(); _clip.Dispose(); _root.Dispose(); _target.Dispose(); }
    }
    /// <summary>What belongs to one icon.</summary>
    private sealed class Look : IDisposable
    {
        public readonly ContainerVisual Box = Glass.Compositor().CreateContainerVisual(); public readonly Sheet? Icon, Mirror; public readonly SpriteVisual? Line; public readonly Plate? Dot, Badge; public Sheet? Mark; public double Long = 4;
        public Look(Kind k, bool split, bool mirror, double scale)
        {
            var c = Glass.Compositor(); if (k == Kind.Separator) { if (split) return; Line = c.CreateSpriteVisual(); Line.Brush = c.CreateColorBrush(Paint.Colour("SubText")); Box.Children.InsertAtTop(Line); return; }
            if (k == Kind.Window) return; Box.Children.InsertAtTop((Icon = new Sheet()).V); if (mirror) Mirror = new Sheet(); if (k != Kind.App) return;
            Box.Children.InsertAtTop((Dot = new Plate(Paint.Colour("Text"), default, 0)).V); Box.Children.InsertAtTop((Badge = new Plate(Windows.UI.Color.FromArgb(255, 0xFF, 0x45, 0x3A), Windows.UI.Color.FromArgb(255, 255, 255, 255), 1.2 * scale)).V);
        }
        public void Dispose() { Icon?.Dispose(); Mirror?.Dispose(); Mark?.Dispose(); Dot?.Dispose(); Badge?.Dispose(); Line?.Brush?.Dispose(); Line?.Dispose(); Box.Dispose(); }
    }

    private void StartArt()
    {
        if (!ByWindows) return; try { _art = new Art(_hwnd); } catch (Exception e) when (Odd(e)) { _failed = true; return; }
        _unseen.Children.Add(_tip); _tip.HorizontalAlignment = HorizontalAlignment.Left; _tip.VerticalAlignment = VerticalAlignment.Top; _tip.IsVisibleChanged += (_, _) => { if (!_tip.IsVisible && _art != null) _art.Tip.V.IsVisible = false; };
    }
    private static bool Odd(Exception e) => e is System.Runtime.InteropServices.COMException or InvalidCastException or NotSupportedException or TypeInitializationException or DllNotFoundException or UnauthorizedAccessException;
    /// <summary>Windows refused a picture: WPF draws the dock from now on.</summary>
    private void Try(Action draw) { try { draw(); } catch (Exception e) when (Odd(e)) { if (_failed) return; _failed = true; Dispatcher.BeginInvoke(_app.Build); } }

    /// <summary>What Rebuild does when Windows draws.</summary>
    private void Compose(List<Slot> had)
    {
        foreach (var x in had) if (!_row.Contains(x)) { x.Art?.Dispose(); x.Art = null; } _art!.Set(_parts, _soft, _mon.Scale, _row.Select(x => x.Art!)); _glass?.Panes(_parts);
        _stage.Children.Add(_touch); _stage.Children.Add(_unseen); foreach (var x in _row) if (x.Stop != null && !x.Going) _stage.Children.Add(x.Stop);
    }
    /// <summary>In and out of sight, with the glass.</summary>
    private void Glide(bool hide, System.Windows.Media.Animation.DoubleAnimation how)
    {
        if (Side) _slide.X = hide ? Far : 0; else _slide.Y = hide ? Far : 0; string what = Side ? "Offset.X" : "Offset.Y"; double to = hide ? Far * _mon.Scale : 0, lasts = how.Duration.TimeSpan.TotalSeconds; var ease = how.EasingFunction;
        if (!hide) { _glass?.Show(true); _touch.Visibility = Visibility.Visible; } Paint.Go(_art!.Root, what, to, lasts, ease.Ease); if (_glass?.Root is { } pane) Paint.Go(pane, what, to, lasts, ease.Ease);
        int mine = ++_glides; var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(lasts + 0.05) }; end.Tick += (_, _) => { end.Stop(); if (mine != _glides || _closed) return; if (hide) _glass?.Show(false); else if (IsVisible) _shots?.Show(true); }; end.Start();
    }
    private int _glides;
    /// <summary>The mark under the app in use gets longer.</summary>
    private bool Lengthen(double dt)
    {
        if (_art == null) return false; bool moves = false; foreach (var x in _slots) if (x.Art?.Dot != null && x.DotLong.At != x.Art.Long) { x.DotLong.To = x.Art.Long; moves |= !x.DotLong.Step(dt, 1, 0.1, 24); } return moves;
    }

    private void Picture(Slot x, ImageSource img)
    {
        if (x.Art?.Icon is not { } icon) return; int px = (int)Math.Ceiling(_size * _mag * _mon.Scale);
        Try(() => { icon.Show(Paint.Square(img, px)); if (x.Art.Mirror is { } m) { var flipped = new System.Windows.Media.Imaging.TransformedBitmap((System.Windows.Media.Imaging.BitmapSource)Drawn.Soft(img), new ScaleTransform(1, -1)); m.Show(flipped); } });
    }
    private const double Beyond = 0.1; // so much of it may reach over the edge of the icon
    private void Marked(Slot x)
    {
        if (x.Art is not { } a) return; if (x.Mark == null) { a.Mark?.Dispose(); a.Mark = null; return; }
        if (a.Mark == null) { a.Mark = new Sheet(); a.Box.Children.InsertAbove(a.Mark.V, a.Icon!.V); } double by = _size * Beyond; x.Mark.Measure(new Size(_size, _size)); x.Mark.Arrange(new Rect(by, by, _size, _size)); x.Mark.UpdateLayout(); Try(() => a.Mark.Show(Paint.Of(x.Mark, _size + 2 * by, _size + 2 * by, _mag * _mon.Scale)));
    }
    /// <summary>The dot and the red badge, as their counterparts say that WPF would draw.</summary>
    private void Signs(Slot x)
    {
        if (x.Art is not { Dot: { } dot, Badge: { } badge } a) return; dot.V.IsVisible = x.Dot!.Visibility == Visibility.Visible; dot.V.Opacity = (float)x.Dot.Opacity; dot.Fill = Paint.Colour(x.Used ? "Accent" : "Text"); badge.V.IsVisible = x.Badge!.Visibility == Visibility.Visible;
        double to = x.Used ? 16 : 4; if (a.Long == to) return; a.Long = to; _due = true; if (IsVisible && !_hidden && !_saver) { Wake(); return; }
        x.DotLong.To = to; x.DotLong.Rest(); if (!_ticking) LayoutIcons(); // nobody sees it, as after a Build: at once
    }

    /// <summary>Where LayoutIcons has put one icon and what belongs to it.</summary>
    private void Put(Slot x, Point p, double px, double lift)
    {
        if (x.Art is not { } a) return; double k = _mon.Scale; a.Icon?.Put(p.X * k, p.Y * k, px * k, px * k); a.Mark?.Put((p.X - px * Beyond) * k, (p.Y - px * Beyond) * k, px * (1 + 2 * Beyond) * k, px * (1 + 2 * Beyond) * k);
        if (a.Mirror != null) { double high = px * Drawn.Seen; a.Mirror.Put(p.X * k, (p.Y + px + 2 * lift) * k, px * k, high * k); }
        a.Badge?.Put((p.X + px - 11) * k, (p.Y + 1) * k, 11 * k, 11 * k, 5.5 * k);
        if (a.Dot != null) { double run = x.DotLong.At; double at = _soft ? 8 : 2, cx = x.DotMove.X + (Side ? 2 : at), cy = x.DotMove.Y + (Side ? at : 2), w = Side ? 4 : run, h = Side ? run : 4; a.Dot.Put((cx - w / 2) * k, (cy - h / 2) * k, w * k, h * k, 2 * k); }
    }
    private void PutTip(double x, double y)
    {
        if (_art == null) return; double k = _mon.Scale, w = _tip.ActualWidth, h = _tip.ActualHeight; string now = $"{w} {h} {_tipText.Text}"; if (now != _told) { _told = now; Try(() => _art.Tip.Show(Paint.Of(_tip, w, h, k))); }
        _art.Tip.Put(Math.Round(x * k), Math.Round(y * k), Math.Ceiling(w * k), Math.Ceiling(h * k)); _art.Tip.V.IsVisible = true;
    }

    // ---- where the mouse belongs to the dock ----------------------------------------------------------------
    // At rest that is its background. With the pointer in it, also the room that the icons may grow into; whether it is really on one of them, Inside says.
    private void Touch()
    {
        if (_art == null || _flows || _row.Count == 0) return; bool all = _over || _drag != null; double from = _row[0].RestX - Pad, run = _row[^1].RestX + _row[^1].RestW + Pad - from, thick = _unit + DotRoom + 2 * Pad;
        if (all) { from = 0; run = _width; thick = Math.Max(thick, Pad + DotRoom + _unit * _mag * 1.04); } var p = Map(from, _edgeGap, thick); double w = Side ? thick : run, h = Side ? run : thick; if (_touch.Width == w && _touch.Height == h && Canvas.GetLeft(_touch) == p.X) return;
        _touch.Width = w; _touch.Height = h; Canvas.SetLeft(_touch, p.X); Canvas.SetTop(_touch, p.Y);
    }
    private bool Inside(Point p)
    {
        if (_art == null || _row.Count == 0) return true; double at = Along(p), deep = Depth(p), from = _row[0].X - Pad, to = _row[^1].X + _row[^1].W + Pad; if (at < from || at > to) return false; if (deep <= _edgeGap + _unit + DotRoom + 2 * Pad) return true;
        return At(at) is { } x && deep <= _edgeGap + Pad + DotRoom + _unit * x.S;
    }
}
