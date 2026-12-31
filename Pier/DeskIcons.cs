using System;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// The icons on the desktop go when nobody uses them and come back when the desktop is clicked. Made only while Settings.IconsAway is on. While another window is in front there is
/// one timer, once. While the desktop itself is in front, Windows tells nothing of a click on it, so the first movement of the pointer brings them back: Windows reports that by
/// itself, and Pier listens only from the moment they are gone until then.
/// </summary>
internal sealed class DeskIcons : IDisposable
{
    private const string Mark = "Pier.Icons"; private readonly App _app; private readonly DispatcherTimer _rest = new(DispatcherPriority.Background); private readonly Native.WinEventProc _moved; private IntPtr _hook; private bool _closed;
    public DeskIcons(App app)
    {
        _app = app; _moved = (_, _, _, obj, _, _, _) => { if (obj == -9 /* the pointer */ && _hook != IntPtr.Zero) Show(); }; _rest.Tick += (_, _) => Rest();
        app.Tracker.ForegroundChanged += Turned; Turned();
    }
    private bool Used => _app.Tracker.ActiveApp == null && Native.Class(_app.Tracker.Foreground) is "Progman" or "WorkerW"; private double After => _app.Settings.IconsAway;
    private void Turned() { if (Used) Show(); else { Deaf(); if (Seen && !_rest.IsEnabled) Wait(After); } }
    private static bool Seen => Find() is var l && l != IntPtr.Zero && Native.IsWindowVisible(l);
    private void Wait(double seconds) { _rest.Stop(); _rest.Interval = TimeSpan.FromSeconds(Math.Max(0.5, seconds)); _rest.Start(); }
    private void Rest()
    {
        _rest.Stop(); bool used = Used; if (used && After - Native.Idle() is > 0.2 and var left) { Wait(left); return; }
        Put(false); if (used && _hook == IntPtr.Zero) _hook = Native.Listen(0x800B, 0x800B, _moved);
    }
    private void Show() { Deaf(); Put(true); Wait(After); }
    private void Deaf() { if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
    /// <summary>The action "Show or hide desktop icons".</summary>
    public void Toggle() { if (Seen) { _rest.Stop(); Deaf(); Put(false); } else Show(); }
    public void Dispose() { if (_closed) return; _closed = true; _rest.Stop(); Deaf(); _app.Tracker.ForegroundChanged -= Turned; Restore(); }

    /// <summary>The list of icons, wherever Explorer has it just now.</summary>
    internal static IntPtr View()
    {
        var view = Native.FindWindowExW(Native.FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        for (var w = IntPtr.Zero; view == IntPtr.Zero && (w = Native.FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero;) view = Native.FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view;
    }
    private static IntPtr Find() => View() is var v && v != IntPtr.Zero ? Native.FindWindowExW(v, IntPtr.Zero, "SysListView32", null) : IntPtr.Zero;
    /// <summary>Only the window with the icons. Windows' own switch for them stays as the user has it, and the mark, which goes with that window, says that Pier changed something.</summary>
    private static void Put(bool shown)
    {
        var l = Find(); if (l == IntPtr.Zero || Native.IsWindowVisible(l) == shown) return; Native.SetPropW(l, Mark, 1); Native.ShowWindowAsync(l, shown ? 8 : 0);
    }
    /// <summary>As Windows' own switch says. Nothing happens if Pier never touched them, because other programs hide them, too.</summary>
    public static void Restore()
    {
        var l = Find(); if (l == IntPtr.Zero || Native.GetPropW(l, Mark) == IntPtr.Zero) return; Native.SetPropW(l, Mark, IntPtr.Zero);
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"); Native.ShowWindowAsync(l, k?.GetValue("HideIcons") is 1 ? 0 : 8);
    }
}
