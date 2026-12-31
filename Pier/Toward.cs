using System;
using System.Collections.Generic;
using System.Linq;

namespace Pier;

/// <summary>Keys that go to the window on the left, on the right, above or below, also on another screen, and one that minimizes all windows but the one in use.</summary>
internal static class Toward
{
    private static readonly List<IntPtr> _others = new();

    public static void Go(App app, int x, int y)
    {
        var open = app.Tracker.Windows.Where(w => !w.Minimized).ToDictionary(w => w.Handle); if (open.Count == 0) return;
        var stack = new List<IntPtr>(); Native.EnumWindows((h, _) => { if (open.ContainsKey(h)) stack.Add(h); return true; }, IntPtr.Zero); // the one in front first
        var now = app.Tracker.Main(app.Tracker.Foreground); if (!open.ContainsKey(now)) { if (app.Tracker.ByUse().Find(w => !w.Minimized) is { } last) app.Restore(last); return; } // from the desktop to the window used last
        var at = stack.Select(h => Snapper.Frame(h)).ToList(); int from = stack.IndexOf(now); if (from >= 0 && Next(at, from, x, y) is >= 0 and var to) app.Restore(open[stack[to]]);
    }
    /// <summary>
    /// The nearest window in this direction, or -1. Counted from middle to middle, so that windows that overlap can be reached too; one that lies off to the side counts as further away.
    /// What is wholly behind others can't be meant. Without Windows calls. The windows come from front to back.
    /// </summary>
    internal static int Next(IReadOnlyList<Native.RECT> all, int from, int x, int y)
    {
        static (double X, double Y) Middle(Native.RECT r) => ((r.Left + (double)r.Right) / 2, (r.Top + (double)r.Bottom) / 2);
        var own = Middle(all[from]); int best = -1; double least = double.MaxValue;
        for (int i = 0; i < all.Count; i++)
        {
            if (i == from || !Seen(all, i)) continue; var r = all[i]; var m = Middle(r); double along = (m.X - own.X) * x + (m.Y - own.Y) * y, aside = Math.Abs(x != 0 ? m.Y - own.Y : m.X - own.X);
            double gap = x != 0 ? Math.Max(r.Top - all[from].Bottom, all[from].Top - r.Bottom) : Math.Max(r.Left - all[from].Right, all[from].Left - r.Right); // more than 0: nothing of it is level with this one
            if (along < 8 || gap >= 0 && along < aside) continue; double far = along + aside * 0.3 + Math.Max(0, gap) * 2; if (far < least) { least = far; best = i; }
        }
        return best;
    }
    /// <summary>Tried at 81 points, the outer ones just inside its edges: some part of it isn't covered by those in front of it.</summary>
    private static bool Seen(IReadOnlyList<Native.RECT> all, int which)
    {
        var r = all[which]; if (r.Width <= 0 || r.Height <= 0) return false; static int At(int n, int size) => n == 0 ? Math.Min(6, size / 2) : n == 8 ? Math.Max(size / 2, size - 7) : size * n / 8;
        for (int a = 0; a < 9; a++) for (int b = 0; b < 9; b++)
        {
            int x = r.Left + At(a, r.Width), y = r.Top + At(b, r.Height); bool free = true;
            for (int i = 0; i < which && free; i++) free = x < all[i].Left || x >= all[i].Right || y < all[i].Top || y >= all[i].Bottom; if (free) return true;
        }
        return false;
    }

    /// <summary>Minimizes all windows but the one in use. Pressed again while nothing else is open, it brings them back.</summary>
    public static void Only(App app)
    {
        var now = app.Tracker.Main(app.Tracker.Foreground); if (!app.Tracker.Windows.Any(w => w.Handle == now)) { Osd.Message("\uE783", L.T("No window is active"), null); return; }
        var open = app.Tracker.Windows.Where(w => !w.Minimized && w.Handle != now && !app.Dropped(w.Handle) && !app.Pinned.Has(w.Handle) && !app.Stay.Has(w.Handle)).ToList(); // a pinned picture would stand still, and the others were asked to stay
        if (open.Count > 0) { _others.Clear(); _others.AddRange(open.Select(w => w.Handle)); app.Quietly(() => open.ForEach(w => w.Minimize())); return; }
        var back = app.Tracker.Windows.Where(w => w.Minimized && _others.Contains(w.Handle)).Select(w => w.Handle).ToList(); _others.Clear();
        foreach (var h in back) { app.HandOver(h, app.ScreenOf(h), false, true); Native.ShowWindowAsync(h, 4); } // 4: without the keyboard, which stays where it is
    }
}
