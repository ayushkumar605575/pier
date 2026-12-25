using System;
using System.Collections.Generic;
using System.Linq;

namespace Pier;

/// <summary>
/// Which side of a screen the strip of Stage Manager takes, for any number of screens in any arrangement. No Windows or UI calls, so it can be tested
/// with made-up screens.
/// </summary>
internal static class StageSides
{
    public const string Left = "left", Right = "right", Outer = "outer", Off = "off"; private const int Touching = 8 /* pixels */;

    /// <summary>What the user chose for this monitor, otherwise what holds for all screens.</summary>
    public static string Of(string own, string all, Native.RECT screen, IEnumerable<Native.RECT> screens) => own is Left or Right or Off ? own : all == Outer ? Free(screen, screens) : all == Right ? Right : Left;
    /// <summary>The side where no other screen follows, so that the strip isn't in the way of the pointer. Off for a screen that has others on both sides. If both are free, as with one screen or some above each other, it is the left one.</summary>
    public static string Free(Native.RECT at, IEnumerable<Native.RECT> screens)
    {
        var others = screens.Where(o => !o.Equals(at)).ToList(); double left = Share(o => o.Right - at.Left), right = Share(o => o.Left - at.Right);
        return Math.Min(left, right) > 0.5 ? Off : right < left ? Right : Left;
        double Share(Func<Native.RECT, int> gap) => others.Where(o => Math.Abs(gap(o)) <= Touching).Sum(o => Math.Max(0, Math.Min(o.Bottom, at.Bottom) - Math.Max(o.Top, at.Top))) / (double)Math.Max(1, at.Bottom - at.Top); // how much of that edge leads to another screen
    }
}
