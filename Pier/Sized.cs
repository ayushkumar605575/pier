using System;
using System.Collections.Generic;
using System.Linq;

namespace Pier;

/// <summary>
/// The arithmetic of edges that click into line with other windows and with the edge of the screen, at the distance the user chose for placed windows. Without Windows calls, so it can be tried on its own.
/// All rectangles are the visible edges, in pixels.
/// </summary>
internal sealed class Magnet
{
    public readonly List<Native.RECT> Windows = new(), Screens = new(); public int Gap, Reach;

    /// <summary>What an edge may stand at: beside a window, or in line with it, and at the edge of the screen. Only what is near in the other direction counts.</summary>
    private IEnumerable<int> Stops(bool upright, bool low, int from, int to)
    {
        foreach (var w in Windows)
        {
            var (a, b, c, d) = upright ? (w.Left, w.Right, w.Top, w.Bottom) : (w.Top, w.Bottom, w.Left, w.Right); if (from >= d + Gap + Reach || to <= c - Gap - Reach) continue;
            yield return low ? b + Gap : a - Gap; yield return low ? a : b;
        }
        foreach (var s in Screens) { var (a, b, c, d) = upright ? (s.Left, s.Right, s.Top, s.Bottom) : (s.Top, s.Bottom, s.Left, s.Right); if (from < d && to > c) yield return low ? a + Gap : b - Gap; }
    }
    /// <summary>How far this edge is from the nearest stop, or null if none is within reach.</summary>
    private int? Pull(bool upright, bool low, int at, int from, int to) { int? best = null; foreach (int s in Stops(upright, low, from, to)) if (Math.Abs(s - at) <= Reach && (best == null || Math.Abs(s - at) < Math.Abs(best.Value))) best = s - at; return best; }
    private static int Nearer(int? a, int? b) => a is { } x && b is { } y ? Math.Abs(y) < Math.Abs(x) ? y : x : a ?? b ?? 0;

    /// <summary>The place of a window that is moved.</summary>
    public Native.RECT Move(Native.RECT r)
    {
        int x = Nearer(Pull(true, true, r.Left, r.Top, r.Bottom), Pull(true, false, r.Right, r.Top, r.Bottom)); r.Left += x; r.Right += x;
        int y = Nearer(Pull(false, true, r.Top, r.Left, r.Right), Pull(false, false, r.Bottom, r.Left, r.Right)); r.Top += y; r.Bottom += y; return r;
    }
    /// <summary>The place of a window of which only these edges are moved: -1 left or top, 1 right or bottom, 0 neither.</summary>
    public Native.RECT Size(Native.RECT r, int x, int y)
    {
        if (x < 0) r.Left += Pull(true, true, r.Left, r.Top, r.Bottom) ?? 0; else if (x > 0) r.Right += Pull(true, false, r.Right, r.Top, r.Bottom) ?? 0;
        if (y < 0) r.Top += Pull(false, true, r.Top, r.Left, r.Right) ?? 0; else if (y > 0) r.Bottom += Pull(false, false, r.Bottom, r.Left, r.Right) ?? 0; return r;
    }

    /// <summary>The windows that can be seen now, but not those that lie wholly behind another one: their edges would pull without a reason to be seen.</summary>
    public static Magnet Around(App app, IntPtr h)
    {
        var mons = Native.Monitors(); var on = mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)); double k = on?.Scale ?? 1; var all = new Magnet { Gap = (int)Math.Round(app.Settings.SnapGap * k), Reach = (int)Math.Round(11 * k) }; all.Screens.AddRange(mons.Select(m => m.Work));
        var open = app.Tracker.Windows.Where(w => w.Handle != h && !w.Minimized && !IsMax(w.Handle)).Select(w => w.Handle).ToHashSet(); if (open.Count == 0) return all; var stack = new List<IntPtr>(); Native.EnumWindows((w, _) => { if (open.Contains(w)) stack.Add(w); return true; }, IntPtr.Zero);
        foreach (var w in stack) { var r = Snapper.Frame(w); if (r.Width > 0 && r.Height > 0 && !all.Windows.Any(o => o.Left <= r.Left && o.Top <= r.Top && o.Right >= r.Right && o.Bottom >= r.Bottom)) all.Windows.Add(r); }
        return all;
    }
    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;
}

