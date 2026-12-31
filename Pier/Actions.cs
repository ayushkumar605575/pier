using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace Pier;

/// <summary>Things that hot corners, shortcut keys and built-in dock icons can do.</summary>
public static class Actions
{
    public static readonly Dictionary<string, string> Names = new()
    {
        ["launchpad"] = "Launchpad", ["tasks"] = "Show all windows", ["taskshere"] = "Show all windows on this screen", ["tasksapp"] = "Show all windows of this app", ["desktop"] = "Show desktop", ["desktophere"] = "Show desktop on this screen", ["start"] = "Start menu", ["lock"] = "Lock screen",
        ["screenoff"] = "Turn screen off", ["taskbar"] = "Show or hide taskbar", ["dock"] = "Show or hide dock", ["dockkeys"] = "Use the dock with the keyboard", ["bar"] = "Show or hide top bar", ["island"] = "Show or hide the island", ["stage"] = "Stage Manager", ["stagenext"] = "Next app in Stage Manager", ["switch"] = "Switch windows", ["switchhere"] = "Switch windows on this screen", ["stageswitch"] = "Switch apps in Stage Manager", ["minimize"] = "Minimize the active window", ["focus"] = "Start or stop the focus timer", ["stopwatch"] = "Start or pause the stopwatch", ["break"] = "Take a break", ["bedtime"] = "Turn bedtime mode on or off", ["calendar"] = "Calendar", ["clock"] = "Clock", ["icons"] = "Show or hide desktop icons",
        ["ontop"] = "Keep the active window on top", ["pin"] = "Pin a small picture of the active window", ["pinsaway"] = "Remove all pinned pictures", ["tell"] = "Tell me when the active window is done", ["everystage"] = "Keep the active window in every stage", ["nextwindow"] = "Next window of the same app", ["goleft"] = "Go to the window on the left", ["goright"] = "Go to the window on the right", ["goup"] = "Go to the window above", ["godown"] = "Go to the window below", ["only"] = "Minimize all other windows", ["swapscreens"] = "Swap the two screens", ["gather"] = "Bring all windows to this screen", ["pointer"] = "Move the pointer to the other screen", ["tidy"] = "Place this screen's windows side by side", ["tidyback"] = "Put the windows placed side by side back", ["drop"] = "Drop-down app", ["now"] = "Write what I'm doing now", ["next"] = "Leave a note for when I'm back", ["prompter"] = "Start or pause the teleprompter", ["mirror"] = "Camera mirror", ["awake"] = "Keep the PC awake", ["tray"] = "Show the tray icons", ["clipboard"] = "Clipboard history", ["dim"] = "Darken what I'm not using",
        ["volup"] = "Volume up", ["voldown"] = "Volume down", ["mute"] = "Mute", ["output"] = "Next sound output", ["micmute"] = "Mute microphone", ["brightup"] = "Brightness up", ["brightdown"] = "Brightness down", ["profile"] = "Next profile"
    };
    static Actions()
    {
        foreach (var (k, v) in Snapper.Places) Names["snap:" + k] = v.Name;
        Names["snap:center"] = "Centre the window"; Names["snap:next"] = "Move to the next screen"; Names["snap:undo"] = "Back to its old place"; Names["saveplace"] = "Save this window's place…";
    }
    /// <summary>In front of an app's ID: a shortcut key that opens this app.</summary>
    public const string AppKey = "app:";
    public static bool Exists(string a) => Names.ContainsKey(a) || a.StartsWith(AppKey) || a.StartsWith(Layouts.Key) || a.StartsWith(Scenes.Key) || a.StartsWith(StageSets.Key) || a.StartsWith(OwnPlaces.Key);
    /// <summary>Is what this action belongs to turned on? If not, its key stays free for other programs.</summary>
    public static bool On(Settings s, string a) => a switch { "swapscreens" or "gather" => s.SwapScreens, "tidy" or "tidyback" => s.Tidy, "drop" => DropDown.Wanted(s), "now" => s.NowLine && s.TopBar, "next" => s.WhereWas, "prompter" => s.Island && s.IslandPrompt, "mirror" => s.Island && s.IslandMirror, _ => s.SnapFine || !a.StartsWith("snap:") || !Snapper.Fine(a[5..]) };
    private static readonly List<IntPtr> _minimized = new();

