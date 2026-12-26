using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>How the window of the drop-down app was before Pier took it: its place as pixels of the screen, maximized, minimized by the user, on top.</summary>
public sealed class Borrowed
{
    public string Window { get; set; } = ""; public int L { get; set; } public int T { get; set; } public int R { get; set; } public int B { get; set; }
    public bool Max { get; set; } public bool Small { get; set; } public bool Top { get; set; }
}

/// <summary>
/// One chosen app that a key slides over the work and away again, on the screen in use. Stage Manager doesn't count its window, so the stage stays as it is. While it is
/// away the window is minimized, never hidden: whatever happens to Pier, the user can still open it. Its own place is written down first (Settings.SavedDrop) and given
/// back when Pier ends, after a crash, by --restore and when the user turns this off. The slide is a live picture that Windows draws.
/// </summary>
internal sealed class DropDown : IDisposable
{
    public static readonly (string, string)[] Edges = { ("top", "Top"), ("bottom", "Bottom"), ("left", "Left"), ("right", "Right") };
    private readonly App _app; private readonly Genie _slide = new(); private readonly string _id; private bool _busy, _closed; private long _waits; private IntPtr _before, _travel, _to;
    private Settings S => _app.Settings;

    public static bool Wanted(Settings s) => s.Drop && s.DropApp.Length > 0;
    public DropDown(App app) { _app = app; _id = app.Settings.DropApp; app.Tracker.ForegroundChanged += Left; app.Tracker.Changed += Gone; }
    /// <summary>The app this one was made for.</summary>
    public string Id => _id;
    private IntPtr Held => S.SavedDrop is { } b ? OnTop.Window(b.Window) : IntPtr.Zero;
    public bool Has(IntPtr h) => S.SavedDrop != null && h != IntPtr.Zero && Held == h;
    /// <summary>The screen the window is on its way to, or null.</summary>
    public IntPtr? Target(IntPtr h) => _travel != IntPtr.Zero && h == _travel ? _to : null;

    public async void Toggle()
    {
        if (_busy || _closed) return; _busy = true;
        try
        {
            await _app.StagesIdle(); _app.Tracker.Rescan(); var h = Held;
            if (h != IntPtr.Zero && _app.Tracker.Windows.All(w => w.Handle != h)) { Back(); h = IntPtr.Zero; } // it is on another workspace, or hidden by its app
            if (h == IntPtr.Zero)
            {
                if (_app.Tracker.ByUse().Find(w => w.App.Id == _id && Places.Sizable(w.Handle)) is { } open) { await Down(open.Handle); return; }
                if (Catalog.Find(_id) is not { } app) { Osd.Message("\uE783", L.T("That app can't be found"), null); return; }
                _waits = Environment.TickCount64 + 30000; app.Launch(); return; // Opened goes on
            }
            var front = Native.GetForegroundWindow(); bool used = front == h || _app.Tracker.Main(front) == h; // or a dialog of it
            if (!Native.IsIconic(h) && (used || OnTop.Is(h) && Native.MonitorFromWindow(h, 2) == _app.InUse().Handle)) await Up(h, true); else await Down(h);
        }
        finally { _busy = false; }
    }

    /// <summary>A window was just opened. True if it is the one that was waited for: then nobody else gives it a place.</summary>
    public bool Opened(Win w)
    {
        if (_closed || w.App.Id != _id || Environment.TickCount64 > _waits || !Places.Sizable(w.Handle)) return false; _waits = 0; Take(w.Handle); return true; // a start picture comes first with some apps
        async void Take(IntPtr h)
        {
            _busy = true; try { Borrow(h); await Down(h); } finally { _busy = false; }
            await Task.Delay(900); if (_closed || !Native.IsWindow(h) || Native.IsIconic(h) || !Has(h) || Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon) return;
            if (!Shift.Near(Snapper.Frame(h), Area(mon))) await _app.Snap.Put(h, Area(mon), true); // some apps go to a place of their own once they are ready
        }
    }

