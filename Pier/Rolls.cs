using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Pier;

/// <summary>What rolls over in the look "Soft": the months of the calendar and the digits of the clock. At rest there is nothing of it, only the ordinary texts.</summary>
internal static class Rolls
{
    /// <summary>One thing pushes another out of the same place.</summary>
    /// <param name="by">How far, in units. Upwards if it is more than 0.</param>
    /// <remarks>45 pictures a second, unless the graphics card draws: each one costs 8 ms in a pop-up, because Windows gets all of a see-through window again. A BitmapCache made it dearer (measured).</remarks>
    public static void Past(UIElement comes, UIElement goes, double by, double lasts, Action done, int most = 45)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut }; TranslateTransform Move(UIElement e, double from, double to, Action? then) { var t = new TranslateTransform(); e.RenderTransform = t; var a = new DoubleAnimation(from, to, TimeSpan.FromSeconds(lasts)) { EasingFunction = ease }.Paced(); if (!Motion.Simple && (!Motion.Fine || most < 45)) System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(a, most); if (then != null) a.Completed += (_, _) => then(); t.BeginAnimation(TranslateTransform.YProperty, a); return t; }
        TranslateTransform own = null!; own = Move(comes, by, 0, () => { if (comes.RenderTransform == own) comes.RenderTransform = Transform.Identity; done(); }); Move(goes, 0, -by, null);
    }

    /// <summary>
    /// Gives a text in a Grid of its own a new value, and lets only the signs that changed roll. If the new one is wider or narrower, what is beside it moves anyway, so it is just replaced.
    /// Once a minute, for a third of a second, and only a few pixels are drawn.
    /// </summary>
    public static void To(TextBlock t, string now, bool rolls)
    {
        string was = t.Text; if (was == now) return; t.Text = now; if (!rolls || was.Length != now.Length || !t.IsVisible || t.Parent is not Grid room || room.Children.Count > 1) return;
        double k = VisualTreeHelper.GetDpi(t).PixelsPerDip; double Wide(string s) => new FormattedText(s, CultureInfo.CurrentCulture, t.FlowDirection, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, k).WidthIncludingTrailingWhitespace;
        double high = t.ActualHeight, all = Wide(now) + 4, kept = -2; if (Math.Abs(Wide(was) - Wide(now)) > 0.4 || high < 1) return; var rest = new GeometryGroup(); TextBlock Copy(string s, double from) { var c = new TextBlock { Text = s, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, Foreground = t.Foreground }; Canvas.SetLeft(c, -from); return c; }
        for (int a = 0, b; a < now.Length; a = b + 1)
        {
            b = a; if (was[a] == now[a]) continue; while (b < now.Length && was[b] != now[b]) b++; // a run of signs that changed: a slit of its own, so the colon between two of them stays
            double from = Math.Floor(Wide(now[..a]) * k) / k, to = Math.Ceiling(Wide(now[..b]) * k) / k; var comes = Copy(now, from); var goes = Copy(was, from); var slit = new Canvas { ClipToBounds = true, Width = to - from, Height = high, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = t.VerticalAlignment, Margin = new Thickness(t.Margin.Left + from, t.Margin.Top, 0, 0), IsHitTestVisible = false, Children = { goes, comes } };
            rest.Children.Add(new RectangleGeometry(new Rect(kept, 0, Math.Max(0, from - kept), high))); kept = to; room.Children.Add(slit); Past(comes, goes, high, 0.3, () => { t.Clip = null; room.Children.Remove(slit); }, 30);
        }
        rest.Children.Add(new RectangleGeometry(new Rect(kept, 0, Math.Max(0, all - kept), high))); rest.Freeze(); t.Clip = rest;
    }
}
