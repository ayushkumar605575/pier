using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Takes the windows of an app that the user just started to the screen where they want it (Settings.OpenOn). Only apps started with Pier: from the dock,
/// Launchpad or a key. Nothing waits meanwhile; the tracker tells about new windows anyway. Windows of programs that run as administrator can't be moved.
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

    /// <summary>A window was just opened.</summary>
    public void Opened(Win w)
    {
        if (Wish(w.App.Id) is { } screen && !Layouts.Busy) Take(w, screen); // a layout puts it in a place of its own
    }
    private async void Take(Win w, IntPtr screen)
    {
        var h = w.Handle; if (Places.Sizable(h)) _due.Remove(w.App.Id); // otherwise it may be a start picture, and the real window is still to come
        var mons = Native.Monitors(); var at = Native.MonitorFromWindow(h, 2);
        if (mons.Find(m => m.Handle == screen) is not { } to || mons.Find(m => m.Handle == at) is not { } from || at == screen || WindowTracker.IsFullscreen(h)) return;
        Native.GetWindowRect(h, out var first); await Move(h, from, to);
        await Task.Delay(900); if (Native.IsWindow(h) && Native.GetWindowRect(h, out var now) && now.Equals(first)) await Move(h, from, to); // some apps go back to a place of their own once they are ready. If it is anywhere else, the user moved it
    }
    private async Task Move(IntPtr h, Native.MonitorInfo from, Native.MonitorInfo to)
    {
        bool max = ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0; var place = Fit(max ? Native.NormalRect(h) : Snapper.Frame(h), from.Work, from.Scale, to.Work, to.Scale);
        _travel[h] = to.Handle; try { await _app.Snap.Put(h, place, !max, true); if (max) Native.ShowWindowAsync(h, 3); } finally { _travel.Remove(h); }
        _app.UpdateStages();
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