    /// <summary>The pixels it covers: along one edge, in the middle of it.</summary>
    private Native.RECT Area(Native.MonitorInfo m) => Area(m.Work, S.DropEdge, S.DropSize / 100, S.DropLong / 100);
    internal static Native.RECT Area(Native.RECT a, string edge, double deep, double wide)
    {
        bool side = edge is "left" or "right"; int w = (int)Math.Round(a.Width * (side ? deep : wide)), h = (int)Math.Round(a.Height * (side ? wide : deep));
        int l = edge switch { "left" => a.Left, "right" => a.Right - w, _ => a.Left + (a.Width - w) / 2 }, t = edge switch { "top" => a.Top, "bottom" => a.Bottom - h, _ => a.Top + (a.Height - h) / 2 };
        return new Native.RECT { Left = l, Top = t, Right = l + w, Bottom = t + h };
    }

    private void Borrow(IntPtr h)
    {
        bool small = Native.IsIconic(h), max = small ? (Native.Placement(h).Flags & 2) != 0 : ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0; var r = max || small ? Native.NormalRect(h) : Native.RestoredRect(h);
        S.SavedDrop = new Borrowed { Window = OnTop.Key(h), L = r.Left, T = r.Top, R = r.Right, B = r.Bottom, Max = max, Small = small && !_app.PutAside(h), Top = OnTop.Is(h) }; S.Save(); // before anything is changed
        _app.HandOver(h, IntPtr.Zero, false, false); _app.Tracker.Kept.Remove(h); _app.Snap.Forget(h);
    }