    public static void Run(string a)
    {
        var app = (App)Application.Current; if (!On(app.Settings, a)) { Osd.Message("\uE713", L.T("{0} is turned off in Settings", L.T(Names[a])), app.ShowSettings); return; }
        if (a.StartsWith("snap:")) { app.Snap.Run(a[5..]); return; } if (a.StartsWith(OwnPlaces.Key)) { app.Snap.Run(a); return; }
        if (a.StartsWith(Layouts.Key)) { if (Layouts.Find(app.Settings, a) is { } layout) Layouts.Open(app, layout); return; }
        if (a.StartsWith(Scenes.Key)) { if (Scenes.Find(app.Settings, a) is { } scene) Scenes.Run(app, scene); return; }
        if (a.StartsWith(StageSets.Key)) { if (StageSets.Find(app.Settings, a) is { } set) StageSets.Bring(app, set); return; }
        if (a.StartsWith(AppKey)) { if (Catalog.Find(a[AppKey.Length..]) is { } entry) app.Use(entry); else Osd.Message("\uE783", L.T("That app can't be found"), null); return; }
        switch (a)
        {
            case "launchpad": app.ToggleLaunchpad(app.InUse()); break;
            case "dockkeys": app.DockKeys(); break;
            case "saveplace": OwnPlaces.Ask(app); break;
            case "pin": app.Pinned.ToggleActive(); break;
            case "pinsaway": app.Pinned.Clear(); break;
            case "tell": if (app.Tracker.Windows.FirstOrDefault(w => w.Handle == app.Tracker.Foreground) is { } mine) app.Waits.Toggle(mine); else Osd.Message("\uE783", L.T("No window is active"), null); break;
            case "tasks" or "taskshere" or "tasksapp": app.ShowWindows(a, false); break;
            case "desktop": Desktop(app); break;
            case "desktophere": Desktop(app, app.Pointed().Handle); break;
            case "start": Native.PostMessageW(Taskbar.Real(), 0x112, new IntPtr(0xF130), IntPtr.Zero); break;
            case "lock": Native.LockWorkStation(); break;
            case "screenoff": app.ScreenOff(); break;
            case "taskbar": app.Settings.HideTaskbar = !app.Settings.HideTaskbar; app.ApplySettings(); break;
            case "dock": app.ToggleDock(); break;
            case "bar": app.Settings.TopBar = !app.Settings.TopBar; app.ApplySettings(); break;
            case "island": app.Settings.Island = !app.Settings.Island; app.ApplySettings(); break;
            case "stage": app.Settings.Stage = !app.Settings.Stage; app.ApplySettings(); break;
            case "icons": DesktopIcons(); break;
            case "clock": Shell.Open("ms-clock:"); break;
            case "volup": app.Status.Audio.Level += 0.05; break;
            case "voldown": app.Status.Audio.Level -= 0.05; break;
            case "mute": app.Status.Audio.Muted = !app.Status.Audio.Muted; break;
            case "output": Output(app); break;
            case "micmute": Talk.Toggle(app); break;
            case "brightup": Bright(app, 0.1); break;
            case "brightdown": Bright(app, -0.1); break;
            case "profile": Profiles.Next(app); break;
            case "switch": app.SwitchWindows(false); break;
            case "switchhere": app.SwitchWindows(false, true); break;
            case "stageswitch": app.StageSwitch(false); break;
            case "minimize": app.MinimizeActive(); break;
            case "focus": app.Focus.Toggle(); break;
            case "stopwatch": if (app.Settings.Island) app.Watch.Toggle(); else Osd.Message("\uE916", L.T("Turn on the island to use the stopwatch"), app.ShowSettings); break;
            case "break": app.Well.Break(true); break;
            case "bedtime": app.Well.ToggleBed(); break;
            case "stagenext": app.StageNext(); break;
            case "calendar": Shell.Open("outlookcal:"); break;
            case "ontop": if (app.Tracker.Windows.FirstOrDefault(w => w.Handle == app.Tracker.Foreground) is { Minimized: false } top) OnTop.Toggle(app, top); break;
            case "everystage": if (!app.Settings.Stage) Osd.Message("\uE7C4", L.T("This needs Stage Manager, which is off."), null); else if (app.Tracker.Windows.FirstOrDefault(w => w.Handle == app.Tracker.Foreground) is { Minimized: false } keep) app.Stay.Toggle(keep); break;
            case "nextwindow": if (app.Tracker.ActiveApp is { } active) app.Step(active, 1); break;
            case "goleft": Toward.Go(app, -1, 0); break; case "goright": Toward.Go(app, 1, 0); break; case "goup": Toward.Go(app, 0, -1); break; case "godown": Toward.Go(app, 0, 1); break;
            case "only": Toward.Only(app); break;
            case "swapscreens": app.Shift.Swap(); break;
            case "gather": app.Shift.Gather(); break;
            case "pointer": app.Along.Next(); break;
            case "tidy": app.SideBySide.Run(); break;
            case "tidyback": app.SideBySide.Undo(); break;
            case "drop": app.Drop?.Toggle(); break;
            case "now": NowLine.Ask(); break; case "next": WhereWas.Ask(); break;
            case "prompter": app.Island.Prompt(); break; case "mirror": app.Island.Reflect(); break;
            case "awake": app.Awake.Toggle(); break;
            case "tray": app.ShowTray(); break;
            case "clipboard": app.ShowClips(); break;
            case "dim": app.Settings.Dim = !app.Settings.Dim; app.Settings.Save(); app.Focus.Apply(); break;
        }
    }

