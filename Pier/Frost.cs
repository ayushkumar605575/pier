using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// Glass behind pop-ups, menus and small see-through windows in the look "Soft". Windows blurs what is behind them, in a window of its own just beneath, which follows by itself:
/// it hears of every movement of the other one. Without blur (Efficient, Windows 10, or turned off) their colour is solid ("Sheet" in Theme.Apply) and nothing of this is made.
/// Mark the box with Frost.Behind="True" and give it the background "Sheet"; its corners are read from it.
/// </summary>
public static class Frost
{
    public static readonly DependencyProperty BehindProperty = DependencyProperty.RegisterAttached("Behind", typeof(bool), typeof(Frost), new PropertyMetadata(false, (d, e) => { if (d is Border b && (bool)e.NewValue) b.Loaded += (_, _) => Put(b); }));
    public static void SetBehind(DependencyObject d, bool v) => d.SetValue(BehindProperty, v);
    public static bool GetBehind(DependencyObject d) => (bool)d.GetValue(BehindProperty);
    /// <summary>For boxes made in code: glass, or solid.</summary>
    internal static Border Glassy(this Border b) { SetBehind(b, true); return b.Themed(Border.BackgroundProperty, "Sheet"); }

    // ---- growing (Settings.Lively) ----------------------------------------------------------------------------
    /// <summary>Where a pop-up comes from, in pixels of the screen: its glass grows out of that place and shrinks back into it.</summary>
    private static readonly DependencyProperty FromProperty = DependencyProperty.RegisterAttached("From", typeof(object), typeof(Frost));
    /// <summary>To be called before the pop-up opens. False if there is no glass that could grow; then it opens as usual.</summary>
    internal static bool From(Border box, Native.RECT? place, Settings s)
    {
        if (place is not { } p || p.Width < 2 || !Looks.Lively(s) || !Looks.Springs(s) || !Glass.For(s)) return false; box.SetValue(FromProperty, p); box.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); return true; // not quite see-through, or clicks would go through it
    }

    private static readonly List<Pane> _all = new(); private static Glass? _spare;
    private static void Put(Border box)
    {
        if (!Looks.On || !Glass.For(((App)Application.Current).Settings) || PresentationSource.FromVisual(box) is not HwndSource src || src.IsDisposed || _all.Exists(p => p.Box == box && p.Src == src)) return;
        var glass = _spare ?? Glass.TryCreate(IntPtr.Zero); _spare = null; if (glass == null) { box.SetResourceReference(Border.BackgroundProperty, "Panel"); return; } _all.Add(new Pane(box, src, glass));
    }
    /// <summary>The window fades away: so does its glass.</summary>
    internal static void Leave(Border box) { foreach (var p in _all) if (p.Box == box) p.Glass.Fade(false, 0.14); }
    /// <summary>One is kept for the next menu, until nothing has moved for a while.</summary>
    internal static void Tidy() { _spare?.Dispose(); _spare = null; }

    /// <summary>A sheet of glass for something else that needs one for a moment (Glider), and back again.</summary>
    internal static Glass? Take() { var g = _spare ?? Glass.TryCreate(IntPtr.Zero); _spare = null; return g; }
    internal static void Give(Glass g) { g.Show(false); g.Tint(null); g.Edge(null); Native.SetWindowPos(g.Handle, new IntPtr(-1), 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE); /* it may have been behind an ordinary window */ if (_spare == null) _spare = g; else g.Dispose(); ((App)Application.Current).Used(); }

    private sealed class Pane
    {
        public readonly Border Box; public readonly HwndSource Src; public readonly Glass Glass; private bool _shown, _over; private readonly Native.RECT? _from; private Native.RECT _whole; private Rect _is;
        public Pane(Border box, HwndSource src, Glass glass)
        {
            Box = box; Src = src; Glass = glass; _from = box.GetValue(FromProperty) as Native.RECT?; if (_from != null) glass.Tint(((SolidColorBrush)box.FindResource("Sheet")).Color); src.AddHook(Hook); src.Disposed += End; box.SizeChanged += Sized; Follow();
        }
        private IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
        {
            if (m == 0x47 /* WM_WINDOWPOSCHANGED */) { if ((System.Runtime.InteropServices.Marshal.ReadInt32(l, 32) & 0x80 /* hidden */) != 0) { if (_from == null) Hide(); } else Follow(); } return IntPtr.Zero;
        }
        private void Sized(object s, SizeChangedEventArgs e) => Follow();
        private void Hide() { if (_shown) { _shown = false; Glass.Show(false); } }
        private void Follow()
        {
            if (_over || Src.IsDisposed || !Native.IsWindowVisible(Src.Handle) || !Native.GetWindowRect(Src.Handle, out var r) || Src.RootVisual is not Visual root || !root.IsAncestorOf(Box) || Box.ActualWidth < 1) return; double k = Src.CompositionTarget?.TransformToDevice.M11 ?? 1;
            var at = Box.TransformToAncestor(root).TransformBounds(new Rect(Box.RenderSize)); if (_from is { } f) { Grow(f, new Rect(r.Left + Math.Round(at.X * k), r.Top + Math.Round(at.Y * k), Math.Round(at.Width * k), Math.Round(at.Height * k)), Box.CornerRadius.TopLeft * k); return; } Glass.Place(r.Left, r.Top, r.Width, r.Height, Src.Handle); Glass.Shape(Math.Round(at.X * k), Math.Round(at.Y * k), Math.Round(at.Width * k), Math.Round(at.Height * k), Box.CornerRadius.TopLeft * k); if (!_shown) { _shown = true; Glass.Fade(true, 0.12); }
        }
        private void Grow(Native.RECT f, Rect to, double radius)
        {
            if (to == _is) return; bool first = !_shown; _is = to; int room = (int)Math.Max(12, to.Height * 0.06); /* it swings a little too far */ var all = new Native.RECT { Left = (int)Math.Min(f.Left, to.Left) - room, Top = (int)Math.Min(f.Top, to.Top), Right = (int)Math.Max(f.Right, to.Right) + room, Bottom = (int)Math.Max(f.Bottom, to.Bottom) + room };
            if (first) { _whole = all; Glass.Place(all.Left, all.Top, all.Width, all.Height, Src.Handle); Glass.Shape(f.Left - all.Left, f.Top - all.Top, f.Width, f.Height, f.Height / 2.0); _shown = true; Glass.Fade(true, 0.05); Glass.Spring(to.X - all.Left, to.Y - all.Top, to.Width, to.Height, radius, true); return; }
            _whole = all; Glass.Place(all.Left, all.Top, all.Width, all.Height, Src.Handle); Glass.Shape(to.X - all.Left, to.Y - all.Top, to.Width, to.Height, radius); // what is in it has another size now
        }
        /// <summary>Back into where it came from. The pop-up is closed already, and nothing waits for this.</summary>
        private async void Shrink(Native.RECT f) { Glass.Spring(f.Left - _whole.Left, f.Top - _whole.Top, f.Width, f.Height, f.Height / 2.0, false); Glass.Fade(false, 0.2 * Motion.Length); await System.Threading.Tasks.Task.Delay((int)(210 * Motion.Length)); Glass.Show(false); Glass.Tint(null); Keep(); }
        private void Keep() { if (_spare == null) _spare = Glass; else Glass.Dispose(); ((App)Application.Current).Used(); }
        private void End(object? s, EventArgs e)
        {
            if (_over) return; _over = true; Src.Disposed -= End; Box.SizeChanged -= Sized; _all.Remove(this); if (_from is { } f && _is.Width > 0 && !Application.Current.Dispatcher.HasShutdownStarted) { Shrink(f); return; } Hide(); Glass.Tint(null); if (_spare == null) _spare = Glass; else Glass.Dispose(); ((App)Application.Current).Used();
        }
    }
}
