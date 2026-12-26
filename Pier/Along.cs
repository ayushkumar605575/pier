using System;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Moves the pointer to another screen: when the user switched to a window there by key, and by a key of its own. Pier sets the pointer nowhere else, never clicks
/// with it, and leaves it alone as soon as the user moves it.
/// </summary>
internal sealed class Along
{
    private readonly App _app; private int _turn;
    public Along(App app) => _app = app;

    /// <summary>A key is about to do something. If another window, or the same one on another screen, is in use shortly after, the pointer goes there.</summary>
    public async void ByKey()
    {
        if (!_app.Settings.PointerFollows || _app.Posing || Native.Monitors().Count < 2 || !Native.GetCursorPos(out var was)) return;
        int turn = ++_turn; var before = _app.Tracker.Foreground; var screen = Native.MonitorFromWindow(before, 2);
        for (int i = 0; i < 24; i++) // the flight of Stage Manager takes a moment
        {
            await Task.Delay(75); if (turn != _turn || !Native.GetCursorPos(out var now) || Math.Abs(now.X - was.X) + Math.Abs(now.Y - was.Y) > 3) return; // the user has the mouse
            var h = _app.Tracker.Foreground; if (_app.Tracker.ActiveApp == null || !Native.IsWindow(h) || Native.IsIconic(h)) continue; var at = Native.MonitorFromWindow(h, 2);
            if (h == before && at == screen || _app.ScreenOf(h) != at || Middle(h) is not { } to) continue; if (_app.Pointed().Handle == at) continue;
            Set(to); return;
        }
    }
    /// <summary>To the window used last on the next screen, or to the middle of that screen.</summary>
    public void Next()
    {
        var mons = Native.Monitors(); if (mons.Count < 2) { Osd.Message("\uE7F4", L.T("There is only one screen"), null); return; } _turn++;
        var to = mons[(mons.FindIndex(m => m.Handle == _app.Pointed().Handle) + 1) % mons.Count]; var win = _app.Tracker.ByUse().Find(w => !w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == to.Handle);
        Set(win != null && Middle(win.Handle) is { } at ? at : (to.Work.Left + to.Work.Width / 2, to.Work.Top + to.Work.Height / 2));
    }
    /// <summary>The middle of what can be seen of a window on its screen.</summary>
    private static (int X, int Y)? Middle(IntPtr h)
    {
        var f = Snapper.Frame(h); if (f.Left < -30000 || Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { Work: var a }) return null;
        int l = Math.Max(f.Left, a.Left), r = Math.Min(f.Right, a.Right), t = Math.Max(f.Top, a.Top), b = Math.Min(f.Bottom, a.Bottom); return r <= l || b <= t ? null : (l + (r - l) / 2, t + (b - t) / 2);
    }
    private static void Set((int X, int Y) to)
    {
        for (int i = 0; i < 3; i++) { Native.SetCursorPos(to.X, to.Y); if (Native.GetCursorPos(out var p) && Math.Abs(p.X - to.X) + Math.Abs(p.Y - to.Y) < 4) return; } // on the way to a screen with another scale Windows sometimes misses the first time
    }
}