    /// <summary>Until then the name of the new sound output is shown, instead of its volume.</summary>
    internal static long OutputNamed { get; private set; }
    private static void Output(App app)
    {
        var all = app.Status.Audio.Devices(); int next = Audio.Next(all, app.Settings.SkipOutputs); if (next < 0) { Osd.Message("\uE7F5", L.T("There is no other sound output to switch to"), null); return; }
        OutputNamed = Environment.TickCount64 + 1000; Osd.Message("\uE7F5", Audio.Use(all[next].Id) ? all[next].Name : L.T("The sound output couldn't be changed"), null);
    }
    private static async void Bright(App app, double by)
    {
        if (app.MonitorInUse() is { } d) { if (await Monitors.Step(d, by) is { } now) Osd.Level("\uE706", now); else App.NoAnswer(d); return; }
        if (Brightness.Get() is not double b) return; b = Math.Clamp(b + by, 0, 1); Brightness.Set(b); Osd.Level("\uE706", b);
    }

    /// <summary>Actions that make sense for a screen corner.</summary>
    public static readonly string[] CornerActions = { "launchpad", "tasks", "taskshere", "tasksapp", "switch", "switchhere", "desktop", "desktophere", "only", "start", "lock", "screenoff", "taskbar", "dock", "bar", "stage", "icons", "clipboard", "swapscreens", "gather", "tidy", "drop" };
    /// <summary>And for the empty part of the top bar.</summary>
    public static readonly string[] BarActions = CornerActions.Concat(new[] { "mute", "micmute", "output", "awake", "focus", "dim", "minimize", "now", "prompter", "mirror" }).ToArray();

