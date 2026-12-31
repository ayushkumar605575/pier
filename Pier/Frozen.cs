using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Pier;

/// <summary>
/// Apps that don't answer any more. Windows tells of no such moment, and nothing is asked at intervals: only when a menu opens, the pointer rests on an icon, or a click
/// on an app brought nothing. An app is ended only after a question, every time, because unsaved work is lost.
/// </summary>
internal static class Frozen
{
    /// <summary>Windows says so when a window hasn't looked at its messages for five seconds. This asks Windows, not the window, so it never waits.</summary>
    public static bool Is(Win w) => Native.IsHungAppWindow(w.Handle);
    /// <summary>These show the windows of others, or belong to Windows: ending one would take more along than the user means.</summary>
    internal static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase) { "explorer", "ApplicationFrameHost", "dwm", "sihost", "svchost", "csrss", "winlogon", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost" };
    private static bool _asks;

    /// <summary>After a click on an app: says so if that did nothing because the app doesn't answer.</summary>
    public static async void Look(App app, Win w)
    {
        if (!app.Settings.HangNotices || app.Posing) return; await Task.Delay(700); if (!Native.IsWindow(w.Handle) || !Is(w)) return;
        Osd.Message("\uE7BA", L.T("{0} isn't responding. Click to end it.", w.App.Name), () => End(app, w), true);
    }
    /// <summary>Ends the program that a window belongs to, after asking. One that answers again meanwhile stays.</summary>
    /// <param name="any">The user asked for this by name (Launchpad), so it needn't be frozen.</param>
    public static async void End(App app, Win w, bool any = false)
    {
        Native.GetWindowThreadProcessId(w.Handle, out uint pid); if (_asks || pid == 0 || pid == Environment.ProcessId) return; string name = w.App.Name, exe = Path.GetFileNameWithoutExtension(Native.ExePath(pid) ?? "");
        Process? p = null; if (!Shared.Contains(exe)) try { p = Process.GetProcessById((int)pid); _ = p.SafeHandle; /* held from here on, so the number can't go to another program while the question is open. Windows refuses it for one that runs as administrator */ } catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { p?.Dispose(); p = null; }
        if (p == null) { if (Native.IsWindow(w.Handle)) Osd.Message("\uE7BA", L.T("{0} can only be ended in Task Manager. Click to open it.", name), () => Shell.Open("taskmgr.exe"), true); return; }
        using (p)
        {
            int many = app.Tracker.Windows.Concat(app.Tracker.Lost).Count(x => { Native.GetWindowThreadProcessId(x.Handle, out uint own); return own == pid; });
            string ask = L.T(any ? "End {0} now?" : "{0} isn't responding. End it now?", name) + "\n\n" + L.T("Unsaved work in it is lost.") + (many > 1 ? " " + L.T("All {0} of its windows close.", many) : "");
            _asks = true; bool sure; var over = Over(app); try { sure = MessageBox.Show(over, ask, "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK; } finally { _asks = false; over.Close(); }
            if (!sure) return; if (!any && !p.HasExited && Native.IsWindow(w.Handle) && !Is(w)) { Osd.Message("\uE73E", L.T("{0} is responding again, so it wasn't ended.", name), null); return; }
            bool gone = await Task.Run(() => { try { p.Kill(); return p.WaitForExit(4000); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return p.HasExited; } });
            Osd.Message(gone ? "\uE73E" : "\uE7BA", L.T(gone ? "{0} was ended" : "{0} can only be ended in Task Manager. Click to open it.", name), gone ? null : () => Shell.Open("taskmgr.exe"), !gone);
        }
    }
    /// <summary>One pixel that owns the question. Windows may refuse Pier the keyboard while its picture of a frozen window is in front, and the question would then lie behind it.</summary>
    internal static Window Over(App app)
    {
        var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, Title = "Pier Question" }; var h = Ui.Handle(w); var b = app.InUse().Bounds;
        Ui.Put(h, (b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2, 1, 1); w.Show(); Native.TakeKeyboard(h); return w;
    }
    /// <summary>A question in front of everything. Only a clear yes counts.</summary>
    internal static bool Sure(App app, string ask) { if (_asks) return false; _asks = true; var over = Over(app); try { return MessageBox.Show(over, ask, "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK; } finally { _asks = false; over.Close(); } }
    /// <summary>One window for each frozen program among these.</summary>
    public static List<Win> Of(IEnumerable<Win> wins) => wins.Where(Is).DistinctBy(w => { Native.GetWindowThreadProcessId(w.Handle, out uint pid); return pid; }).ToList();
}
