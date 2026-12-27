using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Pier;

/// <summary>A place for windows that the user saved under a name, as fractions of the free screen area. Its ID is also the name of its shortcut key.</summary>
public sealed class OwnPlace { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public double X { get; set; } public double Y { get; set; } public double W { get; set; } = 1; public double H { get; set; } = 1; }

internal static class OwnPlaces
{
    public const string Key = "place:", Glyph = "\uE809";
    public static OwnPlace? Find(Settings s, string id) => s.OwnPlaces.Find(p => p.Id == id);

    /// <summary>Saves where the active window is now. A place of the same name is replaced and keeps its shortcut key.</summary>
    public static void Ask(App app, Action? done = null)
    {
        var h = app.Tracker.Foreground; if (app.Tracker.Fullscreen || !app.Tracker.Windows.Any(w => w.Handle == h && !w.Minimized) || Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon) { Osd.Message("\uE783", L.T("No window is active"), null); return; }
        bool max = ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0; var at = max ? (X: 0.0, Y: 0.0, W: 1.0, H: 1.0) : Snapper.Part(Snapper.Frame(h), mon.Work, app.Snap.Gap(mon)); string name = app.Tracker.ActiveApp?.Name ?? "";
        new NameWindow("Your own place for windows", "Name", "", L.T("The place where the window of {0} is now. It counts for any window on any screen.", name) + "\n" + L.T("A place with the same name is replaced."), n =>
        {
            if (n.Length == 0) return false; var s = app.Settings; var p = s.OwnPlaces.Find(x => x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)); if (p == null) s.OwnPlaces.Add(p = new OwnPlace { Id = Key + Guid.NewGuid().ToString("N")[..8] });
            p.Name = n; (p.X, p.Y, p.W, p.H) = at; s.Save(); Osd.Message(Glyph, L.T("Place saved: {0}", n), null); done?.Invoke(); return true;
        }).Show();
    }
    public static void Remove(App app, string id)
    {
        var s = app.Settings; s.OwnPlaces.RemoveAll(p => p.Id == id); s.Hotkeys.Remove(id); s.Aliases.Remove(id); foreach (var r in s.AppRules.Values) if (r.Place == id) r.Place = ""; s.Save(); app.BindKeys();
    }

    /// <summary>A small screen with the place in it, for Settings.</summary>
    public static FrameworkElement Sketch(OwnPlace p)
    {
        const double W = 48, H = 30; double Cut(double v) => Math.Clamp(v, 0, 1); double l = Cut(p.X), t = Cut(p.Y), r = Cut(p.X + p.W), b = Cut(p.Y + p.H); var c = new Canvas { Width = W, Height = H, ClipToBounds = true };
        var part = new Border { Width = Math.Max(3, (r - l) * (W - 4)), Height = Math.Max(3, (b - t) * (H - 4)), CornerRadius = new CornerRadius(2) }.Themed(Border.BackgroundProperty, "Accent"); Canvas.SetLeft(part, 2 + l * (W - 4)); Canvas.SetTop(part, 2 + t * (H - 4));
        c.Children.Add(new Border { Width = W, Height = H, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) }.Themed(Border.BorderBrushProperty, "Off")); c.Children.Add(part); return c;
    }
}