    /// <summary>The same as right-clicking the desktop and choosing View > Show desktop icons.</summary>
    private static void DesktopIcons()
    {
        var view = Native.FindWindowExW(Native.FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        for (var w = IntPtr.Zero; view == IntPtr.Zero && (w = Native.FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero;) view = Native.FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view != IntPtr.Zero) Native.PostMessageW(view, 0x111, new IntPtr(0x7402), IntPtr.Zero);
    }

    /// <param name="screen">Only the windows of this screen, or all if there is none.</param>
    private static void Desktop(App app, IntPtr screen = default)
    {
        bool On(IntPtr h) => screen == IntPtr.Zero || app.ScreenOf(h) == screen; var stage = app.StageOn(screen); if (stage?.Idle == false) return;
        var open = app.Tracker.Windows.Where(w => !w.Minimized && On(w.Handle)).ToList(); bool any = open.Count > 0;
        _minimized.RemoveAll(h => !Native.IsWindow(h)); var here = _minimized.Where(h => Workspace.Has(h) && On(h)).ToList(); _minimized.RemoveAll(here.Contains); // those of another workspace wait until the user is there
        if (stage != null) // like a click on the desktop: Stage Manager's own windows fly to the strip, and out of it again
        {
            if (!any) stage.Back();
            else { if (app.ScreenOf(Native.GetForegroundWindow()) == screen) Native.TakeKeyboard(Native.FindWindowW("Progman", null)); var gone = stage.Clear(); open.RemoveAll(w => gone.Contains(w.Handle)); } // a window put aside would keep the keyboard
        }
        if (any) { _minimized.AddRange(open.Select(w => w.Handle)); app.Quietly(() => open.ForEach(w => w.Minimize())); }
        else foreach (var h in Enumerable.Reverse(here)) Native.ShowWindowAsync(h, 4);
    }

    /// <summary>Reads "Ctrl+Alt+Space" into the numbers Windows wants.</summary>
    /// <summary>What else in Pier has this shortcut key, also if it is turned off at the moment.</summary>
    public static List<string> UsedBy(Settings s, uint mods, uint key, string but = "") => s.Hotkeys.Where(h => h.Key != but && Exists(h.Key) && Parse(h.Value, out var m, out var k) && m == mods && k == key).Select(h => h.Key).ToList();
    /// <summary>What the user calls it.</summary>
    public static string NameOf(Settings s, string a) => a.StartsWith(AppKey) ? Wellbeing.NameOf(a[AppKey.Length..]) : a.StartsWith(Layouts.Key) ? s.Layouts.Find(l => l.Id == a)?.Name ?? a : a.StartsWith(Scenes.Key) ? s.Scenes.Find(x => x.Id == a)?.Name ?? a : a.StartsWith(StageSets.Key) ? s.StageSets.Find(x => x.Id == a)?.Name ?? a : a.StartsWith(OwnPlaces.Key) ? OwnPlaces.Find(s, a)?.Name ?? a : L.T(Names.GetValueOrDefault(a, a));
    public static bool Parse(string text, out uint mods, out uint key)
    {
        mods = key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (part)
            {
                case "Alt": mods |= 1; break; case "Ctrl": mods |= 2; break; case "Shift": mods |= 4; break; case "Win": mods |= 8; break;
                default: if (!Enum.TryParse<Key>(part, out var k)) return false; key = (uint)KeyInterop.VirtualKeyFromKey(k); break;
            }
        return key != 0 && mods != 0; // a bare key would be taken away from every other program
    }

    public static void ToggleDark()
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        int light = k.GetValue("AppsUseLightTheme") is int v && v == 0 ? 1 : 0; Light(light, light);
    }
    /// <summary>Sets Windows' own theme: 1 light, 0 dark, for apps and for Windows itself.</summary>
    internal static void Light(int apps, int system)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) { k.SetValue("AppsUseLightTheme", apps); k.SetValue("SystemUsesLightTheme", system); }
        Native.SendMessageTimeoutW(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "ImmersiveColorSet", 2, 200, out _);
    }

    /// <summary>Files Windows lists as recently opened by an app. Read only when its menu opens, and never stored.</summary>
    public static List<(string Name, string Path)> Recent(string appId, int max)
    {
        var list = new List<(string, string)>();
        try
        {
            var o = (IApplicationDocumentLists)new DocLists(); var iid = typeof(IObjectArray).GUID; var item = typeof(Native.IShellItem2).GUID;
            if (o.SetAppID(appId) == 0 && o.GetList(0, (uint)max, ref iid, out var a) == 0 && a is IObjectArray arr && arr.GetCount(out var n) == 0)
                for (uint i = 0; i < n; i++)
                    if (arr.GetAt(i, ref item, out var x) == 0 && x is Native.IShellItem2 s && s.GetDisplayName(0, out var name) == 0 && s.GetDisplayName(0x80058000, out var path) == 0 && name != null && path != null) list.Add((name, path));
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        return list;
    }
    [ComImport, Guid("86BEC222-30F2-47E0-9F25-60D11CD75C28")] private class DocLists { }
    [ComImport, Guid("3C594F9F-9F30-47A1-979A-C9E83D3D0A06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationDocumentLists
    {
        [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int GetList(int type, uint n, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? o);
    }
    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetAt(uint i, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? o); }
}

/// <summary>Brightness of a laptop's own screen.</summary>
public static class Brightness
{
    private static T? With<T>(Func<IntPtr, T?> f)
    {
        var h = Native.CreateFileW(@"\\.\LCD", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return default;
        try { return f(h); } finally { Native.CloseHandle(h); }
    }
    private static byte[]? Levels(IntPtr h) { var b = new byte[256]; return Native.DeviceIoControl(h, 0x230494, null, 0, b, b.Length, out int n, IntPtr.Zero) && n > 1 ? b[..n] : null; }
    /// <summary>0 to 1, or null if this PC has no adjustable built-in screen.</summary>
    public static double? Get() => With<object>(h =>
    {
        var l = Levels(h); var b = new byte[3];
        if (l == null || !Native.DeviceIoControl(h, 0x230498, null, 0, b, 3, out _, IntPtr.Zero)) return null;
        int i = Array.IndexOf(l, b[0] == 1 ? b[1] : b[2]); return i < 0 ? null : (double)i / (l.Length - 1);
    }) as double?;
    public static void Set(double v) => With<object>(h =>
    {
        if (Levels(h) is { } l) { byte x = l[(int)Math.Round(Math.Clamp(v, 0, 1) * (l.Length - 1))]; Native.DeviceIoControl(h, 0x23049C, new byte[] { 3, x, x }, 3, null, 0, out _, IntPtr.Zero); }
        return null;
    });
}

/// <summary>Bytes through the real network adapters, from local counters. The list of all adapters (often 40 and more) is read once a minute or when one goes; in between only those in use are asked.</summary>
public sealed class NetSpeed
{
    private const int Size = 1352, Flags = 1152, State = 1156, In = 1208, Out = 1280; // MIB_IF_ROW2, which starts with the adapter's LUID
    private Dictionary<ulong, (ulong In, ulong Out)> _last = new(); private readonly byte[] _row = new byte[Size]; private long _at, _listed = -60_000;
    public (double Down, double Up) Read()
    {
        long now = Environment.TickCount64; var read = now - _listed < 60_000 ? InUse() : null;
        if (read == null) { read = All(); if (read == null) return default; _listed = now; }
        double s = (now - _at) / 1000.0, i = 0, o = 0; // each adapter by itself: one that just came brings an old total with it
        foreach (var (id, n) in read) if (_last.TryGetValue(id, out var old) && n.In >= old.In && n.Out >= old.Out) { i += n.In - old.In; o += n.Out - old.Out; }
        _last = read; _at = now; return s <= 0 ? default : (i / s, o / s);
    }
    /// <summary>The network changed: look at all adapters next time.</summary>
    public void Again() => _listed = -60_000;
    /// <summary>Null if there are none, or one of them is no longer connected.</summary>
    private Dictionary<ulong, (ulong In, ulong Out)>? InUse()
    {
        if (_last.Count == 0) return null; var all = new Dictionary<ulong, (ulong In, ulong Out)>();
        foreach (var id in _last.Keys)
        {
            BitConverter.TryWriteBytes(_row, id); if (Native.GetIfEntry2(_row) != 0 || BitConverter.ToInt32(_row, State) != 1) return null;
            all[id] = (BitConverter.ToUInt64(_row, In), BitConverter.ToUInt64(_row, Out));
        }
        return all;
    }
    private static Dictionary<ulong, (ulong In, ulong Out)>? All()
    {
        if (Native.GetIfTable2(out var t) != 0) return null; var all = new Dictionary<ulong, (ulong In, ulong Out)>();
        try
        {
            long n = (uint)Marshal.ReadInt32(t);
            for (long k = 0; k < n; k++)
            {
                var row = t + 8 + (nint)(k * Size); byte flags = Marshal.ReadByte(row, Flags);
                if ((flags & 1) == 0 || (flags & 2) != 0 || Marshal.ReadInt32(row, State) != 1) continue; // hardware, not a filter, up
                all[(ulong)Marshal.ReadInt64(row)] = ((ulong)Marshal.ReadInt64(row, In), (ulong)Marshal.ReadInt64(row, Out));
            }
        }
        finally { Native.FreeMibTable(t); }
        return all;
    }
    public static string Text(double b) => b < 1000 ? "0 KB/s" : b < 1e6 ? $"{b / 1e3:0} KB/s" : $"{b / 1e6:0.0} MB/s";
}