    private async Task Down(IntPtr h)
    {
        bool fresh = !Has(h); if (fresh) Borrow(h); var front = Native.GetForegroundWindow(); if (front != h) _before = front; var mon = _app.InUse(); var to = Area(mon);
        _travel = h; _to = mon.Handle;
        try
        {
            _app.UpdateStages(); var f = Snapper.Frame(h); Native.GetWindowRect(h, out var r); bool small = Native.IsIconic(h);
            if (!small && !Shift.Near(f, to)) { _app.Quietly(() => { _app.Hush(800); Native.ShowWindowAsync(h, 7); }); for (int i = 0; i < 40 && !Native.IsIconic(h); i++) await Task.Delay(15); fresh = true; } // it is open somewhere else: its picture would have the wrong shape
            if (Native.IsIconic(h))
            {
                bool other = Native.MonitorFromWindow(h, 2) != mon.Handle; for (int pass = 0; pass < (other ? 2 : 1); pass++) { _app.PlaceSmall(h, Outer(h, to), mon, 7, false); await Task.Delay(other ? 120 : 30); }
                bool slides = S.DropSlide && !fresh && !Power.Read().Saver; if (slides) await Slide(h, Outer(h, to), mon, true);
                _app.Quietly(() => { _app.Hush(800); Native.ShowWindowAsync(h, 4); }); for (int i = 0; i < 40 && Native.IsIconic(h); i++) await Task.Delay(15);
            }
            if (S.DropTop && !OnTop.Is(h)) _ = OnTop.Set(_app, h, true); Native.SetForegroundWindow(h);
            await Task.Delay(70); _slide.Stop(); if (!Native.IsIconic(h) && !Shift.Near(Snapper.Frame(h), to)) await _app.Snap.Put(h, to, true, Native.MonitorFromWindow(h, 2) != mon.Handle); // with the invisible edge that Windows adds
            if (!Native.IsIconic(h)) Rim(h);
        }
        finally { _slide.Stop(); _travel = IntPtr.Zero; }
        _app.Settled();
    }
    private async Task Up(IntPtr h, bool back)
    {
        var mon = Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)); Native.GetWindowRect(h, out var at); if (mon == null) return; bool slides = S.DropSlide && !Power.Read().Saver; Rim(h);
        try
        {
            Task done = slides ? Slide(h, at, mon, false) : Task.CompletedTask; // the picture covers the window while that is minimized
            if (back && Native.IsWindow(_before) && !Native.IsIconic(_before) && Native.IsWindowVisible(_before)) Native.SetForegroundWindow(_before);
            _app.Quietly(() => { _app.Hush(800); Native.ShowWindowAsync(h, 7); }); await done; for (int i = 0; i < 40 && !Native.IsIconic(h); i++) await Task.Delay(15);
        }
        finally { _slide.Stop(); }
        if (back && Native.GetForegroundWindow() is var now && (now == IntPtr.Zero || now == h) && _app.Tracker.ByUse().Find(w => w.Handle != h && !w.Minimized && Native.MonitorFromWindow(w.Handle, 2) == mon.Handle) is { } next) Native.SetForegroundWindow(next.Handle);
        if (S.SavedDrop is { Top: false } && OnTop.Has(S, h)) await OnTop.Set(_app, h, false);
    }
    private Task Slide(IntPtr h, Native.RECT at, Native.MonitorInfo mon, bool comes)
    {
        var done = new TaskCompletionSource(); _slide.Slide(h, at, mon, S.DropEdge, comes, S.AnimationSpeed, () => done.TrySetResult()); if (!_slide.Busy) done.TrySetResult(); return done.Task;
    }
    private Native.RECT _rim; private IntPtr _rimOf; private double _rimScale = 1;
    /// <summary>Notes the invisible edge around the window, which can't be asked for while it is minimized.</summary>
    private void Rim(IntPtr h) { Native.GetWindowRect(h, out var r); var f = Snapper.Frame(h); _rim = new Native.RECT { Left = f.Left - r.Left, Top = f.Top - r.Top, Right = r.Right - f.Right, Bottom = r.Bottom - f.Bottom }; _rimOf = h; _rimScale = Scale(h); }
    private static double Scale(IntPtr h) { var at = Native.MonitorFromWindow(h, 2); return Native.Monitors().Find(m => m.Handle == at)?.Scale ?? 1; }
    private Native.RECT Outer(IntPtr h, Native.RECT f)
    {
        if (_rimOf != h) return f; double k = Native.Monitors().Find(m => m.Handle == _to)?.Scale / _rimScale ?? 1; int K(int v) => (int)Math.Round(v * k); return new Native.RECT { Left = f.Left - K(_rim.Left), Top = f.Top - K(_rim.Top), Right = f.Right + K(_rim.Right), Bottom = f.Bottom + K(_rim.Bottom) };
    }

    /// <summary>Another window is in use: the app goes, if the user wants that.</summary>
    private async void Left()
    {
        if (!S.DropAway || _busy || _closed || S.SavedDrop == null) return; var h = Held; if (h == IntPtr.Zero || Native.IsIconic(h)) return;
        await Task.Delay(120); if (_busy || _closed || Native.IsIconic(h) || !Native.IsWindow(h)) return; var front = Native.GetForegroundWindow(); if (front == IntPtr.Zero || front == h || _app.Tracker.Foreground == h || _app.Tracker.Main(front) == h) return; // a menu of Pier, or a dialog of the app
        _busy = true; try { await Up(h, false); } finally { _busy = false; }
    }
    private void Gone() { if (S.SavedDrop != null && Held == IntPtr.Zero) { S.SavedDrop = null; S.Save(); } }

    /// <summary>Gives the window its own place back and forgets it.</summary>
    private void Back() { _slide.Stop(); Restore(S); _app.UpdateStages(); }
    public static void Restore(Settings s)
    {
        if (s.SavedDrop is not { } b) return; var h = OnTop.Window(b.Window); s.SavedDrop = null;
        if (h != IntPtr.Zero)
        {
            if (!b.Top && s.SavedOnTop.Remove(b.Window)) Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4000);
            var to = new Native.RECT { Left = b.L, Top = b.T, Right = b.R, Bottom = b.B }; var mons = Native.Monitors(); int x = (b.L + b.R) / 2, y = (b.T + b.B) / 2; bool stays = b.Small || !Workspace.Has(h); // from afar Windows would only minimize it again
            var mon = mons.Find(m => x >= m.Bounds.Left && x < m.Bounds.Right && y >= m.Bounds.Top && y < m.Bounds.Bottom); if (mon == null) { mon = mons.Find(m => m.Primary) ?? mons[0]; to = Arrivals.Centre(to, mon.Work); } // its screen has gone
            bool other = mon.Handle != Native.MonitorFromWindow(h, 2); for (int pass = 0; pass < (other ? 2 : 1); pass++) { if (pass > 0) System.Threading.Thread.Sleep(120); Native.PlaceAs(h, to, mon, stays ? 7 : b.Max ? 3 : 4, b.Max); }
        }
        s.Save();
    }
    public void Dispose() { if (_closed) return; _closed = true; _app.Tracker.ForegroundChanged -= Left; _app.Tracker.Changed -= Gone; Back(); }
}
