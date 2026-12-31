using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace Pier;

public sealed partial class Audio
{
    /// <summary>
    /// Which programs have a microphone open: Windows' list of the sound streams of each microphone, the same as in its volume mixer. This opens no microphone and hears nothing. Windows tells when a
    /// stream comes, starts or stops. Not for the thread of the interface; InUse asks it from one thread at a time.
    /// </summary>
    internal sealed class Ears : IDisposable
    {
        [ComVisible(true)] private sealed class Tell : INewSession, ISessionEvents
        {
            public Action<bool>? Now; // true: the list itself has changed
            public int OnSessionCreated(object s) { Now?.Invoke(true); return 0; }
            public int OnStateChanged(int state) { Now?.Invoke(state == 2); return 0; }
            public int OnSessionDisconnected(int why) { Now?.Invoke(true); return 0; }
            public int A(IntPtr a, IntPtr b) => 0; public int B(IntPtr a, IntPtr b) => 0; public int C(float v, int m, IntPtr c) => 0; public int D(uint n, IntPtr v, uint c, IntPtr x) => 0; public int E(IntPtr a, IntPtr b) => 0;
        }
        private readonly IEnumerator? _enum; private readonly Events _events = new(); private readonly Tell _tell = new(); private readonly List<ISessions> _from = new(); private readonly List<ISession> _all = new(); private volatile bool _old = true;
        public Ears(Action changed)
        {
            _tell.Now = anew => { if (anew) _old = true; changed(); }; _events.Any = () => { _old = true; changed(); };
            try { _enum = (IEnumerator)new Enumerator(); _enum.RegisterEndpointNotificationCallback(_events); } catch (COMException) { }
        }
        public List<uint> Read()
        {
            if (_old) Attach(); var used = new List<uint>(); foreach (var s in _all) if (s.GetState(out int state) == 0 && state == 1 && s.GetProcessId(out uint pid) >= 0 && pid != 0) used.Add(pid); return used;
        }
        private void Attach()
        {
            Leave(); _old = false; if (_enum == null || _enum.EnumAudioEndpoints(1, 1, out var mics) != 0 || mics == null || mics.GetCount(out uint n) != 0) return; var iid = typeof(ISessions).GUID;
            for (uint i = 0; i < n; i++)
            {
                if (mics.Item(i, out var d) != 0 || d == null || d.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0 || o is not ISessions m) continue;
                m.RegisterSessionNotification(_tell); _from.Add(m); if (m.GetSessionEnumerator(out var list) != 0 || list == null || list.GetCount(out int count) != 0) continue; // first the notification, so that nothing is missed in between
                for (int k = 0; k < count; k++) if (list.GetSession(k, out var x) == 0 && x is ISession s) { s.RegisterAudioSessionNotification(_tell); _all.Add(s); }
            }
        }
        private void Leave() { foreach (var s in _all) s.UnregisterAudioSessionNotification(_tell); foreach (var m in _from) m.UnregisterSessionNotification(_tell); _all.Clear(); _from.Clear(); }
        public void Dispose() { _tell.Now = null; _events.Any = null; Leave(); _enum?.UnregisterEndpointNotificationCallback(_events); }
    }
}

