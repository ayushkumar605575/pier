using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Pier;

/// <summary>Reserves a strip of screen (0 left, 1 top, 2 right, 3 bottom) for the top bar, and for the dock only if chosen.
/// The strip belongs to a small hidden window that outlives the bar or dock using it. Rebuilding those after a settings change
/// therefore leaves the free area alone; giving the strip up and taking it again would resize every maximized window twice.</summary>
public sealed class AppBar
{
    private sealed class Strip { public HwndSource Host = null!; public AppBar? User; public bool On; public Native.RECT Rect; }
    public static readonly uint Message = Native.RegisterWindowMessageW("PierAppBar");
    private static readonly Dictionary<(string Screen, uint Edge), Strip> Strips = new();
    private static bool _rebuilding;
    private readonly IntPtr _hwnd; private readonly string _screen; private (string, uint)? _key;
    public AppBar(IntPtr hwnd, string screen) { _hwnd = hwnd; _screen = screen; }

    private static Native.APPBARDATA Data(Strip s) => new() { Size = Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = s.Host.Handle, Callback = Message };

    /// <summary>Reserves the strip and returns where Windows actually put it.</summary>
    internal Native.RECT Reserve(uint edge, Native.RECT screen, int px)
    {
        var key = (_screen, edge); if (_key is { } old && old != key) Release(); _key = key;
        if (!Strips.TryGetValue(key, out var s))
        {
            var made = s = Strips[key] = new Strip { Host = new HwndSource(new HwndSourceParameters("Pier Space") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x08000080 }) };
            made.Host.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == Message && made.User is { } u) Native.PostMessageW(u._hwnd, Message, w, l); return IntPtr.Zero; });
        }
        s.User = this; var d = Data(s); bool added = !s.On;
        if (added) { Taskbar.Guard(); Native.SHAppBarMessage(0, ref d); s.On = true; }
        d.Edge = edge; d.Rect = screen; Trim(ref d.Rect);
        Native.SHAppBarMessage(2, ref d); Trim(ref d.Rect);
        void Trim(ref Native.RECT r) { switch (edge) { case 0: r.Right = r.Left + px; break; case 1: r.Bottom = r.Top + px; break; case 2: r.Left = r.Right - px; break; default: r.Top = r.Bottom - px; break; } }
        if (added || !d.Rect.Equals(s.Rect)) Native.SHAppBarMessage(3, ref d);
        return s.Rect = d.Rect;
    }
    /// <summary>Gives the strip up, or during a rebuild leaves it for the next bar or dock.</summary>
    public void Release()
    {
        if (_key is not { } key) return; _key = null;
        if (!Strips.TryGetValue(key, out var s) || s.User != this) return;
        s.User = null; if (!_rebuilding) Drop(key, s);
    }
    private static void Drop((string, uint) key, Strip s) { if (s.On) { Taskbar.Guard(); var d = Data(s); Native.SHAppBarMessage(1, ref d); } s.Host.Dispose(); Strips.Remove(key); }

    /// <summary>Closes the old bars and docks, keeping the strips the new ones will use.</summary>
    internal static void Rebuild(Action close, Func<string, uint, bool> wanted)
    {
        _rebuilding = true; try { close(); } finally { _rebuilding = false; }
        foreach (var (key, s) in Strips.ToList()) if (s.User == null && !wanted(key.Screen, key.Edge)) Drop(key, s);
    }
    public static void Forget() { foreach (var s in Strips.Values) s.On = false; } // Explorer restarted and dropped every registration
}

/// <summary>Hides the Windows taskbar and puts it back exactly as it was.</summary>
public static class Taskbar
{
    private static bool _hidden, _peek; private static long _peekAt; private static IntPtr _before;

