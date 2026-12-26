using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>Keeps chosen windows above all others. Which ones is written down before each change (Settings.SavedOnTop), because without Pier
/// nobody could undo it: they are let go when Pier ends, after a crash and by --restore.</summary>
internal static class OnTop
{
    private const uint Flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4000; // asynchronous: a hung app can't hold Pier up
    internal static string Key(IntPtr h) { Native.GetWindowThreadProcessId(h, out var pid); return $"{(long)h}:{pid}"; } // with the process, as Windows uses window numbers again
    internal static IntPtr Window(string key) => long.TryParse(key.Split(':')[0], out var n) && Native.IsWindow(new IntPtr(n)) && Key(new IntPtr(n)) == key ? new IntPtr(n) : IntPtr.Zero;

    /// <summary>Is it above the others now, whoever put it there?</summary>
    public static bool Is(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0;
    /// <summary>Did Pier put it there?</summary>
    public static bool Has(Settings s, IntPtr h) => s.SavedOnTop.Count > 0 && s.SavedOnTop.Contains(Key(h));

    public static async void Toggle(App app, Win w)
    {
        bool on = !Is(w.Handle); string name = w.App.Name; if (!await Set(app, w.Handle, on)) { Osd.Message("\uE783", L.T("Windows didn't allow this"), null); return; }
        Osd.Message(on ? "\uE840" : "\uE77A", L.T(on ? "{0} stays on top" : "{0} is no longer kept on top", name), null);
    }

    /// <summary>The same without a message. False if Windows didn't allow it: for a program running as administrator, for example.</summary>
    internal static async Task<bool> Set(App app, IntPtr h, bool on)
    {
        string key = Key(h); app.Settings.SavedOnTop.RemoveAll(k => k == key || Window(k) == IntPtr.Zero); if (on) app.Settings.SavedOnTop.Add(key); app.Settings.Save();
        Native.SetWindowPos(h, on ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST, 0, 0, 0, 0, Flags);
        for (int i = 0; i < 20 && Is(h) != on; i++) await Task.Delay(15);
        if (Is(h) != on) { if (on) { app.Settings.SavedOnTop.Remove(key); app.Settings.Save(); } return false; }
        app.UpdateStages(); app.AboveOnTop(); app.IslandOver(); return true;
    }

    /// <summary>Lets every window go that Pier kept on top.</summary>
    public static void Restore(Settings s)
    {
        if (s.SavedOnTop.Count == 0) return;
        foreach (var h in s.SavedOnTop.Select(Window)) if (h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Flags);
        s.SavedOnTop = new List<string>(); s.Save();
    }
}