/// <summary>
/// Which programs a camera is sending pictures to. Windows' camera service keeps that list and tells of every change. This opens no camera and sees nothing of the pictures.
/// </summary>
internal sealed class Eyes : IDisposable
{
    [DllImport("mfplat", ExactSpelling = true)] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat", ExactSpelling = true)] private static extern int MFShutdown();
    [DllImport("mfsensorgroup", ExactSpelling = true)] private static extern int MFCreateSensorActivityMonitor(IReported back, out IMonitor? m);
    [ComImport, Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IReported { [PreserveSig] int OnActivitiesReport(IReports? r); }
    [ComImport, Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IMonitor { [PreserveSig] int Start(); [PreserveSig] int Stop(); }
    [ComImport, Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IReports { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetActivityReport(uint i, out IReport? r); }
    [ComImport, Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IReport { void A(); void B(); [PreserveSig] int GetProcessCount(out uint n); [PreserveSig] int GetProcessActivity(uint i, out IUser? u); }
    [ComImport, Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IUser { [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int GetStreamingState(out int on); }
    [ComVisible(true)] private sealed class Reported : IReported
    {
        public Action<List<uint>>? Now;
        public int OnActivitiesReport(IReports? all)
        {
            var used = new List<uint>(); if (all == null || all.GetCount(out uint n) != 0) return 0; // one camera each
            for (uint i = 0; i < n; i++) if (all.GetActivityReport(i, out var one) == 0 && one != null && one.GetProcessCount(out uint m) == 0)
                for (uint k = 0; k < m; k++) if (one.GetProcessActivity(k, out var u) == 0 && u != null && u.GetStreamingState(out int on) == 0 && on != 0 /* some programs only ask what the camera can do */ && u.GetProcessId(out uint pid) == 0) used.Add(pid);
            Now?.Invoke(used); return 0;
        }
    }
    private readonly Reported _reported = new(); private readonly IMonitor? _monitor; private readonly bool _started; private volatile List<uint> _now = new();
    /// <summary>Windows can tell. Its editions without media functions can't.</summary>
    public bool Works { get; }
    public Eyes(Action changed)
    {
        _reported.Now = now => { _now = now; changed(); };
        try { _started = MFStartup(0x00020070, 1) == 0; Works = _started && MFCreateSensorActivityMonitor(_reported, out _monitor) == 0 && _monitor?.Start() == 0; } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or COMException) { }
    }
    public List<uint> Read() => _now;
    public void Dispose() { _reported.Now = null; _monitor?.Stop(); if (_started) MFShutdown(); }
}

/// <summary>
/// Which apps are using the microphone, camera or location right now. Windows tells of every change, and nothing is asked at intervals. For the location there is only the list behind Windows' own privacy page,
/// in the registry. Newer Windows no longer writes the microphone and the camera there (seen on build 26300), so those come from where they are really used.
/// </summary>
internal sealed class InUse : IDisposable
{
    /// <summary>One app and one of the three. Own: Pier itself, with its camera mirror.</summary>
    internal sealed record Use(string Kind, string App, string Name, DateTime Since, bool Own = false);
    private sealed record Raw(string Kind, string? Id, string? Exe, DateTime? Since, DateTime? Until, bool Own);
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\"; internal const string Mic = "microphone", Cam = "webcam", Place = "location";
    public static readonly (string Key, string Glyph, string Name)[] Kinds = { (Cam, "\uE722", "Camera"), (Mic, "\uE720", "Microphone"), (Place, "\uE81D", "Location") };

    public List<Use> Now { get; private set; } = new();
    /// <summary>Uses that were over before anyone looked: the location is mostly asked for in a moment.</summary>
    public List<(Use Use, DateTime Until)> Over { get; private set; } = new();
    private readonly Action<Action> _post; private readonly Action _changed; private readonly object _gate = new(); private Audio.Ears? _ears; private Eyes? _eyes; private readonly List<News.Watch> _watch = new(); private volatile bool _closed; private int _asked;

    public InUse(Dispatcher ui, Action changed)
    {
        _post = a => ui.BeginInvoke(a); _changed = changed; Watch(Place); Ask();
        void Watch(string kind) => _watch.Add(new News.Watch(() => Registry.CurrentUser.OpenSubKey(Store + kind), ui, Ask));
    }
    /// <summary>Something has changed. Read on another thread, because Windows' sound service may be busy; several changes at once are read once.</summary>
    private void Ask()
    {
        if (_closed || Interlocked.Exchange(ref _asked, 1) != 0) return;
        Task.Run(() =>
        {
            lock (_gate)
            {
                if (_closed) return; Volatile.Write(ref _asked, 0); var all = new List<Raw>();
                try
                {
                    _ears ??= new(Ask); _eyes ??= new(Ask); foreach (uint pid in _ears.Read().Distinct()) Add(Mic, pid); if (_eyes.Works) foreach (uint pid in _eyes.Read().Distinct()) Add(Cam, pid); else Listed(all, Cam); Listed(all, Place);
                }
                catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException) { }
                _post(() => Take(all)); void Add(string kind, uint pid) { if (Native.ExePath(pid) is { } exe) all.Add(new(kind, Native.PackagedId(pid), exe, null, null, pid == Environment.ProcessId)); }
            }
        });
    }
    private static void Listed(List<Raw> all, string kind)
    {
        try { using var root = Registry.CurrentUser.OpenSubKey(Store + kind); if (root != null) Look(root, false); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        void Look(RegistryKey parent, bool desktop)
        {
            foreach (var n in parent.GetSubKeyNames())
            {
                using var k = parent.OpenSubKey(n); if (k == null) continue; if (n == "NonPackaged") { Look(k, true); continue; }
                if (Time(k, "LastUsedTimeStart") is not { } from) continue; var to = Time(k, "LastUsedTimeStop"); if (to != null && to < DateTime.UtcNow.AddHours(-UseLog.Hours)) continue; all.Add(new(kind, desktop ? null : n, desktop ? n.Replace('#', '\\') : null, from, to, false));
            }
        }
        static DateTime? Time(RegistryKey k, string name) => k.GetValue(name) is long t && t > 0 && t < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(t) : null;
    }
    private void Take(List<Raw> all)
    {
        if (_closed) return; var now = new List<Use>(); var over = new List<(Use, DateTime)>();
        foreach (var r in all)
        {
            var app = r.Exe == null ? Catalog.Apps.FirstOrDefault(a => a.Id.StartsWith(r.Id + "!", StringComparison.OrdinalIgnoreCase)) : Catalog.Match(r.Id, r.Exe); string id = app?.Id ?? (r.Exe != null ? AppEntry.ExePrefix + r.Exe.ToLowerInvariant() : r.Id!), name = app?.Name ?? (r.Exe != null ? Path.GetFileNameWithoutExtension(r.Exe) : r.Id!.Split('_')[0]);
            if (r.Until is { } until) { over.Add((new(r.Kind, id, name, r.Since!.Value, r.Own), until)); continue; }
            if (now.Any(u => u.Kind == r.Kind && u.App == id)) continue; now.Add(Now.Find(u => u.Kind == r.Kind && u.App == id) ?? new(r.Kind, id, name, r.Since ?? DateTime.UtcNow, r.Own)); // an app can have several programs
        }
        Over = over; Now = now; _changed();
    }
    public void Dispose() { _closed = true; foreach (var w in _watch) w.Dispose(); _watch.Clear(); Task.Run(() => { lock (_gate) { _ears?.Dispose(); _eyes?.Dispose(); _ears = null; _eyes = null; } }); }
}

/// <summary>Whether Windows lets programs use the camera and the microphone at all, as chosen in its privacy settings. It tells when that changes. Pier can't change it: Windows keeps that to its own page.</summary>
internal sealed class Access : IDisposable
{
    private readonly List<AppCapability> _all = new(); private readonly Action _changed; private volatile bool _cam, _mic; private bool _closed;
    public bool NoCamera => _cam; public bool NoMicrophone => _mic;
    public Access(Action changed) { _changed = changed; Task.Run(() => { foreach (var kind in new[] { InUse.Cam, InUse.Mic }) try { var c = AppCapability.Create(kind); lock (_all) { if (_closed) return; _all.Add(c); } c.AccessChanged += OnChanged; } catch (Exception e) when (Player.Odd(e) || e is TypeLoadException) { return; } /* older than Windows 10 of 2020 */ Look(); }); }
    private void OnChanged(AppCapability c, AppCapabilityAccessChangedEventArgs e) => Look();
    private void Look()
    {
        bool cam = _cam, mic = _mic; lock (_all) { if (_closed) return; foreach (var c in _all) try { bool no = c.CheckAccess() is AppCapabilityAccessStatus.DeniedByUser or AppCapabilityAccessStatus.DeniedBySystem; if (c.CapabilityName == InUse.Cam) cam = no; else mic = no; } catch (Exception e) when (Player.Odd(e)) { } }
        if (cam == _cam && mic == _mic) return; _cam = cam; _mic = mic; _changed();
    }
    public void Dispose() { lock (_all) { _closed = true; foreach (var c in _all) c.AccessChanged -= OnChanged; _all.Clear(); } }
}

/// <summary>
/// Which app used what in the last 24 hours, if the user wants that (Settings.UseHistory). Only names and times, in a file of its own on this PC, never in the settings, a profile, a log or crash.txt. It is written only
/// when a use begins or ends or something gets too old, and it goes when the setting is turned off. All times are UTC.
/// </summary>
internal sealed class UseLog
{
    public sealed class Item { public string Kind { get; set; } = ""; public string App { get; set; } = ""; public string Name { get; set; } = ""; public DateTime From { get; set; } /* null while it goes on */ public DateTime? To { get; set; } }
    internal const int Hours = 24; private const int Most = 2000; private static readonly TimeSpan Gap = TimeSpan.FromSeconds(5); private static string FilePath => Path.Combine(Settings.Dir, "privacy.json");
    private readonly List<Item> _all; private readonly bool _demo; public IReadOnlyList<Item> All => _all;

    public UseLog(List<Item>? demo = null)
    {
        _demo = demo != null; _all = demo ?? new(); if (_demo) return;
        try { if (File.Exists(FilePath)) _all = Clean(JsonSerializer.Deserialize<List<Item?>>(File.ReadAllText(FilePath)), File.GetLastWriteTimeUtc(FilePath), DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    /// <summary>What a file says. A use without an end was going on when Pier ended without a word: it was still so when the file was written.</summary>
    internal static List<Item> Clean(List<Item?>? all, DateTime written, DateTime now)
    {
        var good = new List<Item>(); foreach (var i in all ?? new()) if (i != null && InUse.Kinds.Any(k => k.Key == i.Kind) && !string.IsNullOrWhiteSpace(i.App) && !string.IsNullOrWhiteSpace(i.Name))
        {
            DateTime from = Utc(i.From), to = Utc(i.To ?? written); if (to < from) to = from; if (from > now) continue; if (to > now) to = now; good.Add(new Item { Kind = i.Kind, App = Catalog.Current(i.App), Name = i.Name.Length > 100 ? i.Name[..100] : i.Name, From = from, To = to });
        }
        Trim(good, now); return good; static DateTime Utc(DateTime t) => t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);
    }
    /// <summary>Begins what is new and ends what is over. An app that lets go for a moment only, as when it changes the microphone, goes on in the same line. True if something changed.</summary>
    internal static bool Follow(List<Item> all, IReadOnlyList<InUse.Use> now, IReadOnlyList<(InUse.Use Use, DateTime Until)> over, DateTime at)
    {
        bool any = false; foreach (var i in all) if (i.To == null && !now.Any(u => u.Kind == i.Kind && u.App == i.App)) { i.To = at; any = true; }
        foreach (var u in now) if (!all.Exists(i => i.To == null && i.Kind == u.Kind && i.App == u.App)) { any = true; if (all.FindLast(i => i.Kind == u.Kind && i.App == u.App && at - i.To <= Gap) is { } just) just.To = null; else all.Add(new Item { Kind = u.Kind, App = u.App, Name = u.Name, From = u.Since > at ? at : u.Since }); }
        foreach (var (u, until) in over) if (until <= at && until >= u.Since && !all.Exists(i => i.Kind == u.Kind && i.App == u.App && (i.To ?? at) >= u.Since)) { any = true; all.Add(new Item { Kind = u.Kind, App = u.App, Name = u.Name, From = u.Since, To = until }); }
        return Trim(all, at) || any;
    }
    internal static bool Trim(List<Item> all, DateTime now) { int gone = all.RemoveAll(i => i.To < now.AddHours(-Hours)); if (all.Count > Most) { gone += all.Count - Most; all.RemoveRange(0, all.Count - Most); } return gone > 0; }
    /// <summary>The stretches as parts of the last 24 hours, 0 to 1, in order and without overlaps.</summary>
    internal static List<(double From, double To)> Lane(IEnumerable<Item> all, DateTime now)
    {
        double At(DateTime t) => Math.Clamp(1 - (now - t).TotalHours / Hours, 0, 1); var lane = new List<(double From, double To)>();
        foreach (var i in all.Where(i => i.To == null || i.To > now.AddHours(-Hours)).OrderBy(i => i.From)) { double a = At(i.From), b = At(i.To ?? now); if (lane.Count > 0 && a <= lane[^1].To) lane[^1] = (lane[^1].From, Math.Max(lane[^1].To, b)); else lane.Add((a, b)); }
        return lane;
    }

    public void Look(IReadOnlyList<InUse.Use> now, IReadOnlyList<(InUse.Use, DateTime)> over) { if (!_demo && Follow(_all, now, over, DateTime.UtcNow)) Save(); }
    /// <summary>Once a minute: what is too old goes from the file, too.</summary>
    public void Age() { if (!_demo && Trim(_all, DateTime.UtcNow)) Save(); }
    public void End() { foreach (var i in _all) i.To ??= DateTime.UtcNow; if (!_demo && _all.Count > 0) Save(); }
    /// <summary>What is going on stays, from now on.</summary>
    public void Clear() { _all.RemoveAll(i => i.To != null); foreach (var i in _all) i.From = DateTime.UtcNow; Save(); }
    private void Save()
    {
        try { if (_all.Count == 0) { Delete(); return; } Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_all)); File.Move(FilePath + ".tmp", FilePath, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    /// <summary>The setting is off: nothing of it stays.</summary>
    public static void Delete() { foreach (var f in new[] { FilePath, FilePath + ".tmp" }) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
