using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Takes the windows of an app that the user just started to the screen where they want it (Settings.OpenOn). Only apps started with Pier: from the dock,
/// Launchpad or a key. The user's rules for single apps (Settings.AppRules) count however an app was started, and come before that wish.
/// Nothing waits meanwhile; the tracker tells about new windows anyway. Windows of programs that run as administrator can't be moved.
/// </summary>
internal sealed class Arrivals
{
    private const int Patience = 30000; private readonly App _app;
    private readonly Dictionary<string, (IntPtr Screen, long Until)> _due = new(StringComparer.OrdinalIgnoreCase); private readonly Dictionary<IntPtr, IntPtr> _travel = new();
    public Arrivals(App app) => _app = app;

    /// <summary>The user starts this app. It has half a minute to show its window.</summary>
    public void Expect(string app, IntPtr screen) => _due[app] = (screen, Environment.TickCount64 + Patience);
    public void Forget(string app) => _due.Remove(app);
    /// <summary>The screen on which the next window of this app should open, or null.</summary>
    public IntPtr? Wish(string app)
    {
        if (_due.Count == 0 || !_due.TryGetValue(app, out var due)) return null; if (Environment.TickCount64 <= due.Until) return due.Screen;
        _due.Remove(app); return null;
    }
    /// <summary>The screen a window is on its way to, or null.</summary>
    public IntPtr? Target(IntPtr h) => _travel.Count > 0 && _travel.TryGetValue(h, out var to) ? to : null;

    /// <summary>The rule for a window that was just opened, or null. While the app has another window it counts only if the user wants that: a tab dragged out of a browser is a new window too.</summary>
    /// <param name="all">All windows, new ones last.</param>
    internal static AppRule? Rule(Dictionary<string, AppRule> rules, Win w, IReadOnlyList<Win> all, Func<IntPtr, bool> sizable)
    {
        if (rules.Count == 0 || !rules.TryGetValue(w.App.Id, out var r)) return null; if (r.All) return r; bool real = sizable(w.Handle);
        return all.TakeWhile(x => x.Handle != w.Handle).Any(x => x.App.Id == w.App.Id && (sizable(x.Handle) || !real)) ? null : r; // a start picture before it isn't another window
    }

    /// <summary>A window was just opened.</summary>
    /// <param name="screen">The screen that the user's rule asks for. Without one, the wish counts.</param>
    /// <param name="place">The place from the rule, or empty.</param>
    public void Opened(Win w, IntPtr? screen = null, string place = "")
    {
        screen ??= Wish(w.App.Id); if (screen == null && place.Length == 0 || Layouts.Busy) return; // a layout puts it in a place of its own
        Take(w, screen ?? Native.MonitorFromWindow(w.Handle, 2), place);
    }
    private async void Take(Win w, IntPtr screen, string place)
    {
        var h = w.Handle; if (Places.Sizable(h)) _due.Remove(w.App.Id); // otherwise it may be a start picture, and the real window is still to come
        var mons = Native.Monitors(); var at = Native.MonitorFromWindow(h, 2);
        if (mons.Find(m => m.Handle == screen) is not { } to || mons.Find(m => m.Handle == at) is not { } from || at == screen && place.Length == 0 || WindowTracker.IsFullscreen(h)) return;
        Native.GetWindowRect(h, out var first); await Move(h, from, to, place);
        await Task.Delay(900); if (!Native.IsWindow(h) || Native.IsIconic(h) || WindowTracker.IsFullscreen(h) || !Native.GetWindowRect(h, out var now)) return;
        at = Native.MonitorFromWindow(h, 2); // some apps go back to a place of their own once they are ready. Without a rule, one that is anywhere else was moved by the user
        bool gone = place switch { "" => now.Equals(first), "max" => at != screen || !IsMax(h), "center" => at != screen || now.Equals(first), _ => !_app.Snap.Holds(h) }; if (gone && mons.Find(m => m.Handle == at) is { } there) await Move(h, there, to, place);
    }
    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;
    private async Task Move(IntPtr h, Native.MonitorInfo from, Native.MonitorInfo to, string place)
    {
        _travel[h] = to.Handle;
        try
        {
            if (Snapper.Places.ContainsKey(place)) await _app.Snap.Place(h, place, to); // with its old size noted, for "Back to its old place"
            else
            {
                bool max = IsMax(h), other = from.Handle != to.Handle; var r = max ? Native.NormalRect(h) : Snapper.Frame(h); if (other) r = Fit(r, from.Work, from.Scale, to.Work, to.Scale); if (place == "center") r = Centre(r, to.Work);
                if (other || place == "center") await _app.Snap.Put(h, r, !max, other); if (place == "max" || max && place.Length == 0) Native.ShowWindowAsync(h, 3);
            }
        }
        finally { _travel.Remove(h); }
        _app.UpdateStages();
    }
    /// <summary>The middle of a screen, no larger than that.</summary>
    internal static Native.RECT Centre(Native.RECT r, Native.RECT on)
    {
        int w = Math.Min(r.Width, on.Width), h = Math.Min(r.Height, on.Height), l = on.Left + (on.Width - w) / 2, t = on.Top + (on.Height - h) / 2; return new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + h };
    }

    /// <summary>The same place on another screen: as large to the eye as before, but never larger than the screen, and as far from the edges in proportion.</summary>
    internal static Native.RECT Fit(Native.RECT r, Native.RECT from, double fromScale, Native.RECT to, double toScale)
    {
        static (int At, int Size) Along(int at, int size, int start, int room, int newStart, int newRoom, double grow)
        {
            if (size >= room) return (newStart, newRoom); int now = Math.Min((int)Math.Round(size * grow), newRoom); // it filled the whole length: so it does there
            return (newStart + (int)Math.Round(Math.Clamp((at - start) / (double)(room - size), 0, 1) * (newRoom - now)), now);
        }
        double k = toScale / fromScale; var (l, w) = Along(r.Left, r.Width, from.Left, from.Width, to.Left, to.Width, k); var (t, h) = Along(r.Top, r.Height, from.Top, from.Height, to.Top, to.Height, k);
        return new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + h };
    }
}
