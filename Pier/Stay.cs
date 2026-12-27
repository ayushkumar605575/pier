using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Windows that stay while the stages of Stage Manager change, such as a call or notes, without being above all others. One that stands at the left or right
/// edge keeps its space: Windows is told of a strip there, as for a taskbar, so maximized windows end beside it. Windows itself takes the strip back when
/// Pier ends, so nothing needs to be remembered. Which windows these are is known only while Pier runs.
/// </summary>
internal sealed class Stay : IDisposable
{
    private sealed class Strip { public HwndSource Host = null!; public Native.RECT Rect; public int Wide; public readonly Dictionary<IntPtr, Native.RECT> Places = new(); }
    private readonly App _app; private readonly HashSet<IntPtr> _windows = new(); private readonly Dictionary<(string Screen, uint Edge), Strip> _strips = new(); private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(500) }; private bool _holding;

    public Stay(App app) { _app = app; _soon.Tick += (_, _) => { _soon.Stop(); Fit(); }; app.Tracker.Moved += Later; app.Tracker.ForegroundChanged += Later; app.Tracker.MinimizedChanged += Later; app.Tracker.Changed += Later; }
    public bool Has(IntPtr h) => _windows.Count > 0 && _windows.Contains(h);
    private void Later() { if (_windows.Count == 0 && _strips.Count == 0) return; _soon.Stop(); _soon.Start(); } // once a window being dragged has come to rest

    public async void Toggle(Win w)
    {
        bool on = !_windows.Remove(w.Handle); if (on) { _windows.Add(w.Handle); if (w.Minimized) { _app.Hush(); Native.ShowWindowAsync(w.Handle, 4); _app.HandOver(w.Handle, IntPtr.Zero, false, false); for (int i = 0; i < 30 && w.Minimized; i++) await Task.Delay(15); } }
        _app.UpdateStages(); Fit(); Osd.Message(on ? "\uE840" : "\uE77A", L.T(on ? "{0} stays in every stage" : "{0} changes with the stages again", w.App.Name), null);
    }

    /// <summary>Which strips are needed now. Asked again after a kept window moved, and when the bars were rebuilt.</summary>
    public void Fit()
    {
        if (_holding) { Later(); return; } foreach (var s in _strips) Back(s.Key.Edge, s.Value);
        _windows.RemoveWhere(h => !Native.IsWindow(h)); var need = new Dictionary<(string, uint), (Native.MonitorInfo Mon, int Wide)>(); var places = new List<((string, uint) Key, IntPtr Window, Native.RECT At)>();
        if (_app.Settings.Stage && _app.Settings.StayFree) foreach (var h in _windows)
        {
            if (Native.IsIconic(h) || !Native.IsWindowVisible(h) || ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0 || Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon || _app.StageOn(mon.Handle) == null) continue;
            var f = Snapper.Frame(h); int near = (int)(24 * mon.Scale) + (int)_app.Settings.SnapGap; if (f.Left < -30000 || f.Width > mon.Bounds.Width * 0.6) continue;
            int left = _strips.TryGetValue((mon.Device, 0), out var l) ? l.Rect.Left : mon.Work.Left, right = _strips.TryGetValue((mon.Device, 2), out var r) ? r.Rect.Right : mon.Work.Right;
            if (Math.Abs(f.Left - left) <= near) Ask(0, f.Right - left); else if (Math.Abs(right - f.Right) <= near) Ask(2, right - f.Left);
            void Ask(uint edge, int wide) { var key = (mon.Device, edge); places.Add((key, h, f)); if (!need.TryGetValue(key, out var had) || had.Wide < wide) need[key] = (mon, wide); }
        }
        foreach (var key in _strips.Keys.Where(k => !need.ContainsKey(k)).ToList()) Drop(key);
        bool any = false; foreach (var (key, (mon, wide)) in need) any |= Reserve(key, mon.Bounds, wide); foreach (var s in _strips.Values) s.Places.Clear(); foreach (var (key, h, at) in places) _strips[key].Places[h] = at; if (any) Hold();
    }
    /// <summary>When a strip is reserved, Windows moves all windows out of it, also the one it is meant for. That one goes back at once.</summary>
    private async void Hold() { _holding = true; for (int i = 0; i < 40; i++) { await Task.Delay(25); foreach (var s in _strips) Back(s.Key.Edge, s.Value); } _holding = false; }
    private static void Back(uint edge, Strip s)
    {
        foreach (var (h, at) in s.Places)
        {
            if (!Native.IsWindow(h) || Native.IsIconic(h)) continue; var f = Snapper.Frame(h); if (Math.Abs(f.Width - at.Width) > 8 || Math.Abs(edge == 0 ? f.Left - s.Rect.Right : f.Right - s.Rect.Left) > 24) continue; // anywhere else the user moved it
            Native.GetWindowRect(h, out var r); Native.SetWindowPos(h, IntPtr.Zero, r.Left + at.Left - f.Left, r.Top + at.Top - f.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | 0x4000);
        }
    }
    private static Native.APPBARDATA Data(Strip s) => new() { Size = Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = s.Host.Handle, Callback = AppBar.Message };
    /// <summary>True if the strip is new or has another width.</summary>
    private bool Reserve((string Screen, uint Edge) key, Native.RECT screen, int wide)
    {
        bool fresh = !_strips.TryGetValue(key, out var s); if (!fresh && s!.Wide == wide) return false;
        if (fresh) { _strips[key] = s = new Strip { Host = new HwndSource(new HwndSourceParameters("Pier Kept Space") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080 }) }; var made = Data(s); Native.SHAppBarMessage(0, ref made); }
        s!.Wide = wide; var d = Data(s); d.Edge = key.Edge; d.Rect = screen; Trim(ref d.Rect); Native.SHAppBarMessage(2, ref d); Trim(ref d.Rect); Native.SHAppBarMessage(3, ref d); s.Rect = d.Rect; return true;
        void Trim(ref Native.RECT r) { if (key.Edge == 0) r.Right = r.Left + wide; else r.Left = r.Right - wide; }
    }
    private void Drop((string, uint) key) { if (!_strips.Remove(key, out var s)) return; var d = Data(s); Native.SHAppBarMessage(1, ref d); s.Host.Dispose(); }
    /// <summary>Explorer restarted and forgot every strip, or the screens changed.</summary>
    public void Renew() { foreach (var key in _strips.Keys.ToList()) Drop(key); Later(); }
    public void Dispose() { _soon.Stop(); _app.Tracker.Moved -= Later; _app.Tracker.ForegroundChanged -= Later; _app.Tracker.MinimizedChanged -= Later; _app.Tracker.Changed -= Later; _windows.Clear(); foreach (var key in _strips.Keys.ToList()) Drop(key); }
}