    /// <summary>The taskbar of the main screen, not the window that stands in for it (Tray.cs).</summary>
    internal static IntPtr Real() { var h = IntPtr.Zero; while ((h = Native.FindWindowExW(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero && h == TrayIcons.Own) { } return h; }
    private static IEnumerable<IntPtr> Bars()
    {
        var h = Real();
        if (h != IntPtr.Zero) yield return h;
        for (var s = IntPtr.Zero; (s = Native.FindWindowExW(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) yield return s;
    }
    private static int State(int? set)
    {
        var d = new Native.APPBARDATA { Size = Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = Real() };
        if (set is int v) { d.LParam = new IntPtr(v); Native.SHAppBarMessage(10, ref d); return v; }
        return (int)Native.SHAppBarMessage(4, ref d);
    }

    public static void Hide(Settings s)
    {
        if (s.SavedTaskbarState == null) { s.SavedTaskbarState = State(null); s.Save(); } // written first, so a crash can be undone
        if (!_hidden) Solid(true); _hidden = true; if (State(null) != 1) State(1); Rehide();
    }
    /// <summary>Explorer often shows the taskbar again by itself; the window tracker calls this when it does.</summary>
    public static void OnShown(IntPtr h) { if (_hidden && Native.Class(h) is ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) { Rehides++; Rehide(); TrayIcons.Ahead(); } }
    public static int Rehides { get; private set; }
    private static readonly List<IntPtr> _clear = new(); private static System.Windows.Threading.DispatcherTimer? _guard;
    /// <summary>
    /// Whenever the room at an edge changes, Explorer shows the taskbars of the other screens for some frames, however quickly they are hidden again, because that has to wait for Explorer.
    /// So they are see-through for a second. If Pier is killed just then, the next start or --restore makes them visible (Solid).
    /// </summary>
    internal static void Guard()
    {
        if (!_hidden || _peek) return;
        if (_guard == null) { _guard = new() { Interval = TimeSpan.FromSeconds(1) }; _guard.Tick += (_, _) => Solid(); }
        foreach (var h in Bars()) { long style = (long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE); if ((style & Layered) != 0) continue; Native.SetWindowLongPtrW(h, Native.GWL_EXSTYLE, (IntPtr)(style | Layered)); Native.SetLayeredWindowAttributes(h, 0, 0, 2); _clear.Add(h); }
        _guard.Stop(); _guard.Start();
    }
    private const long Layered = 0x80000;
    private static void Solid(bool left = false)
    {
        _guard?.Stop(); foreach (var h in left ? Bars().ToList() : _clear) { long style = (long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE); if ((style & Layered) == 0) continue; Native.SetLayeredWindowAttributes(h, 0, 255, 2); Native.SetWindowLongPtrW(h, Native.GWL_EXSTYLE, (IntPtr)(style & ~Layered)); }
        _clear.Clear();
    }
    public static void Rehide()
    {
        if (!_hidden) return;
        if (_peek) { if (Environment.TickCount64 - _peekAt < 400 || InUse()) return; _peek = false; }
        foreach (var h in Bars()) if (Native.IsWindowVisible(h)) if (_clear.Contains(h)) Native.ShowWindowAsync(h, 0); /* nobody sees it, and Explorer is busy */ else Native.ShowWindow(h, 0);
    }

    /// <summary>Shows the hidden taskbar for as long as it is in use, to reach the icons beside its clock. A second call hides it again.</summary>
    public static async void Peek()
    {
        var bar = Real(); if (!_hidden || bar == IntPtr.Zero) return;
        if (_peek) { _peek = false; bool had = InUse(); Rehide(); if (had && Native.IsWindow(_before)) Native.SetForegroundWindow(_before); return; } // or the keyboard would stay with a hidden taskbar
        Solid(); _before = Native.GetForegroundWindow(); _peek = true; _peekAt = Environment.TickCount64; Native.ShowWindow(bar, 5); Native.SetForegroundWindow(bar); TrayIcons.Ahead();
        await System.Threading.Tasks.Task.Delay(500); Rehide(); // in case something else came to the front meanwhile
    }
    /// <summary>Is the taskbar, or something it opened such as the list of hidden icons, in front?</summary>
    private static bool InUse()
    {
        var front = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(front, out var pid); Native.GetWindowThreadProcessId(Real(), out var shell);
        return pid != 0 && pid == shell && Native.Class(front) is not ("Progman" or "WorkerW" or "CabinetWClass" or "ExploreWClass");
    }

    public static void Restore(Settings s)
    {
        if (s.SavedTaskbarState is not int old) return;
        _hidden = _peek = false; Solid(true);
        foreach (var h in Bars()) Native.ShowWindow(h, 5);
        State(old); s.SavedTaskbarState = null; s.Save();
    }
}

public static class Power
{
    public static (bool HasBattery, int Percent, bool Charging, bool Saver, int Seconds) Read()
    {
        if (!Native.GetSystemPowerStatus(out var p)) return default;
        return ((p.BatteryFlag & 128) == 0 && p.Percent <= 100, p.Percent, p.AcLine == 1, p.Status == 1, p.LifeTime);
    }

    /// <summary>The battery level of the last day, one point a minute. It is in memory only, and gone when Pier closes.</summary>
    public static readonly List<(DateTime At, int Percent, bool Plugged)> History = new();
    public static void Sample()
    {
        var p = Read(); if (!p.HasBattery) return; var now = DateTime.Now; if (History.Count > 0 && History[^1].Plugged == p.Charging && (now - History[^1].At).TotalSeconds is >= 0 and < 50) return;
        History.Add((now, p.Percent, p.Charging)); History.RemoveAll(x => x.At < now.AddHours(-24) || x.At > now);
    }
    /// <summary>What the battery itself reports: watts in (or out, below zero), what it holds now, when full and when it was new. Zero: not told.</summary>
    public static (double Watts, double Now, double Full, double New) Detail()
    {
        try { var r = Windows.Devices.Power.Battery.AggregateBattery.GetReport(); return ((r.ChargeRateInMilliwatts ?? 0) / 1000.0, (r.RemainingCapacityInMilliwattHours ?? 0) / 1000.0, (r.FullChargeCapacityInMilliwattHours ?? 0) / 1000.0, (r.DesignCapacityInMilliwattHours ?? 0) / 1000.0); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException) { return default; }
    }
}

public sealed class Meters
{
    private long _idle, _total;
    public (int Cpu, int Memory) Read()
    {
        Native.GetSystemTimes(out var i, out var k, out var u); // kernel time includes idle time
        long di = i - _idle, dt = k + u - _total; _idle = i; _total = k + u;
        var m = new Native.MEMORYSTATUSEX { Length = Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref m);
        return (dt <= 0 ? 0 : (int)Math.Clamp(100 - 100 * di / dt, 0, 100), (int)m.Load);
    }
}

/// <summary>Volume of the default speaker, updated by Windows callbacks.</summary>
public sealed partial class Audio : IDisposable
{
    /// <summary>Also for Sound: Windows has only one such object per program, and .NET knows it by the first class it was made with, so a second class for it can't be cast.</summary>
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IDevices? list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IDeviceEvents c);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IDeviceEvents c);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object? o);
        [PreserveSig] int OpenPropertyStore(int mode, out Native.IPropertyStore? store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string? id);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IDevice? d); }
    // Windows has no documented call for choosing the default device; this is the interface its own sound page uses. If it is missing, nothing happens.
    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] private class Policy { }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicy { void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J(); [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role); }

    /// <summary>Connected speakers or microphones.</summary>
    public List<(string Id, string Name, bool Current)> Devices()
    {
        var list = new List<(string, string, bool)>(); string? now = null; if (_enum == null) return list;
        if (_enum.GetDefaultAudioEndpoint(_flow, 1, out var d) == 0) d?.GetId(out now);
        if (_enum.EnumAudioEndpoints(_flow, 1, out var all) != 0 || all == null || all.GetCount(out var n) != 0) return list;
        for (uint i = 0; i < n; i++)
        {
            if (all.Item(i, out var x) != 0 || x == null || x.GetId(out var id) != 0 || id == null) continue; string name = "?"; var key = new Native.PROPERTYKEY { Fmt = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
            if (x.OpenPropertyStore(0, out var store) == 0 && store != null && store.GetValue(ref key, out var v) == 0) { if (v.Vt == 31) name = Marshal.PtrToStringUni(v.P1) ?? name; Native.PropVariantClear(ref v); }
            list.Add((id, name, id == now));
        }
        return list;
    }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessions { void A(); void B(); [PreserveSig] int GetSessionEnumerator(out ISessionList? list); [PreserveSig] int RegisterSessionNotification(INewSession c); [PreserveSig] int UnregisterSessionNotification(INewSession c); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionList { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object? s); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISession { [PreserveSig] int GetState(out int state); void B(); void C(); void D(); void E(); void F(); void G(); [PreserveSig] int RegisterAudioSessionNotification(ISessionEvents c); [PreserveSig] int UnregisterAudioSessionNotification(ISessionEvents c); void J(); void K(); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSounds(); }
    [ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INewSession { [PreserveSig] int OnSessionCreated([MarshalAs(UnmanagedType.IUnknown)] object s); }
    [ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionEvents { [PreserveSig] int A(IntPtr a, IntPtr b); [PreserveSig] int B(IntPtr a, IntPtr b); [PreserveSig] int C(float v, int m, IntPtr c); [PreserveSig] int D(uint n, IntPtr v, uint c, IntPtr x); [PreserveSig] int E(IntPtr a, IntPtr b); [PreserveSig] int OnStateChanged(int state); [PreserveSig] int OnSessionDisconnected(int why); }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionVolume { [PreserveSig] int SetVolume(float v, IntPtr ctx); [PreserveSig] int GetVolume(out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }

    /// <summary>One app's own volume, the same number Windows' volume mixer shows. An app can have several streams.</summary>
    public sealed class AppVolume
    {
        private readonly List<ISessionVolume> _parts = new(); internal AppEntry? App; public string Name = ""; internal bool Playing;
        internal void Add(object s) => _parts.Add((ISessionVolume)s);
        public double Level { get { float v = 0; _parts[0].GetVolume(out v); return v; } set { foreach (var p in _parts) p.SetVolume((float)Math.Clamp(value, 0, 1), IntPtr.Zero); } }
        public bool Muted { get { _parts[0].GetMute(out var m); return m; } set { foreach (var p in _parts) p.SetMute(value, IntPtr.Zero); } }
    }
    /// <summary>Apps with sound open on the current speaker, playing ones first. Read when the sound menu opens.</summary>
    public List<AppVolume> Apps()
    {
        var found = new Dictionary<string, AppVolume>(); var iid = typeof(ISessions).GUID;
        try
        {
            if (_enum == null || _enum.GetDefaultAudioEndpoint(_flow, 1, out var d) != 0 || d == null || d.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0 || o is not ISessions m || m.GetSessionEnumerator(out var list) != 0 || list == null || list.GetCount(out int n) != 0) return new();
            for (int i = 0; i < n; i++)
            {
                if (list.GetSession(i, out var x) != 0 || x is not ISession s || s.GetState(out int state) != 0 || state == 2) continue; bool system = s.IsSystemSounds() == 0; uint pid = 0; if (!system && (s.GetProcessId(out pid) < 0 || pid == 0 || pid == Environment.ProcessId)) continue;
                string? exe = system ? null : Native.ExePath(pid); var app = system || exe == null ? null : Catalog.Match(Native.PackagedId(pid), exe); if (!system && app == null && exe == null) continue;
                string key = system ? "" : app?.Id ?? exe!; if (!found.TryGetValue(key, out var a)) found[key] = a = new AppVolume { App = app, Name = system ? L.T("System sounds") : app?.Name ?? System.IO.Path.GetFileNameWithoutExtension(exe!) }; a.Add(x); a.Playing |= state == 1;
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        var all = new List<AppVolume>(found.Values); all.Sort((a, b) => a.Playing != b.Playing ? b.Playing.CompareTo(a.Playing) : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase)); return all;
    }
    /// <summary>The output after the one in use, without those left out; -1 if there is none.</summary>
    internal static int Next(List<(string Id, string Name, bool Current)> all, List<string> skip)
    {
        int now = all.FindIndex(d => d.Current); for (int i = 1; i <= all.Count; i++) { int at = (now + i) % all.Count; if (at != now && !skip.Contains(all[at].Id)) return at; } return -1;
    }
    public static bool Use(string id)
    {
        try { var p = (IPolicy)new Policy(); return p.SetDefaultEndpoint(id, 0) == 0 & p.SetDefaultEndpoint(id, 1) == 0 & p.SetDefaultEndpoint(id, 2) == 0; }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IVolumeEvents c);
        [PreserveSig] int UnregisterControlChangeNotify(IVolumeEvents c);
        [PreserveSig] int GetChannelCount(out int n);
        [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        [PreserveSig] int SetChannelVolumeLevel(uint c, float db, IntPtr ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float v, IntPtr ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint c, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float v);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolumeEvents { [PreserveSig] int OnNotify(IntPtr data); }
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEvents
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, Native.PROPERTYKEY key);
    }
    private sealed class Events : IVolumeEvents, IDeviceEvents
    {
        public Action? Volume, Device, Any; public int Flow;
        public int OnNotify(IntPtr data) { Volume?.Invoke(); return 0; }
        public int OnDeviceStateChanged(string id, int state) { Any?.Invoke(); return 0; }
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id) { if (flow == Flow && role == 1) Device?.Invoke(); return 0; }
        public int OnPropertyValueChanged(string id, Native.PROPERTYKEY key) => 0;
    }

    private readonly Events _events = new(); private readonly IEnumerator? _enum; private IVolume? _vol; private readonly int _flow;

    /// <param name="post">Moves work to the UI thread; callbacks arrive on audio threads.</param>
    public Audio(Action<Action> post, Action changed, bool microphone = false)
    {
        _flow = _events.Flow = microphone ? 1 : 0;
        try { _enum = (IEnumerator)new Enumerator(); } catch (COMException) { return; }
        _events.Volume = () => post(changed);
        _events.Device = () => post(() => { Attach(); changed(); Switched?.Invoke(); });
        _enum.RegisterEndpointNotificationCallback(_events);
        Attach();
    }
    private void Attach()
    {
        _vol?.UnregisterControlChangeNotify(_events); _vol = null;
        var iid = typeof(IVolume).GUID;
        if (_enum == null || _enum.GetDefaultAudioEndpoint(_flow, 1, out var d) != 0 || d == null) return;
        if (d.Activate(ref iid, 23, IntPtr.Zero, out var o) == 0) { _vol = o as IVolume; _vol?.RegisterControlChangeNotify(_events); }
    }
    /// <summary>Another device became the default one.</summary>
    public event Action? Switched;
    public bool Available => _vol != null;
    public double Level
    {
        get { float v = 0; _vol?.GetMasterVolumeLevelScalar(out v); return v; }
        set => _vol?.SetMasterVolumeLevelScalar((float)Math.Clamp(value, 0, 1), IntPtr.Zero);
    }
    public bool Muted { get { bool m = false; _vol?.GetMute(out m); return m; } set => _vol?.SetMute(value, IntPtr.Zero); }
    public void Dispose() { _vol?.UnregisterControlChangeNotify(_events); _enum?.UnregisterEndpointNotificationCallback(_events); _vol = null; }
}
