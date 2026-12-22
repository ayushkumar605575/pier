using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace Pier;

internal static class Ui
{
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static IntPtr Handle(Window w) => new WindowInteropHelper(w).EnsureHandle();

    /// <summary>True if the click being handled came from a finger or pen. Windows marks such clicks, also when it passes them on as mouse input.</summary>
    public static bool ByTouch(System.Windows.Input.MouseEventArgs e) => e.StylusDevice != null || ((long)Native.GetMessageExtraInfo() & 0xFFFFFF00) == 0xFF515700;

    public static T Themed<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }

    public static TextBlock Label(string text, double size = 13, string color = "Text") =>
        new TextBlock { Text = L.T(text), FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, color);

    public static TextBlock Glyph(string g, double size = 14) { var t = Label(g, size); t.FontFamily = Glyphs; return t; }

    public static MenuItem Item(string text, Action click, bool enabled = true, bool check = false)
    {
        var m = new MenuItem { Header = L.T(text).Replace("_", "__"), IsEnabled = enabled, IsChecked = check };
        m.Click += (_, _) => click();
        return m;
    }

    /// <summary>Opens a menu from a window that never takes focus, so that a click elsewhere still closes it.</summary>
    public static void Open(Window owner, ContextMenu m, UIElement? below = null)
    {
        Native.SetForegroundWindow(Handle(owner));
        if (below != null) { m.PlacementTarget = below; m.Placement = PlacementMode.Bottom; } else m.Placement = PlacementMode.MousePoint;
        m.IsOpen = true;
    }

    /// <summary>A flat clickable area with a hover tint.</summary>
    public static Border Button(UIElement child, Action click, Thickness? pad = null, double radius = 5)
    {
        var b = new Border { Child = child, Padding = pad ?? new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(radius), Background = Brushes.Transparent };
        b.MouseEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "Hover");
        b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}
