using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

public sealed record Win(IntPtr Handle, AppEntry App)
{
    public string Title => Native.Text(Handle);
    public bool Minimized => Native.IsIconic(Handle);
    public void Activate()
    {
        bool small = Minimized; if (small) Native.ShowWindowAsync(Handle, 9); Native.SetForegroundWindow(Front); if (!small || !Blocked) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; t.Tick += (_, _) => { t.Stop(); if (Native.GetForegroundWindow() == Handle && Front != Handle) Native.SetForegroundWindow(Front); }; t.Start(); // its dialog comes back a moment after it
    }
    /// <summary>A dialog of its own is open and waits for an answer.</summary>
    internal bool Blocked => ((long)Native.GetWindowLongPtrW(Handle, Native.GWL_STYLE) & 0x08000000) != 0;
    /// <summary>The window itself, or the open dialog that keeps it from being used.</summary>
    private IntPtr Front => Blocked && Native.GetWindow(Handle, 6) is var dialog && dialog != IntPtr.Zero ? dialog : Handle;
    public void Minimize() => Native.ShowWindowAsync(Handle, 6);
    /// <summary>Minimizes without Windows moving the focus to some other window.</summary>
    public void PutAside() => Native.ShowWindowAsync(Handle, 7);
    public void Close() => Native.CloseWindow(Handle);
}

/// <summary>Windows' workspaces (virtual desktops). Only which one is in use, and whether a window belongs to it.</summary>
internal static class Workspace
{
    [ComImport, Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")] private class Manager { }
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IManager { [PreserveSig] int IsHere(IntPtr h, out int here); }
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\"; private static IManager? _manager;

    /// <summary>The workspace in use, or an empty ID while there has only ever been one.</summary>
    public static Guid Current()
    {
        foreach (var path in new[] { Explorer + "VirtualDesktops", Session /* older versions of Windows 10 */ })
        {
            using var k = Registry.CurrentUser.OpenSubKey(path); if (k?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } id) return new Guid(id);
        }
        return default;
    }
    private static readonly int _session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
    /// <summary>Where older versions of Windows 10 note the one in use, and whether this one does.</summary>
    internal static string Session => $@"{Explorer}SessionInfo\{_session}\VirtualDesktops";
    internal static bool InSession { get { using var k = Registry.CurrentUser.OpenSubKey(Session); return k?.GetValue("CurrentVirtualDesktop") != null; } }

    /// <summary>Does this window belong to the workspace in use? While one slides in, windows of both can be visible.</summary>
    public static bool Has(IntPtr h)
    {
        try { _manager ??= (IManager)new Manager(); int result = _manager.IsHere(h, out int here); if (result == 0) return here != 0; if (result == unchecked((int)0x8002802B)) return true; /* it belongs to none */ } catch (Exception e) when (e is COMException or InvalidCastException) { }
        _manager = null; return true; // Explorer may have restarted: ask a new one next time
    }
}

/// <summary>
/// Follows open windows from system events. There is no polling: a burst of events is merged into one
/// rescan, and an idle desktop costs nothing.
/// </summary>
public sealed class WindowTracker : IDisposable
{
    public List<Win> Windows { get; private set; } = new();
    public IntPtr Foreground { get; private set; }
    public AppEntry? ActiveApp { get; private set; }
    /// <summary>Does the window in use fill its screen?</summary>
    public bool Fullscreen => _filled.ContainsValue(Foreground);
    /// <summary>Does a full-screen window fill this screen, whether it is in use or not?</summary>
    public bool FilledOn(IntPtr monitor) => _filled.ContainsKey(monitor);
    public bool Filled => _filled.Count > 0;
    /// <summary>The full-screen window of each screen that has one.</summary>
    internal IReadOnlyDictionary<IntPtr, IntPtr> FilledBy => _filled;
    public event Action? Changed;            // set of windows changed
    public event Action? MinimizedChanged;   // a window was minimized or restored
    public event Action? Moved;              // the active window moved or changed size
    public event Action<IntPtr>? Minimizing, Shown, Gone;
    public event Action? ForegroundChanged;  // active app or full-screen state changed
    public event Action? FilledChanged;      // a full-screen window came or went on a screen that isn't in use
    public event Action? Reordered;          // the app in use changed the order of the windows, without another one coming to the front: it may keep its own on top now
    public event Action? Raised;             // any window came to the front, one of Pier's own included
    public event Action? AskingChanged;      // a dialog waits behind other windows now, or no longer
    /// <summary>Windows that don't answer and that Windows hid, because it shows a picture of its own in their place. They aren't among Windows, so that nobody moves or minimizes them, but the dock still shows whose they are.</summary>
    internal List<Win> Lost { get; private set; } = new();
    /// <summary>Windows whose own dialog waits for an answer where the user can't see it.</summary>
    internal HashSet<IntPtr> Asking { get; private set; } = new();
    /// <summary>Whether to look for such dialogs.</summary>
    internal bool Seeks;

