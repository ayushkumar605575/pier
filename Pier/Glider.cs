using System;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// A sheet of glass that goes from place to place on one screen, in the look "Soft": behind the previews over the dock, and where a dragged window would go. Windows moves it, so nothing is drawn by Pier meanwhile.
/// Its window lies over the whole screen all the time, because one that changes its size in every frame jerks. It has no picture of its own, so that costs nothing.
/// </summary>
internal sealed class Glider
{
    private Glass? _glass; private Native.RECT _room; private int _turn; private bool _leaving; private double _round;
    public bool Shown => _glass != null && !_leaving;

    /// <summary>To another place, or out of one if it isn't there yet. False if this PC or the settings have no glass.</summary>
    /// <param name="from">Where it comes from the first time.</param>
    /// <param name="under">The window it stays beneath.</param>
    public bool Go(Settings s, Native.MonitorInfo mon, Native.RECT from, Native.RECT to, double radius, IntPtr under, Color fill, Color edge, double thick)
    {
        if (!Glass.For(s)) { End(); return false; } var room = mon.Bounds; room.Bottom--; /* covering all of it would make Windows think a full-screen app is open */ bool moves = Looks.Lively(s); if (_glass != null && !room.Equals(_room)) End(); bool first = _glass == null; if (first && (_glass = Frost.Take()) == null) return false;
        _turn++; _room = room; _round = radius; _glass!.Place(room.Left, room.Top, room.Width, room.Height, under); if (first) { _glass.Tint(fill); _glass.Edge(edge, thick); }
        if (first || !moves) { var at = moves ? from : to; _glass.Shape(at.Left - room.Left, at.Top - room.Top, Math.Max(1, at.Width), Math.Max(1, at.Height), Math.Min(radius, Math.Min(at.Width, at.Height) / 2.0)); }
        if (first || _leaving) _glass.Fade(true, 0.07, first); _leaving = false; if (moves) _glass.Glide(to.Left - room.Left, to.Top - room.Top, to.Width, to.Height, radius); return true;
    }
    /// <summary>It goes away, into a place if one is given.</summary>
    public async void Leave(Native.RECT? into)
    {
        if (_glass == null || _leaving) return; _leaving = true; int turn = ++_turn; double lasts = 0.17 * Motion.Length; if (into is { } i && i.Width > 1) _glass.Glide(i.Left - _room.Left, i.Top - _room.Top, i.Width, i.Height, Math.Min(_round, Math.Min(i.Width, i.Height) / 4.0)); _glass.Fade(false, lasts);
        await System.Threading.Tasks.Task.Delay((int)(lasts * 1000) + 15); if (turn == _turn) End();
    }
    public void End() { _turn++; _leaving = false; if (_glass is { } g) { _glass = null; Frost.Give(g); } }
}
