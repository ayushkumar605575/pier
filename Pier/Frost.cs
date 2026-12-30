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

    private sealed class Pane
    {
        public readonly Border Box; public readonly HwndSource Src; public readonly Glass Glass; private bool _shown, _over;
        public Pane(Border box, HwndSource src, Glass glass)
        {
            Box = box; Src = src; Glass = glass; src.AddHook(Hook); src.Disposed += End; box.SizeChanged += Sized; Follow();
        }
        private IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
        {
            if (m == 0x47 /* WM_WINDOWPOSCHANGED */) { if ((System.Runtime.InteropServices.Marshal.ReadInt32(l, 32) & 0x80 /* hidden */) != 0) Hide(); else Follow(); } return IntPtr.Zero;
        }
        private void Sized(object s, SizeChangedEventArgs e) => Follow();
        private void Hide() { if (_shown) { _shown = false; Glass.Show(false); } }
        private void Follow()
        {
            if (_over || Src.IsDisposed || !Native.IsWindowVisible(Src.Handle) || !Native.GetWindowRect(Src.Handle, out var r) || Src.RootVisual is not Visual root || !root.IsAncestorOf(Box) || Box.ActualWidth < 1) return; double k = Src.CompositionTarget?.TransformToDevice.M11 ?? 1;
            var at = Box.TransformToAncestor(root).TransformBounds(new Rect(Box.RenderSize)); Glass.Place(r.Left, r.Top, r.Width, r.Height, Src.Handle); Glass.Shape(Math.Round(at.X * k), Math.Round(at.Y * k), Math.Round(at.Width * k), Math.Round(at.Height * k), Box.CornerRadius.TopLeft * k); if (!_shown) { _shown = true; Glass.Fade(true, 0.12); }
        }
        private void End(object? s, EventArgs e)
        {
            if (_over) return; _over = true; Src.Disposed -= End; Box.SizeChanged -= Sized; _all.Remove(this); Hide(); if (_spare == null) _spare = Glass; else Glass.Dispose(); ((App)Application.Current).Used();
        }
    }
}