/// <summary>
/// A window whose nearest edge or corner follows the pointer. The program draws each new size itself, so the next one waits until it has done the last, or a slow one would fall ever further behind.
/// Every window has a smallest size, which only it knows: the edge across from the moving one stays where it is, also when the window doesn't get as small as it was asked to.
/// </summary>
internal sealed class Sized
{
    private const uint Flags = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | 0x4000; // asynchronous: a hung app can't hold Pier up
    private const int Least = 120, Patience = 12;
    private readonly IntPtr _h; private readonly Native.POINT _from; private readonly Native.RECT _start; private readonly int _x, _y; private readonly Magnet? _magnet; private readonly Native.RECT _room; private readonly List<Native.MonitorInfo>? _apart; private readonly double _scale;
    private Native.RECT? _asked; private Native.RECT _before; private int _late; private bool _still; private (int Asked, int Got) _w, _t; // the last size asked for, and what the window made of it
    public Sized(IntPtr h, Native.POINT from, Native.RECT r, Magnet? magnet)
    {
        _h = h; _from = from; _start = r; _magnet = magnet; (_x, _y) = Edge(from, r); var mons = Native.Monitors(); var on = mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) ?? mons[0]; _scale = on.Scale;
        var b = on.Bounds; _room = new Native.RECT { Left = Math.Min(b.Left, r.Left), Top = Math.Min(on.Work.Top, r.Top), Right = Math.Max(b.Right, r.Right), Bottom = Math.Max(b.Bottom, r.Bottom) }; if (Native.Unaware(h)) _apart = mons; // it stays on its screen: another one can have another scale
    }
    /// <summary>Which edges a press here takes: the outer thirds of the window, and in the very middle the nearest corner.</summary>
    internal static (int X, int Y) Edge(Native.POINT p, Native.RECT r)
    {
        int x = Math.Clamp((p.X - r.Left) * 3 / Math.Max(1, r.Width), 0, 2) - 1, y = Math.Clamp((p.Y - r.Top) * 3 / Math.Max(1, r.Height), 0, 2) - 1;
        return x != 0 || y != 0 ? (x, y) : (p.X * 2 < r.Left + r.Right ? -1 : 1, p.Y * 2 < r.Top + r.Bottom ? -1 : 1);
    }
    /// <summary>Where the window belongs with the pointer here.</summary>
    internal static Native.RECT Under(Native.RECT start, int dx, int dy, int x, int y, int least)
    {
        var r = start; if (x < 0) r.Left = Math.Min(start.Left + dx, start.Right - least); else if (x > 0) r.Right = Math.Max(start.Right + dx, start.Left + least);
        if (y < 0) r.Top = Math.Min(start.Top + dy, start.Bottom - least); else if (y > 0) r.Bottom = Math.Max(start.Bottom + dy, start.Top + least); return r;
    }
    private static int Comes(int size, (int Asked, int Got) last) => size <= last.Asked ? Math.Max(last.Got, size) : size;

    /// <param name="wait">Leave this one out while the program is still busy with the last one.</param>
    /// <returns>False if it was left out.</returns>
    public bool To(Native.POINT p, bool wait)
    {
        if (!Native.GetWindowRect(_h, out var now)) return true;
        if (_asked is { } a)
        {
            bool done = Same(now, a), moved = !Same(now, _before); if (!done && !moved && wait && !_still && _late++ < Patience) return false;
            _still = !done && !moved; _late = 0; if (done || moved) { _w = now.Width > a.Width ? (a.Width, now.Width) : default; _t = now.Height > a.Height ? (a.Height, now.Height) : default; }
        }
        int least = (int)(Least * _scale); var to = Under(_start, p.X - _from.X, p.Y - _from.Y, _x, _y, least);
        to.Left = Math.Max(to.Left, _room.Left); to.Top = Math.Max(to.Top, _room.Top); to.Right = Math.Min(to.Right, _room.Right); to.Bottom = Math.Min(to.Bottom, _room.Bottom);
        if (_magnet != null) { var f = Snapper.Frame(_h); int l = f.Left - now.Left, t = f.Top - now.Top, r = f.Right - now.Right, b = f.Bottom - now.Bottom; var see = _magnet.Size(new Native.RECT { Left = to.Left + l, Top = to.Top + t, Right = to.Right + r, Bottom = to.Bottom + b }, _x, _y); to = new Native.RECT { Left = see.Left - l, Top = see.Top - t, Right = see.Right - r, Bottom = see.Bottom - b }; }
        if (_apart != null) to = Snapper.Apart(to, _apart);
        int w = to.Width, h = to.Height; if (_x < 0) to.Left = to.Right - Comes(w, _w); if (_y < 0) to.Top = to.Bottom - Comes(h, _t);
        var ask = new Native.RECT { Left = to.Left, Top = to.Top, Right = to.Left + w, Bottom = to.Top + h }; if (_asked is { } last && Same(last, ask)) return true;
        _before = now; _asked = ask; Native.SetWindowPos(_h, IntPtr.Zero, ask.Left, ask.Top, w, h, Flags); return true;
    }
    private static bool Same(Native.RECT a, Native.RECT b) => a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    /// <summary>The window may only now have said how small it gets: the edge that wasn't moved goes back to its place.</summary>
    public void Rest()
    {
        if (!Native.GetWindowRect(_h, out var r)) return; int l = _x < 0 && _asked is { } a && r.Width > a.Width ? _start.Right - r.Width : r.Left, t = _y < 0 && _asked is { } b && r.Height > b.Height ? _start.Bottom - r.Height : r.Top; if (l != r.Left || t != r.Top) Native.SetWindowPos(_h, IntPtr.Zero, l, t, 0, 0, Flags | Native.SWP_NOSIZE);
    }
}