    private readonly Native.WinEventProc _cb, _moved, _named;
    private readonly List<IntPtr> _hooks = new();
    private readonly DispatcherTimer _merge; private List<IntPtr> _small = new();
    private readonly Dictionary<IntPtr, AppEntry?> _apps = new();
    private readonly uint _self = (uint)Environment.ProcessId;

    public WindowTracker()
    {
        _moved = OnMoved; _named = OnNamed; _cb = OnEvent; // held in a field so it isn't collected while Windows still calls it
        _merge = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _merge.Tick += (_, _) => { _merge.Stop(); Rescan(); };
        foreach (var (a, b) in new (uint, uint)[] { (0x0003, 0x0003), (0x0016, 0x0017), (0x8001, 0x8003), (0x8017, 0x8018) })
            _hooks.Add(Native.Listen(a, b, _cb));
    }

    private void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0 || h == IntPtr.Zero) return;
        if (ev == 0x0016) Minimizing?.Invoke(h);
        if (ev == 0x8002) { Taskbar.OnShown(h); Shown?.Invoke(h); }
        if (ev is 0x8001 or 0x8003) Gone?.Invoke(h);
        if (ev == 0x0003) { UpdateForeground(); Raised?.Invoke(); }
        else if (ev == 0x8001) { if (!_apps.ContainsKey(h)) return; }
        else if (ev is 0x8002 or 0x8003 && ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x40000000) != 0) return; // child control
        if (ev is 0x8017 or 0x8018) _merge.Stop(); // windows of a workspace come and go one by one: look once they have all done so
        if (!_merge.IsEnabled) _merge.Start();
    }

    // Move events are watched for the active window's thread only, so other apps' activity never wakes Pier.
    private IntPtr _moveHook, _orderHook; private uint _moveThread; private DispatcherTimer? _moveTimer;
    private void WatchMoves(IntPtr h)
    {
        uint t = Native.GetWindowThreadProcessId(h, out _);
        if (t == _moveThread) return;
        if (_moveHook != IntPtr.Zero) Native.UnhookWinEvent(_moveHook); if (_orderHook != IntPtr.Zero) Native.UnhookWinEvent(_orderHook);
        _moveThread = t; _moveHook = Native.ListenThread(0x800B, _moved, t); _orderHook = Native.ListenThread(0x8004, _moved, t);
    }
    private void OnMoved(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (ev == 0x8004) { if (Native.Class(h) == "#32769" /* the desktop: the order of whole windows, not of parts of one */) Reordered?.Invoke(); return; }
        if (obj != 0 || child != 0 || h != Foreground && !_full.ContainsValue(h)) return;
        if (_moveTimer == null) { _moveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) }; _moveTimer.Tick += (_, _) => { _moveTimer.Stop(); UpdateForeground(); Seek(); Moved?.Invoke(); }; }
        if (!_moveTimer.IsEnabled) _moveTimer.Start();
    }

    // The full-screen window of each screen. It stays one while the user works on another screen, until it is left, closed or minimized, or another
    // window is used in front of it. _filled leaves out those on another workspace.
    private readonly Dictionary<IntPtr, IntPtr> _full = new(); private Dictionary<IntPtr, IntPtr> _filled = new(); private readonly Dictionary<uint, IntPtr> _fullHooks = new();
    /// <summary>Looks at them again, and at the window that is in front now, if any. True if something changed.</summary>
    private bool Fill(IntPtr h)
    {
        if (h != IntPtr.Zero && Native.IsWindowVisible(h) && !Native.IsIconic(h) && Native.Class(h) is not ("Progman" or "WorkerW")) { var at = Native.MonitorFromWindow(h, 2); if (IsFullscreen(h)) _full[at] = h; else _full.Remove(at); }
        if (_full.Count == 0 && _filled.Count == 0) return false;
        foreach (var (at, w) in _full.ToList()) if (!Native.IsWindow(w) || !Native.IsWindowVisible(w) || Native.IsIconic(w) || Native.MonitorFromWindow(w, 2) != at || !IsFullscreen(w)) _full.Remove(at);
        var now = _full.Where(x => !Cloaked(x.Value)).ToDictionary(x => x.Key, x => x.Value); if (now.Count == _filled.Count && now.All(x => _filled.TryGetValue(x.Key, out var w) && w == x.Value)) return false;
        _filled = now; return true;
    }
    /// <summary>Leaving full screen is only a change of size, so those not in use are watched too, each for its thread only and only while there are any.</summary>
    private void WatchFull()
    {
        if (_full.Count == 0 && _fullHooks.Count == 0) return; var threads = _full.Values.Select(w => Native.GetWindowThreadProcessId(w, out _)).Where(t => t != 0 && t != _moveThread).ToHashSet();
        foreach (var t in _fullHooks.Keys.Where(t => !threads.Contains(t)).ToList()) { Native.UnhookWinEvent(_fullHooks[t]); _fullHooks.Remove(t); }
        foreach (var t in threads) if (!_fullHooks.ContainsKey(t)) _fullHooks[t] = Native.ListenThread(0x800B, _moved, t);
    }

    // Some apps show a window first and give it a title later. Titles are watched only for the threads of such windows, and only until they have one.
    private readonly Dictionary<uint, IntPtr> _nameHooks = new(); private HashSet<IntPtr> _nameless = new();
    private void WatchNames(HashSet<IntPtr> nameless)
    {
        _nameless = nameless; var threads = nameless.Select(h => Native.GetWindowThreadProcessId(h, out _)).Where(t => t != 0).ToHashSet();
        foreach (var t in _nameHooks.Keys.Where(t => !threads.Contains(t)).ToList()) { Native.UnhookWinEvent(_nameHooks[t]); _nameHooks.Remove(t); }
        foreach (var t in threads) if (!_nameHooks.ContainsKey(t)) _nameHooks[t] = Native.ListenThread(0x800C, _named, t);
        if (nameless.Any(h => Native.Text(h).Length > 0) && !_merge.IsEnabled) _merge.Start(); // it came while this was being set up
    }
    private void OnNamed(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) { if (obj == 0 && child == 0 && _nameless.Contains(h) && !_merge.IsEnabled) _merge.Start(); }

    /// <summary>Forget which app each window belongs to, after the app list was reloaded.</summary>
    public void Reset() { _apps.Clear(); Rescan(); }

    private Guid? _workspace; private long _switched = -10000;
    /// <summary>The windows that were open when the user came to this workspace. Stage Manager leaves them as they are until the user changes something.</summary>
    internal HashSet<IntPtr> Kept { get; private set; } = new();
    /// <summary>Told about each window that was just opened, before anyone else, so that it can join Kept in time.</summary>
    internal Action<Win>? Opening;
    /// <summary>Did the last look find the user on another workspace than before?</summary>
    internal bool Arrived { get; private set; }
    /// <summary>Is the user on the way to another workspace, or only just there?</summary>
    internal bool Switching => Environment.TickCount64 - _switched < 700 || Workspace.Current() != _workspace;

    public void Rescan()
    {
        var before = Windows.Select(w => w.Handle).ToHashSet(); var found = new List<Win>(); var seen = new HashSet<IntPtr>(); var nameless = new HashSet<IntPtr>();
        Native.EnumWindows((h, _) =>
        {
            if (!CouldBeApp(h)) return true;
            if (Native.Text(h).Length == 0) { Native.GetWindowThreadProcessId(h, out var owner); if (owner != _self) nameless.Add(h); return true; }
            seen.Add(h);
            if (!_apps.TryGetValue(h, out var app) || app == null) // one that couldn't be told last time is looked up again
            {
                Native.GetWindowThreadProcessId(h, out var pid);
                if (pid == _self) return true;
                _apps[h] = app = Catalog.Match(Native.AppId(h) ?? Native.PackagedId(pid), Native.ExePath(pid));
            }
            if (app != null && (before.Contains(h) || Native.IsIconic(h) || Workspace.Has(h))) found.Add(new Win(h, app)); // Windows is asked only about those that weren't there last time
            return true;
        }, IntPtr.Zero);
        WatchNames(nameless);
        foreach (var gone in _apps.Keys.Where(k => !seen.Contains(k) && !Native.IsWindow(k)).ToList()) _apps.Remove(gone);
        // Keep opening order: EnumWindows returns stacking order, which would shuffle the dock on every click.
        var order = Windows.Select((w, i) => (w.Handle, i)).ToDictionary(x => x.Handle, x => x.i);
        found = found.OrderBy(w => order.GetValueOrDefault(w.Handle, int.MaxValue)).ToList();
        var lost = Windows.Concat(Lost).Where(w => !seen.Contains(w.Handle) && Native.IsWindow(w.Handle) && !Native.IsWindowVisible(w.Handle) && Native.IsHungAppWindow(w.Handle)).ToList(); // only those that have just gone out of sight are asked about
        bool changed = !found.SequenceEqual(Windows) || !lost.SequenceEqual(Lost); Lost = lost;
        Windows = found; var small = found.Where(w => w.Minimized).Select(w => w.Handle).ToList(); bool sizes = !small.SequenceEqual(_small); _small = small;
        var at = Workspace.Current(); Arrived = at != _workspace; if (Arrived) { if (_workspace != null) { Kept = found.Where(w => !w.Minimized).Select(w => w.Handle).ToHashSet(); _switched = Environment.TickCount64; } _workspace = at; }
        else if (Opening != null) foreach (var w in found) if (!before.Contains(w.Handle) && !w.Minimized) Opening(w);
        _used.RemoveAll(h => !Native.IsWindow(h)); UpdateForeground(); // first, so that nobody acts on a new window while the previous app still counts as active
        if (changed) Changed?.Invoke(); else if (sizes) MinimizedChanged?.Invoke(); Seek();
    }

    /// <summary>Looks for dialogs that wait out of sight. Their own window is locked meanwhile, so it takes one short question for each window, at moments that come anyway.</summary>
    internal void Seek()
    {
        var now = new HashSet<IntPtr>(); if (Seeks) foreach (var w in Windows) if (w.Blocked && Waits(w.Handle)) now.Add(w.Handle); if (now.SetEquals(Asking)) return; Asking = now; AskingChanged?.Invoke();
    }
    private static bool Waits(IntPtr h)
    {
        if (Native.IsIconic(h)) return Owns(h); // Windows hides the dialog with its window then, and no longer names it
        var d = Native.GetWindow(h, 6); if (d == IntPtr.Zero || d == h) return false; if (d == Native.GetForegroundWindow() || !Native.IsWindowVisible(d) || Cloaked(d) || !Native.GetWindowRect(d, out var r)) return false;
        int seen = 0; foreach (var (x, y) in new[] { (0.5, 0.5), (0.15, 0.2), (0.85, 0.2), (0.15, 0.8), (0.85, 0.8) }) if (Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = r.Left + (int)(r.Width * x), Y = r.Top + (int)(r.Height * y) }), 2) == d) seen++; return seen < 2; // a corner that still looks out is easily missed
    }

    private static bool Owns(IntPtr h) { bool any = false; Native.EnumWindows((d, _) => { any = Native.GetWindow(d, 4) == h && ((long)Native.GetWindowLongPtrW(d, Native.GWL_STYLE) & 0x08C00000) == 0x00C00000; return !any; }, IntPtr.Zero); return any; } // a title bar, and not locked itself

    // Which windows were used last. Kept from the foreground events that come anyway.
    private readonly List<IntPtr> _used = new();
    /// <summary>The app window a dialog belongs to, or the window itself.</summary>
    internal IntPtr Main(IntPtr h) { var at = h; for (int i = 0; i < 8 && at != IntPtr.Zero; i++, at = Native.GetWindow(at, 4)) if (Windows.Any(w => w.Handle == at)) return at; return h; }
    /// <summary>All windows, the one used last first. Those not used since Pier started follow in stacking order.</summary>
    internal List<Win> ByUse()
    {
        var stack = new List<IntPtr>(); Native.EnumWindows((h, _) => { stack.Add(h); return true; }, IntPtr.Zero); static int At(List<IntPtr> l, IntPtr h) { int i = l.IndexOf(h); return i < 0 ? int.MaxValue : i; }
        return Windows.OrderBy(w => At(_used, w.Handle)).ThenBy(w => At(stack, w.Handle)).ToList();
    }

    /// <summary>Is the window being worked in maximized on this screen?</summary>
    /// <summary>Is there a maximized window on this screen, whether it is in use or not?</summary>
    public bool AnyMaximized(IntPtr monitor) => MaximizedOn(monitor) || Windows.Any(w => ((long)Native.GetWindowLongPtrW(w.Handle, Native.GWL_STYLE) & 0x31000000) == 0x11000000 /* visible, maximized and not minimized */ && Native.MonitorFromWindow(w.Handle, 2) == monitor);
    public bool MaximizedOn(IntPtr monitor) => ActiveApp != null && ((long)Native.GetWindowLongPtrW(Foreground, Native.GWL_STYLE) & 0x21000000) == 0x01000000 && Native.MonitorFromWindow(Foreground, 2) == monitor;

    public void UpdateForeground()
    {
        var h = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(h, out var pid);
        if (h == IntPtr.Zero || pid == _self || Native.Class(h) is "XamlExplorerHostIslandWindow" or "ForegroundStaging") // keep the last real app while our own menus, or Windows' snapping choices or window switcher, are open
        {
            bool had = Fullscreen; if (!Fill(IntPtr.Zero)) return; // but not a full-screen one that has gone
            WatchFull(); if (had != Fullscreen) ForegroundChanged?.Invoke(); else FilledChanged?.Invoke(); return;
        }
        if (!_apps.ContainsKey(h) && IsAppWindow(h)) { if (!_merge.IsEnabled) _merge.Start(); return; } // just opened: the next rescan finds out whose it is
        var app = Windows.FirstOrDefault(w => w.Handle == h)?.App; if (_used.Count == 0 || _used[0] != h) { var main = Main(h); if (Windows.Any(w => w.Handle == main)) { _used.Remove(main); _used.Insert(0, main); } }
        bool was = Fullscreen, filled = Fill(h), same = h == Foreground && app == ActiveApp; if (same && !filled) return;
        WatchMoves(h); Foreground = h; ActiveApp = app; WatchFull();
        if (same && was == Fullscreen) FilledChanged?.Invoke(); else ForegroundChanged?.Invoke();
    }

    internal static bool IsFullscreen(IntPtr h)
    {
        if (Native.Class(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return false;
        if (!Native.GetWindowRect(h, out var r)) return false;
        var mon = Native.MonitorFromWindow(h, 2);
        var m = Native.Monitors().FirstOrDefault(x => x.Handle == mon);
        // A maximized window has a caption and only covers the work area; a full-screen one has neither limit.
        return m != null && r.Left <= m.Bounds.Left && r.Top <= m.Bounds.Top && r.Right >= m.Bounds.Right && r.Bottom >= m.Bounds.Bottom
            && ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x00C00000) != 0x00C00000;
    }

    /// <summary>Is this a hidden store app, or a window on another workspace?</summary>
    internal static bool Cloaked(IntPtr h) => Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0;
    private static bool IsAppWindow(IntPtr h) => CouldBeApp(h) && Native.Text(h).Length > 0;
    /// <summary>Everything an app window needs, except perhaps a title.</summary>
    private static bool CouldBeApp(IntPtr h)
    {
        if (!Native.IsWindowVisible(h)) return false;
        long ex = (long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE);
        if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return false;
        if ((ex & Native.WS_EX_APPWINDOW) == 0 && (Native.GetWindow(h, 4) != IntPtr.Zero || (ex & Native.WS_EX_NOACTIVATE) != 0)) return false;
        if (Cloaked(h)) return false;
        return Native.Class(h) is not ("Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow");
    }

    public void Dispose() { if (_moveHook != IntPtr.Zero) Native.UnhookWinEvent(_moveHook); if (_orderHook != IntPtr.Zero) Native.UnhookWinEvent(_orderHook); _moveTimer?.Stop(); foreach (var h in _fullHooks.Values) Native.UnhookWinEvent(h); _fullHooks.Clear(); foreach (var h in _nameHooks.Values) Native.UnhookWinEvent(h); _nameHooks.Clear(); foreach (var h in _hooks) Native.UnhookWinEvent(h); _hooks.Clear(); _merge.Stop(); }
}
