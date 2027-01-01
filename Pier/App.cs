using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

public sealed class App : Application
{
    public Settings Settings { get; private set; } = null!;
    public WindowTracker Tracker { get; private set; } = null!;
    public Status Status { get; private set; } = null!;
    public PreviewWindow Preview { get; private set; } = null!;
    private readonly List<DockWindow> _docks = new(); private readonly List<TopBarWindow> _bars = new(); private readonly List<Window> _extras = new(); private readonly List<StageManager> _stages = new();
    private readonly Genie _genie = new(); private long _quietUntil; private readonly Dictionary<int, string> _keys = new();
    internal Pairs? Pairs { get; private set; } internal Snapper Snap { get; private set; } = null!; private DispatcherTimer? _screens;
    private ILaunchpad? _launchpad; private SettingsWindow? _settingsWindow; private HwndSource? _listener; private DispatcherTimer? _apply;
    private static string? _snapshot, _bench;
    /// <summary>What the island tells. The window that shows it exists only while the island is on.</summary>
    internal IslandState Island { get; private set; } = null!; private IslandWindow? _island;
    internal LapTimer Watch { get; } = new(); internal Wellbeing Well { get; private set; } = null!; internal Awake Awake { get; } = new();
    internal bool IslandHeld => _island?.Held == true; internal bool IslandNeedsBar => _island?.NeedsBar == true; internal bool IslandReading => _island?.Reading == true; internal bool IslandReady => _island?.Ready == true;
    /// <summary>The island shows what is going on, on whichever screen it is. No top bar shows the same then: nothing is there twice, and the island comes first.</summary>
    internal bool IslandShows => _island?.Shows == true; private bool _showed;
    private void Share() { bool on = IslandShows; if (on == _showed) return; _showed = on; _bars.ForEach(b => b.IslandChanged()); }
    internal (double Left, double Right)? IslandTakes(IntPtr screen) => _island is { } i && i.Monitor == screen ? i.Takes : null;
    internal void MakeRoom() => _bars.ForEach(b => b.MakeRoom());
    internal void FitIsland() { _island?.Decide(); Share(); }
    /// <summary>There is an island, even if a full-screen app hides it now.</summary>
    internal bool HasIsland => _island != null; internal double IslandScale => _island?.Scale ?? 1;
    /// <summary>The teleprompter or the mirror opened or closed: they also stay over a full-screen app, such as a call.</summary>
    internal void IslandHolds() { if (_island == null) return; Visibility(); Carry(); }
    private DispatcherTimer? _carry;
    /// <summary>The screen for the island: the main one, or the one in use.</summary>
    private Native.MonitorInfo? IslandScreen()
    {
        return Settings.IslandFollows ? ScreenUsed() : Native.Monitors().Find(m => m.Primary);
    }
    private IntPtr _at, _desk; private int _many = 1; private readonly List<Window> _leaving = new();
    /// <summary>
    /// The screen in use, for whatever goes along with the user: the one with the window in use, or, when the desktop comes to the front, the one that was clicked. It is never one that a full-screen app fills.
    /// Windows tells nothing of a click on the desktop while that is in front already.
    /// </summary>
    private Native.MonitorInfo? ScreenUsed()
    {
        var all = Native.Monitors(); var main = all.Find(m => m.Primary); if (all.Count < 2 || Posing) return main; var stay = all.Find(m => m.Handle == _at) ?? main; var h = Tracker.Foreground;
        var at = Tracker.ActiveApp != null ? Native.IsWindow(h) && !Native.IsIconic(h) ? Native.MonitorFromWindow(h, 2) : IntPtr.Zero : _desk;
        return at == IntPtr.Zero || Tracker.FilledOn(at) ? stay : all.Find(m => m.Handle == at) ?? stay;
    }
    /// <summary>Notes which screen was clicked, when that brought the desktop to the front. On the way to another workspace Windows brings it there by itself.</summary>
    private void Desk() => _desk = Tracker.ActiveApp == null && !Tracker.Switching && Native.Class(Tracker.Foreground) is "Progman" or "WorkerW" ? Pointed().Handle : IntPtr.Zero;
    /// <summary>Has this screen a bar, or a dock? "used" is the one in use, as of the last Build or Carry.</summary>
    private bool On(string where, Native.MonitorInfo m) => where switch { "all" => true, "used" => m.Handle == _at, _ => m.Primary };
    private bool Behind(Native.MonitorInfo to) => BarBehind(to) || DockBehind(to) || IslandBehind(to);
    private bool BarBehind(Native.MonitorInfo to) => Settings.BarWhere == "used" && _bars.Count == 1 && _bars[0].Monitor != to.Handle;
    private bool DockBehind(Native.MonitorInfo to) => Settings.DockWhere == "used" && _docks.Count == 1 && _docks[0].Monitor != to.Handle;
    private bool IslandBehind(Native.MonitorInfo to) => Settings.IslandFollows && _island != null && !Island.Holds /* it stays in front of the camera; IslandHolds looks again afterwards */ && _island.Monitor != to.Handle;

    /// <summary>Another screen may be in use. The top bar, the dock and the island follow, each if the user wants that, once the user has settled there, and never one that is being used, by the pointer, a menu or a file.</summary>
    internal void Carry()
    {
        if (_many < 2 || Posing || Snap?.Dragging == true || _grab?.Moving == true || ScreenUsed() is not { } next || !Behind(next)) { _carry?.Stop(); return; }
        if (_carry == null)
        {
            _carry = new DispatcherTimer(DispatcherPriority.Background); _carry.Tick += (_, _) =>
            {
                _carry.Stop(); if (_many < 2 || ScreenUsed() is not { } to || !Behind(to)) return; _at = to.Handle; bool free = !Ui.MenuOpen && !Island.Taking;
                Action? go = null; if (DockBehind(to) && free && !_docks[0].Busy) go += CarryDock(to); if (BarBehind(to) && free && !_bars[0].Busy && !IslandHeld) go += CarryBar(to);
                if (IslandBehind(to) && !IslandHeld && !Island.Offered && !Island.Taking) { _island!.MoveTo(to, _bars.Find(b => b.Monitor == to.Handle)); _island.SetVisible(true); _bars.ForEach(b => b.IslandChanged()); }
                if (go != null) { go(); Visibility(); } if (Behind(to)) { _carry.Interval = TimeSpan.FromSeconds(1); _carry.Start(); } // something is still in use
            };
        }
        _carry.Stop(); _carry.Interval = TimeSpan.FromMilliseconds(400); _carry.Start();
    }
    // Both make the new window, which takes a while, and return what sets it and the old one in motion, so that nothing stops halfway.
    private Action CarryBar(Native.MonitorInfo to)
    {
        var old = _bars[0]; var b = new TopBarWindow(this, to, true); _bars[0] = b; KeepUnderCorners(b); _leaving.Add(old); _island?.Lose(old);
        return () => { b.Arrive(); if (_island?.Monitor == to.Handle) _island.Join(b); old.Depart(() => Gone(old)); };
    }
    private Action CarryDock(Native.MonitorInfo to)
    {
        var old = _docks[0]; _dockAt = new() { to.Handle }; var d = new DockWindow(this, to); _docks[0] = d; KeepUnderCorners(d); _leaving.Add(old);
        return () => { d.Arrive(old); old.Depart(() => Gone(old)); };
    }
    /// <summary>Closing gives the room back, for which Explorer keeps Pier waiting. So the new one arrives first.</summary>
    private async void Gone(Window w) { if (!Motion.Simple) await System.Threading.Tasks.Task.Delay(120); if (_leaving.Remove(w)) w.Close(); Used(); }

    /// <summary>Whether another mode counts now (Motion). What moves asks for the mode itself; only what is drawn differently at rest must hear of it.</summary>
    /// <param name="build">Everything is built again anyway.</param>
    private void Moving(bool build = false)
    {
        bool blur = Glass.For(Settings), drawn = DockWindow.ByWindows; if (!Motion.Look(Settings)) { if (build) Ready(); return; } DrawWithCard(_launchpad is LaunchpadWindow); Status.Pace(); Icons.Shrink(); if (!Motion.Fine) LaunchpadWindow.DropLater(); Ready(); if (build) return;
        if (blur != Glass.For(Settings) || drawn != DockWindow.ByWindows) { Theme.Apply(Settings); Build(); } else _docks.ForEach(d => d.Rebuild());
    }
    private static bool _readying;
    /// <summary>"Performance" may use memory to answer faster: the names of files are read beforehand, a few seconds after the start. Not the icons of all apps as well: Windows needs 25 MB for that. Any other mode, or with the search for file names off, nothing is read, and what was read is dropped at once.</summary>
    private async void Ready()
    {
        if (!Finder.Keeps(Settings)) { Finder.Forget(); return; } if (_readying || Finder.Prepared || _bench != null || _snapshot != null) return; _readying = true;
        await System.Threading.Tasks.Task.Delay(5000); if (Finder.Keeps(Settings)) await Finder.Prepare(); _readying = false; Used();
    }
    private static bool _fixedDrawing, _cardFull;
    /// <summary>
    /// The graphics card draws Launchpad, which fills the screen; the processor draws the rest. The graphics driver takes about 26 MB and 13 threads as soon as it is used at all,
    /// and the small windows move as smoothly without it, although moving the dock takes about twice the processor time. In the mode "Performance" the card draws everything.
    /// </summary>
    private static void DrawWithCard(bool on) { if (!_fixedDrawing) RenderOptions.ProcessRenderMode = (on || Motion.Fine) && !_cardFull ? RenderMode.Default : RenderMode.SoftwareOnly; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == PdfPages.Command) { PdfPages.Serve(args[1]); return 0; } // a second process that only draws the pages of a PDF for Pier (Peek.cs)
        DrawWithCard(false);
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--data") Settings.Dir = Path.GetFullPath(args[i + 1]);
            if (args[i] == "--bench") _bench = Path.GetFullPath(args[i + 1]); // measures startup and animation cost, writes it to a file and exits
            if (args[i] == "--render") { DrawWithCard(args[i + 1] == "gpu"); _fixedDrawing = true; } // the same for every window, to compare
            if (args[i] == "--snapshot") _snapshot = Path.GetFullPath(args[i + 1]); // renders our own windows to PNG and exits
        }
        if (args.Contains("--restore")) { using var turn = Turn(); if (args.Contains("--guarded") && Mutex.TryOpenExisting(@"Local\Pier.Dock", out var open)) { open.Dispose(); return 0; } /* Pier runs again already, and the settings are its own */ var s = Settings.Load(); Taskbar.Restore(s); Badges.Restore(); Pier.DeskIcons.Restore(); Banners.Restore(s); Genie.TakeOver(s, false); Snapper.TakeOver(s, false); Evening.TakeOver(s, false, false); Daylight.Restore(s); DropDown.Restore(s); OnTop.Restore(s); return 0; }
        if (args.Contains("--quit")) { var open = Native.FindWindowW(null, "Pier Listener"); if (open != IntPtr.Zero) Native.PostMessageW(open, Native.RegisterWindowMessageW("PierQuit"), IntPtr.Zero, IntPtr.Zero); return 0; } // used by the installer // brings the taskbar back after a forced kill
        bool first; Mutex one; using (Turn()) one = new Mutex(true, @"Local\Pier.Dock", out first); using var held = one;
        if (!first) return 0;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        return app.Run();
    }

    /// <summary>Lets a --restore that is just working finish, so that a Pier that starts meanwhile doesn't lose what it borrows.</summary>
    private static IDisposable Turn() { var m = new Mutex(false, @"Local\Pier.Restore"); try { m.WaitOne(4000); } catch (AbandonedMutexException) { } return m; }
    private EventWaitHandle? _guard;
    /// <summary>The tiny second program that puts the taskbar back if Pier is ended by force (Guard.cs). Setting the event tells it that it isn't needed any more.</summary>
    private void Guarding()
    {
        if (Posing || !Settings.Guard) { Unguard(); return; } if (_guard != null) return; string exe = Path.Combine(AppContext.BaseDirectory, "Pier.Guard.exe"), dir = Path.GetFullPath(Settings.Dir).TrimEnd('\\'); _guard = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\Pier.Guard." + Environment.ProcessId);
        System.Threading.Tasks.Task.Run(() => { try { var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false }; start.ArgumentList.Add(Environment.ProcessId.ToString()); start.ArgumentList.Add(dir); System.Diagnostics.Process.Start(start)?.Dispose(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { } }); // without it Pier works as before
    }
    private void Unguard() { _guard?.Set(); _guard?.Dispose(); _guard = null; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Settings = Settings.Load();
        DispatcherUnhandledException += (_, x) => Fail(x.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, x) => Fail(x.ExceptionObject as Exception);
        if (!Settings.HideTaskbar) Taskbar.Restore(Settings); // left over from a crash
        DropDown.Restore(Settings);
        if (Settings.Minimize == "windows") Genie.TakeOver(Settings, false);
        Resources.MergedDictionaries.Add((ResourceDictionary)LoadComponent(new Uri("/Pier;component/Controls.xaml", UriKind.Relative)));
        Motion.Look(Settings); DrawWithCard(false); Ui.DragSliders(); L.Load(Settings.Language); Theme.Apply(Settings); Monitors.Folder = Settings.Dir; bool monitorCrash = Monitors.Crashed(); if (monitorCrash) { Settings.MonitorBrightness = false; Settings.Save(); }
        await Catalog.RefreshAsync(); UseDay.Now = Catalog.Current; if (Settings.Rename(Catalog.Current)) Settings.Save();
        Tracker = new WindowTracker(); Tracker.Rescan();
        Status = new Status(Settings); Focus = new FocusTimer(this); Well = new Wellbeing(this); if (Settings.Appearance == "system" && Theme.Dark != Theme.SystemIsDark()) Theme.Apply(Settings); /* bedtime mode just changed it */ Island = new IslandState(this); Island.Changed += () => _bars.ForEach(b => b.IslandChanged()); Previewing();
        uint restarted = Native.RegisterWindowMessageW("TaskbarCreated"), shell = Native.RegisterWindowMessageW("SHELLHOOK"), quit = Native.RegisterWindowMessageW("PierQuit"); // Explorer restarted; an app is flashing
        _listener = new HwndSource(new HwndSourceParameters("Pier Listener") { Width = 0, Height = 0, WindowStyle = 0, ExtendedWindowStyle = (int)Native.WS_EX_TOOLWINDOW });
        _listener.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) =>
        {
            if (m == shell && (long)w == 0x8006 && _waits != null) { var flashed = l; Dispatcher.BeginInvoke(() => _waits?.Flashed(flashed)); }
            if (m is >= 0x400 and < 0x500 && _badges != null) { done = true; return _badges.Got(m, w, l); }
            if (m == restarted) { if (Tray?.Said(w) != true) Dispatcher.BeginInvoke(() => { AppBar.Forget(); Build(); Stay.Renew(); Tray?.Renew(); }); }
            else if (m == quit) Dispatcher.BeginInvoke(Shutdown);
            else if (m == 0x1E) Dispatcher.BeginInvoke(() => { TimeZoneInfo.ClearCachedData(); Appointments.Again(); Status?.Retime(); }); // the clock or the time zone was changed; .NET keeps the old zone otherwise
            else if (m == 0x31E) Dispatcher.BeginInvoke(Build); // Windows' compositor was started anew, and what it drew for the dock is gone
            else if (m == 0x31D) Clips?.Arrived(); // something was copied; Windows says so only while the clipboard history is on
            else if (m == shell && (long)w is (4 or 0x8004)) Dispatcher.BeginInvoke(Tracker.UpdateForeground); // another window became active; the ordinary event for this doesn't always come
            else if (m == shell && (long)w == 0x8006 && Tracker.Windows.FirstOrDefault(x => x.Handle == l) is { } win && Tracker.ActiveApp != win.App && Environment.TickCount64 > _calmUntil) _docks.ForEach(d => d.Bounce(win));
            else if (m == 0x219 && (long)w is 0x8000 or 0x8004 && l != IntPtr.Zero && System.Runtime.InteropServices.Marshal.ReadInt32(l, 4) == 2) DiskChanged((long)w == 0x8000, System.Runtime.InteropServices.Marshal.ReadInt32(l, 12)); // a disk came or went
            else if (m == 0x218 && (long)w == 0x8013 && System.Runtime.InteropServices.Marshal.PtrToStructure<Guid>(l) == BrightnessSetting) { int percent = System.Runtime.InteropServices.Marshal.ReadInt32(l, 20); Dispatcher.BeginInvoke(() => BrightnessChanged(percent)); }
            else if (m == 0x218 && (long)w == 0xA) Dispatcher.BeginInvoke(() => { Moving(); _cues?.Plug(); }); // the charger came or went
            else if (m == 0x312 && (int)w >= Lent) { uint pressed = (uint)((long)l >> 16) & 0xFFFF; Dispatcher.BeginInvoke(() => _lent?.Invoke(pressed)); }
            else if (m == 0x312 && _keys.TryGetValue((int)w, out var action)) Dispatcher.BeginInvoke(() => PressKey(action));
            return IntPtr.Zero;
        });
        Native.RegisterShellHookWindow(_listener.Handle); var bright = BrightnessSetting; Native.RegisterPowerSettingNotification(_listener.Handle, ref bright, 0);
        _later.UnionWith(Settings.SavedAside.Select(OnTop.Window).Where(h => h != IntPtr.Zero)); if (Settings.SavedAside.Count > 0) { Settings.SavedAside = new(); Settings.Save(); }
        Status.Pace(); Ready(); Stay = new Stay(this); Pinned = new Pinned(this); Pairs = new Pairs(this); Lost(); Build(); DayWallpaper.Update(Settings); Profiles.Follow(this, Native.Monitors().Count); Scenes.Follow(this, Native.Monitors().Count);
        Status.Minute += () => { if (Settings.WallpaperFolder.Length > 0) DayWallpaper.Update(Settings); };
        Tracker.Minimizing += h => { if (Settings.Stage) _stages.ForEach(s => s.Left(h)); else if (Animated && Environment.TickCount64 > _quietUntil && Tracker.Windows.FirstOrDefault(w => w.Handle == h) is { } w && !Settings.NoAnimation.Contains(w.App.Id)) Animate(w, false, null); };
        Tracker.Shown += h => { if (Settings.Popups) Osd.HideNative(h); Island.DragSeen(h); }; Tracker.Gone += h => Island.DragGone(h);
        Status.VolumeChanged += () => { var a = Status.Audio; if (Settings.Popups && Environment.TickCount64 > Actions.OutputNamed && !_bars.Any(b => b.PopupOpen)) Osd.Level(Osd.Speaker(a), a.Muted ? 0 : a.Level, true); };
        PowerMode.Apply(Settings, true); Notices(); if (!Posing) Appointments.Load();
        Tracker.Moved += () => { _bars.ForEach(b => b.Fit()); FitIsland(); Carry(); Remember(); if (DocksApart) _docks.ForEach(d => d.OnWindowsChanged()); else _docks.ForEach(d => d.Evaluate()); _stages.ForEach(s => s.Reveal()); OtherScreen(); };
        Tracker.Changed += () => { _badges?.Clean(); Homes(); if (_later.Count > 0) BringLater(); _docks.ForEach(d => d.OnWindowsChanged()); _stages.ForEach(s => s.Update()); };
        Tracker.Changed += () => _bars.ForEach(b => b.Fit()); Tracker.MinimizedChanged += () => _bars.ForEach(b => b.Fit()); // a maximized window that isn't in use came or went
        Tracker.Changed += () => Awake.Look(this); Tracker.FilledChanged += () => Awake.Look(this); Tracker.ForegroundChanged += () => Awake.Look(this); Status.Changed += () => Awake.Look(this); Status.Minute += () => Awake.Look(this);
        Tracker.AskingChanged += () => _docks.ForEach(d => d.UpdateMarks());
        Tracker.MinimizedChanged += () => { Homes(); Fit(); InSight(); _docks.ForEach(d => d.OnWindowsChanged()); _stages.ForEach(s => s.Update()); }; // a window that took a moment to come back
        Tracker.ForegroundChanged += () => { Desk(); Fit(); InSight(); Remember(); _stands = (Tracker.Foreground, Native.MonitorFromWindow(Tracker.Foreground, 2)); _docks.ForEach(d => { d.Alert(Tracker.ActiveApp?.Id, false); d.Front(); }); if (Settings.Stage && Settings.StageDesktop && Native.Class(Tracker.Foreground) is "Progman" or "WorkerW") DesktopClicked(); Taskbar.Rehide(); _bars.ForEach(b => { b.OnActive(); b.Fit(); }); FitIsland(); Visibility(); Carry(); _docks.ForEach(d => d.Evaluate()); _stages.ForEach(s => s.Update()); };
        Tracker.Opening = Opening; Dropping(); Remembering(); Returning(); Leaving(); Reopening(); _ = System.Threading.Tasks.Task.Run(Shelf.Sweep); Clipping(); Hinting(); Offering(); Grabbing(); Guarding(); Colouring();
        Tracker.FilledChanged += () => { _bars.ForEach(b => b.Fit()); FitIsland(); Visibility(); Carry(); _docks.ForEach(d => d.Evaluate()); _stages.ForEach(s => s.Update()); };
        Status.Minute += () => { Power.Sample(); Notes.Remind(); Moving(); }; Power.Sample(); Notes.Remind(); Tracker.Raised += Focus.Follow; Tracker.ForegroundChanged += Focus.Follow; Tracker.Changed += Focus.Follow; Tracker.FilledChanged += Focus.Follow; if (!Posing) Focus.Apply();
        Tracker.Raised += () => Tray?.First(); Tracker.ForegroundChanged += () => Tray?.First(); Tracker.FilledChanged += () => Tray?.First(); Tracker.Changed += () => Tray?.Clean(); Status.Minute += () => Tray?.Join(); // the taskbar comes to the front at such moments
        Tracker.Raised += Taskbar.Rehide; Tracker.Raised += AboveOnTop; Tracker.Raised += () => { if (_island != null && OnTop.Is(Native.GetForegroundWindow())) LiftCorners(); _island?.Raise(); }; Tracker.Reordered += IslandOver;
        Tracker.Raised += () => { CornersOnTop(); CornersAgain(); }; // a taskbar that was clicked, for example
        SystemEvents.DisplaySettingsChanged += OnDisplay; SystemEvents.UserPreferenceChanged += OnPreference;
        Trim(); Used(); if (_snapshot == null && _bench == null) StageManager.Prune(this); if (monitorCrash) Osd.Stay("\uE706", L.T("Brightness of external monitors was turned off, because the PC or Pier stopped while it was being tried."));
        if (Settings.FirstRun && _snapshot == null && _bench == null) ShowWelcome();
        if (_snapshot != null) await Snapshot(_snapshot);
        if (_bench != null) await Bench(_bench);
    }

    private static readonly Guid BrightnessSetting = new("aded5e82-b909-4619-9949-f5d71dac0bcb"); private int _percent = -1; private bool _charging;
    /// <summary>Shows the brightness when it changes, in place of Windows' pop-up. Windows also reports it once at the start, and when the charger comes or goes.</summary>
    private void BrightnessChanged(int percent)
    {
        bool charging = Power.Read().Charging, show = _percent >= 0 && percent != _percent && charging == _charging; _percent = percent; _charging = charging; _bars.ForEach(b => b.ShowBrightness(percent));
        if (show && Settings.Popups && !_bars.Any(b => b.PopupOpen)) Osd.Level("\uE706", percent / 100.0);
    }

    /// <summary>Returns memory used by startup, Launchpad or the settings to Windows, once, when the app is quiet again.</summary>
    internal async void Trim()
    {
        await System.Threading.Tasks.Task.Delay(2000);
        if (_launchpad == null && _settingsWindow == null) Tidy();
    }
    private DispatcherTimer? _rest; private long _tidied, _lastUse, _firstUse;
    /// <summary>
    /// Something moved or was open. Once Pier has been left alone for ten seconds (in "Efficient", three) it gives back what that took, about 10 MB, in 5 ms. Something that
    /// moves again and again, such as a stopwatch in the island, puts this off for a minute at most. In "Performance", above its limit, it doesn't wait at all.
    /// </summary>
    internal void Used()
    {
        CardFull(); long now = _lastUse = Environment.TickCount64; if (_rest == null) { _rest = new DispatcherTimer(DispatcherPriority.Background); _rest.Tick += (_, _) => Look(); }
        if (now - _tidied > 20_000 && Motion.Heavy) Rest(); else if (!_rest.IsEnabled) { _firstUse = now; Wait(Quiet()); }
        static long Quiet() => Motion.Simple ? 3000 : 10_000;
        void Wait(long ms) { _rest!.Interval = TimeSpan.FromMilliseconds(ms); _rest.Start(); }
        void Look() { _rest!.Stop(); long time = Environment.TickCount64, left = Quiet() - (time - _lastUse); if (left > 50 && time - _firstUse < 60_000) Wait(left); else Rest(); }
        void Rest() { _rest!.Stop(); if (_launchpad != null || _settingsWindow != null) return; /* closing them does the same */ _tidied = Environment.TickCount64; Tidy(); }
    }
    private long _cardAsked;
    /// <summary>The graphics card may hold 200 MB for Pier, however many and large the screens are. Above that the processor draws everything until Pier is started again. Asked at most every 20 seconds, after a movement.</summary>
    private async void CardFull()
    {
        if (_cardFull || _fixedDrawing || RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly || Environment.TickCount64 - _cardAsked < 20_000) return;
        _cardAsked = Environment.TickCount64; if (await System.Threading.Tasks.Task.Run(Card.Used) > Motion.MostCard) { _cardFull = true; DrawWithCard(false); } // the question takes about 10 ms
    }
    private static int _tidies;
    /// <summary>From any thread. The spare glass is a window, so only the interface's own thread may close it. What a window leaves behind is often let go only a moment later, so a second look follows, and then Windows' own memory for Pier gives its spare blocks back, too.</summary>
    internal static void Tidy()
    {
        int mine = Interlocked.Increment(ref _tidies); if (Current?.Dispatcher.CheckAccess() == true) Frost.Tidy(); Once();
        System.Threading.Tasks.Task.Delay(3000).ContinueWith(_ => { if (mine != _tidies) return; Once(); var all = new Native.HEAPOPTIMIZE { Version = 1 }; Native.HeapSetInformation(IntPtr.Zero, 3 /* optimize resources */, ref all, 8); }); // 1 to 2 ms
        static void Once() => GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    /// <summary>Creates the dock and bar for each chosen monitor.</summary>
    private void Previewing() { Preview = new PreviewWindow(this); Preview.Dismissed += () => _docks.ForEach(d => d.Evaluate()); } // a hidden dock waits for its preview to close
    internal void Build()
    {
        if (Preview.Soft != Looks.On) { Preview.Dismiss(); Preview.Close(); Previewing(); } // the other look needs another kind of window
        if (_stages.Count == 0) Tracker.Kept.Clear(); // Stage Manager was just turned on: that is a choice for one app at a time
        Monitors.Forget(); var aside = _stages.SelectMany(s => s.PutAside).ToList(); bool own = _settingsWindow?.IsActive == true; if (!Settings.Stage) _stages.ForEach(s => s.BringBack(_later, !own)); else { aside.AddRange(_later); _later.Clear(); }
        _many = Native.Monitors().Count; _at = ScreenUsed()?.Handle ?? IntPtr.Zero; var screens = Native.Monitors().Where(m => On(Settings.BarWhere, m)).Select(m => m.Device).ToHashSet(); _dockAt = Native.Monitors().Where(m => On(Settings.DockWhere, m)).Select(m => m.Handle).ToHashSet(); var docks = Native.Monitors().Where(m => DockOn(m.Handle)).Select(m => m.Device).ToHashSet(); uint side = Settings.DockEdge switch { "left" => 0u, "right" => 2u, _ => 3u };
        AppBar.Rebuild(CloseAll, (screen, edge) => (edge == 1 ? screens : docks).Contains(screen) && (edge == 1 ? Settings.TopBar && !Settings.TopBarAutoHide && !(Settings.TopBarHideMaximized && Native.Monitors().Find(m => m.Device == screen) is { } on && Tracker.MaximizedOn(on.Handle)) : edge == side && Settings.DockMode == "reserve"));
        Genie.TakeOver(Settings, Settings.Minimize != "windows" && !Settings.Stage); Snapper.TakeOver(Settings, Settings.SnapDrag); Snap?.Dispose(); Snap = new Snapper(this, Snap); BindKeys(); _press?.Dispose(); _press = Settings.Stage ? new MinimizePress(Going, () => Genie.Hush(Settings, 1200)) : null;
        if (Settings.HideTaskbar) Taskbar.Hide(Settings); else Taskbar.Restore(Settings);
        Tracker.Seeks = Settings.DialogSigns && !Posing; Tracker.Seek(); if (Settings.HideTaskbar && (Settings.TaskBadges || Settings.Island && Settings.IslandWork) && _snapshot == null) (_badges ??= new Badges(this, _listener!.Handle)).Take(); else _badges?.Leave();
        Traying(); Spacing();
        var mons = Native.Monitors(); foreach (var m in mons)
        {
            // Stage Manager works on every screen, each for itself; the bar, the dock and the corners where the user wants them
            if (Settings.TopBar && On(Settings.BarWhere, m)) { var b = new TopBarWindow(this, m); _bars.Add(b); b.Show(); b.Place(); KeepUnderCorners(b); }
            if (Settings.Stage && StageSide(m, mons) is var edge and not StageSides.Off) { var s = new StageManager(this, m, edge == StageSides.Right); s.Adopt(aside); _stages.Add(s); }
            if (DockOn(m.Handle)) { var d = new DockWindow(this, m); _docks.Add(d); d.Show(); d.Place(); KeepUnderCorners(d); }
            if (!m.Primary && !Settings.AllMonitors) continue;
            foreach (var (corner, action) in Settings.Corners) if (Actions.Names.ContainsKey(action)) { var c = new HotCorner(m, corner, action) { Tag = m.Handle }; _extras.Add(c); c.Show(); }
            if (Settings.ScreenRadius >= 2) for (int i = 0; i < 4; i++) { var c = new RoundCorner(m, i % 2 == 0, i < 2, Settings.ScreenRadius) { Tag = m.Handle }; _extras.Add(c); c.Show(); }
        }
        if (Settings.Stage) foreach (var h in aside) if (Native.IsWindow(h) && StageOn(Native.MonitorFromWindow(h, 2)) == null) if (!Workspace.Has(h)) _later.Add(h); else if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 4); // its screen has no Stage Manager any more
        if (Settings.Island && IslandScreen() is { } at) { _island = new IslandWindow(this, at, _bars.Find(b => b.Monitor == at.Handle)); KeepUnderCorners(_island); }
        _stands = (Tracker.Foreground, Native.MonitorFromWindow(Tracker.Foreground, 2)); Island.Refresh(); Visibility(); Stay.Fit(); if (own) _settingsWindow?.Activate(); // the windows brought back mustn't cover it
    }

    /// <summary>Where Stage Manager stands on a screen: left, right, or off. The choice for one screen belongs to the monitor itself, because Windows may number them differently after they were unplugged.</summary>
    internal string StageSide(Native.MonitorInfo m, List<Native.MonitorInfo> all) => StageSides.Of(Settings.StageScreens.Count > 0 && Monitors.All.Find(d => d.Device == m.Device) is { } d ? Settings.StageScreens.GetValueOrDefault(d.Key, "") : "", Settings.StageSide, m.Bounds, all.Select(x => x.Bounds));

    private HashSet<IntPtr> _dockAt = new();
    /// <summary>Does this screen have a dock?</summary>
    internal bool DockOn(IntPtr monitor) => _dockAt.Contains(monitor);
    /// <summary>Each dock shows only its own screen. With a single dock there is nothing to divide.</summary>
    internal bool DocksApart => Settings.DockOwn && _dockAt.Count > 1;

    private void CloseAll()
    {
        Calm?.Leave(); Overview.Leave(); Halves.Leave(); _genie.Stop(); _carry?.Stop(); _island?.Close(); _island = null; /* before the bar that owns it */ foreach (var w in _leaving.ToList()) w.Close(); _leaving.Clear(); foreach (var d in _docks) d.Close(); foreach (var b in _bars) b.Close(); foreach (var s in _stages) s.Dispose(); foreach (var x in _extras) x.Close();
        _docks.Clear(); _bars.Clear(); _stages.Clear(); _extras.Clear();
    }

    /// <summary>Registers the user's shortcut keys. Windows tells Pier only about these exact combinations.</summary>
    /// <param name="only">Only this one, while something is open that needs the others itself.</param>
    internal void BindKeys(string? only = null) { _only = only; Bind(); }
    private string? _only; private bool _choosing;
    /// <summary>While a box in Settings waits for a key, none of Pier's own is registered: Windows would keep a key that is in use from the box, and Pier would do what it is for.</summary>
    internal void ChooseKeys(bool on) { if (_choosing == on) return; _choosing = on; Bind(); }
    /// <summary>Does no other program have this key? Ask only while a key is chosen.</summary>
    internal bool KeyFree(uint mods, uint key) { if (!Native.RegisterHotKey(_listener!.Handle, Trial, mods | 0x4000, key)) return false; Native.UnregisterHotKey(_listener.Handle, Trial); return true; }
    /// <summary>What a shortcut key does.</summary>
    internal void PressKey(string action) { Along.ByKey(); if (action == "stageswitch") StageSwitch(true); else if (action is "switch" or "switchhere") SwitchWindows(true, action == "switchhere"); else if (action is "tasks" or "taskshere" or "tasksapp") ShowWindows(action, true); else if (!StageKeys.Press(this, action)) Actions.Run(action); }
    private void Bind()
    {
        string? only = _only; foreach (var id in _keys.Keys) Native.UnregisterHotKey(_listener!.Handle, id); _keys.Clear(); if (_choosing) return; int n = 1;
        foreach (var (action, text) in Settings.Hotkeys)
            if ((only == null || action == only) && Actions.Exists(action) && Actions.On(Settings, action) && Actions.Parse(text, out var mods, out var key) && Native.RegisterHotKey(_listener!.Handle, n, mods | 0x4000, key)) _keys[n++] = action;
        if (only != null) return; StageKeys.Clear(); // after the user's own keys, which come first
        foreach (var (action, mods, key) in StageKeys.For(Settings)) if (Native.RegisterHotKey(_listener!.Handle, n, mods | 0x4000, key)) _keys[n++] = action; else StageKeys.Failed(action);
    }
    private const int Trial = 0x6FFF, Lent = 0x7000; private Action<uint>? _lent; private int _lentMany;
    /// <summary>Borrows single keys from Windows for as long as something is open that must not take the keyboard from the user's app; null gives them back.</summary>
    internal void LendKeys(Action<uint>? act, params uint[] keys)
    {
        for (; _lentMany > 0; _lentMany--) Native.UnregisterHotKey(_listener!.Handle, Lent + _lentMany - 1); _lent = act; foreach (var k in keys) Native.RegisterHotKey(_listener!.Handle, Lent + _lentMany++, 0, k);
    }
    /// <summary>One more, for as long as the others.</summary>
    internal void LendMore(uint key) { if (_lent != null) Native.RegisterHotKey(_listener!.Handle, Lent + _lentMany++, 0, key); }
    /// <summary>The clipboard history: in the island if the user wants that and it can show it, otherwise its own window.</summary>
    internal void ShowClips() { if (Settings.IslandClipKey && !ClipWindow.IsOpen && _island?.Ask() == true) return; ClipWindow.Toggle(this); }

    private BluetoothNotice? _bluetooth;
    private void Notices() { if (Settings.BluetoothNotices) _bluetooth ??= new BluetoothNotice(Dispatcher); else { _bluetooth?.Dispose(); _bluetooth = null; } 
        if ((Settings.DeviceBattery || Settings.ShowDevices && Settings.TopBar || Cues.Devices(Settings)) && !Posing)
        {
            if (_charge == null) { _charge = new Charge(Dispatcher); _charge.Changed += () => { DevicesChanged?.Invoke(); foreach (var b in _bars) b.ShowDevices(); }; _charge.Came += d => _cues?.Came(d); } _charge.Tells = Settings.DeviceBattery;
        }
        else { _charge?.Dispose(); _charge = null; }
        if (Cues.Needed(Settings) && !Posing) { if (_cues == null) _cues = new Cues(this); else _cues.Renew(); } else { _cues?.Dispose(); _cues = null; }
    }
    private Charge? _charge; private Cues? _cues;
    /// <summary>The scenes in Settings have changed: what starts them by itself.</summary>
    internal void Cueing() => Notices();
    /// <summary>The Bluetooth devices that are connected, while Pier listens for them.</summary>
    internal IReadOnlyList<Device> Devices => _charge?.Now ?? (Posing ? _shown : Array.Empty<Device>()); private static readonly Device[] _shown = { new("Headphone", "Headphones", 82), new("Mouse", "Mouse", 15) };
    internal bool Watches => _charge != null || Posing; internal event Action? DevicesChanged;
    private void DiskChanged(bool added, int mask) => Dispatcher.BeginInvoke(() =>
    {
        Status.ReadDisks(); if (!Settings.DiskNotices) return;
        for (int i = 0; i < 26; i++) if ((mask >> i & 1) != 0) { string root = (char)('A' + i) + ":\\"; if (added) Osd.Message("\uE88E", L.T("{0} connected. Click to open.", root[..2]), () => Shell.Open(root)); else Osd.Message("\uF847", L.T("{0} removed", root[..2]), null); }
    });

    // ---- minimize animation ---------------------------------------------------------------------------------

    private bool Animated => Settings.Minimize != "windows" && !Power.Read().Saver && !Tracker.Fullscreen;
    private void Animate(Win w, bool reverse, Action? done)
    {
        var mon = Native.MonitorFromWindow(w.Handle, 2); var dock = _docks.FirstOrDefault(d => d.Monitor == mon); var info = Native.Monitors().Find(m => m.Handle == mon);
        if (dock == null || info == null || dock.IconRect(w) is not { } icon) { done?.Invoke(); return; }
        _genie.Play(w.Handle, Place(w.Handle), icon, info, dock.Edge, reverse, Settings.Minimize == "scale", Settings.AnimationSpeed, done);
        if (!_genie.Busy) done?.Invoke();
    }
    /// <summary>Brings a window to the front, with the reverse animation if it was minimized.</summary>
    public void Restore(Win w) { Frozen.Look(this, w); if (w.Minimized && Animated && !Settings.Stage && !Settings.NoAnimation.Contains(w.App.Id)) Animate(w, true, w.Activate); else w.Activate(); }
    private string? _guest; private long _guestUntil;
    /// <summary>With Stage Manager: brings an app to those in front instead of in their place, until another app is brought in. One that isn't open yet has half a minute to show its windows.</summary>
    /// <param name="only">The windows that were meant, if not all of the app.</param>
    internal void Beside(AppEntry a, Action? launch = null, List<Win>? only = null)
    {
        var wins = Tracker.ByUse().Where(w => w.App == a && (only == null || only.Count == 0 && Settings.DockElsewhere == "go" || only.Contains(w))).ToList();
        if (wins.Count == 0) { _guest = a.Id; _guestUntil = Environment.TickCount64 + 30000; (launch ?? a.Launch)(); }
        else if (wins.Any(w => _stages.Any(s => s.Monitor == Native.MonitorFromWindow(w.Handle, 2) && !w.Minimized && !s.HasCard(w.Handle)))) wins.First(w => !w.Minimized).Activate(); // it is there already
        else if (wins.Select(w => (Win: w, Stage: _stages.Find(s => s.HasCard(w.Handle)))).FirstOrDefault(x => x.Stage != null) is { Stage: { } stage } at) stage.Beside(at.Win); else wins[0].Activate();
    }
    /// <summary>The user went on to another app, so nobody is waited for any more.</summary>
    internal void NoGuest() => _guest = null;
    /// <summary>Only pictures or measurements are being made: nothing of the user's is read.</summary>
    internal bool Posing => _snapshot != null || _bench != null; internal static bool Snapping => _snapshot != null;
    private Badges? _badges;
    internal (int State, double Value, System.Windows.Media.Imaging.BitmapSource? Icon) MarkOf(string app, IntPtr one = default) => Settings.TaskBadges ? _badges?.For(app, one) ?? default : default;
    internal void Marked() => _docks.ForEach(d => d.UpdateMarks());
    private Places? _places;
    /// <summary>Remembers where apps are, or stops and forgets it.</summary>
    /// <summary>The clipboard history, or null while it is off. Turning it off deletes what it kept.</summary>
    internal Clips? Clips { get; private set; }
    /// <summary>Puts a text on the clipboard that the mirror read. It comes into the history like any other copy, if that is on.</summary>
    internal System.Threading.Tasks.Task<bool> Copy(string text) { var c = new Clip { Text = text, At = DateTime.Now, Read = true }; var h = _listener!.Handle; return Clips?.Take(c) ?? System.Threading.Tasks.Task.Run(() => Board.Write(h, Board.Shapes(c))); }
    /// <summary>Puts a sign-in code on the clipboard, marked as secret, so that it comes into no history. The code stays there until the next copy, as any other.</summary>
    internal System.Threading.Tasks.Task<bool> CopySecret(string text) { var h = _listener!.Handle; return System.Threading.Tasks.Task.Run(() => Board.Write(h, Board.Shapes(new Clip { Text = text }), true)); }
    internal Hints? Hints { get; private set; }
    private void Hinting() { if (Posing) return; if (Settings.Hints) Hints ??= new Hints(this); else { Hints?.Dispose(); Hints = null; if (Settings.HintNos.Count > 0) { Settings.HintNos.Clear(); Settings.Save(); } } }
    private void Clipping()
    {
        if (Posing) return; bool all = Settings.ClipHistory, last = Offers.Copies(Settings) || Settings.Shelves; /* the island needs only the last copy */ if (!Settings.Shelves) if (Settings.Shoots) Shelf.Leave(c => !c.Shot); else Shelf.Forget();
        if (!all) ClipWindow.Shut(); if (Clips != null && (Clips.Whole != all || !all && !last)) { Clips.Changed -= Island.Told; Clips.End(); Clips = null; Island.Told(); } if (!all) Clips.Delete(); if (!all && !last) return;
        if (Clips == null) { Clips = new Clips(this, _listener!.Handle, all); if (all) Clips.Changed += Island.Told; } else Clips.Apply();
    }
    /// <summary>What fits the app in front, or null while that is off.</summary>
    internal Offers? Offers { get; private set; }
    private void Offering() { if (Posing) return; if (Settings.Offers && Settings.Island) { if (Offers == null) { Offers = new Offers(this); Offers.Changed += Island.Told; } Offers.Apply(); } else { Offers?.Dispose(); Offers = null; Island.Told(); } }
    private void Remembering() { if (_snapshot != null || _bench != null) return; if (Settings.ReturnApps) _places ??= new Places(this); else { _places?.Dispose(); _places = null; Places.Forget(); } }
    private WhereWas? _where;
    /// <summary>What was in use before a long break: made only while the setting is on.</summary>
    private void Leaving() { if (Posing) return; if (Settings.WhereWas) _where ??= new WhereWas(this); else { _where?.Dispose(); _where = null; } }
    /// <summary>What was closed last, or null while that is off.</summary>
    internal RecentlyClosed? Closed { get; private set; }
    /// <summary>The icons on the desktop, or null while they stay.</summary>
    internal DeskIcons? DeskIcons { get; private set; } private Shots? _shots;
    /// <summary>Apps that run on without a window, or null while nobody wants to know.</summary>
    internal StillOn? Still { get; private set; }
    /// <summary>The picture over the screens while nobody is there, or null while that is off.</summary>
    internal Calm? Calm { get; private set; }
    private void Reopening()
    {
        if (Posing) return; if (Settings.ReopenList && Settings.Launchpad) Closed ??= new RecentlyClosed(this); else { Closed?.Dispose(); Closed = null; }
        if (Settings.IconsAway > 0) DeskIcons ??= new DeskIcons(this); else { DeskIcons?.Dispose(); DeskIcons = null; }
        if (Settings.Dots && Settings.DotsBehind) { if (Still == null) { Still = new StillOn(this); Still.Changed += () => _docks.ForEach(d => d.UpdateDots()); _docks.ForEach(d => d.UpdateDots()); } } else { var old = Still; Still = null; old?.Dispose(); }
        if (Settings.CalmAfter > 0) { if (Calm == null) Calm = new Calm(this); else Calm.Arm(); } else { Calm?.Dispose(); Calm = null; }
        if (Settings.Shoots) _shots ??= new Shots(this); else { _shots?.Dispose(); _shots = null; }
    }
    private Comeback? _back;
    /// <summary>Open windows go back when a screen returns: made only while something would use it.</summary>
    private void Returning() { if (Posing) return; if (Comeback.Wanted(Settings)) _back ??= new Comeback(this); else { _back?.Dispose(); _back = null; } }
    /// <summary>The icons beside the clock of the hidden taskbar, or null.</summary>
    internal TrayIcons? Tray { get; private set; }
    private void Traying()
    {
        if (Posing || !(Settings.HideTaskbar && Settings.TopBar && Settings.TrayIcons)) { Tray?.Dispose(); Tray = null; return; }
        if (Tray == null) { Tray = new TrayIcons(this); Tray.Changed += () => _bars.ForEach(b => b.ShowTray()); } else Tray.Join();
    }
    /// <summary>The workspaces for the top bar, or null while it doesn't show them.</summary>
    internal Spaces? Spaces { get; private set; }
    private void Spacing() { if (!Settings.TopBar || Settings.BarSpaces.Length == 0) { Spaces?.Dispose(); Spaces = null; } else if (Spaces == null) { Spaces = new Spaces(Dispatcher, Posing); Spaces.Changed += () => _bars.ForEach(b => b.ShowSpaces()); } }
    /// <summary>For the shortcut key: the list on the screen in use if it has a top bar, otherwise the taskbar itself.</summary>
    internal void ShowTray() { var at = InUse().Handle; if (Tray != null && _bars.Where(b => b.IsVisible).OrderByDescending(b => b.Monitor == at).FirstOrDefault() is { } bar) bar.TrayList(true); else Taskbar.Peek(); }
    /// <summary>The windows that stay in every stage.</summary>
    internal Stay Stay { get; private set; } = null!;
    internal Pinned Pinned { get; private set; } = null!;
    private Grab? _grab;
    /// <summary>Moving windows from anywhere in them: made only while the user wants it, because Windows then asks Pier about the mouse.</summary>
    internal void Grabbing() { if (Settings.Grab && !Posing) { if (_grab == null) _grab = new Grab(this); else _grab.Look(); } else { _grab?.Dispose(); _grab = null; } }
    /// <summary>Did Stage Manager minimize this window?</summary>
    /// <summary>Apps that want attention, for the red badge. Here, because docks are made again.</summary>
    internal HashSet<string> Alerts { get; } = new();
    private Waits? _waits;
    /// <summary>The windows that the user wants to be told about when they are done; made with the first.</summary>
    internal Waits Waits { get { if (_waits == null) { _waits = new Waits(this); _waits.Changed += () => { Island.Told(); _docks.ForEach(d => d.UpdateMarks()); Awake.Look(this); }; } return _waits; } }
    internal bool Awaits(IntPtr h) => _waits?.Has(h) == true; internal bool AwaitsApp(string app, IntPtr one) => _waits?.For(app, one) == true; internal bool AwaitsAny => _waits?.Any == true; internal IEnumerable<Signals.Item> Awaited => _waits?.Items ?? Enumerable.Empty<Signals.Item>();
    /// <summary>What a window tells the taskbar about its progress: 0 nothing, 1 busy, 2 at work, 4 an error, 8 paused.</summary>
    internal int Progress(IntPtr h) => _badges?.State(h) ?? 0;
    internal void Worked(IntPtr h, int state) => _waits?.Got(h, state);
    /// <summary>An app has something for the user: its icon jumps once and gets the red dot.</summary>
    internal void Call(Win w) => _docks.ForEach(d => d.Bounce(w));
    internal bool PutAside(IntPtr h) => _stages.Any(s => s.PutAside.Contains(h));
    private Shift? _shift; private SideBySide? _beside; private Along? _along; private DropDown? _drop;
    internal Shift Shift => _shift ??= new(this); internal SideBySide SideBySide => _beside ??= new(this); internal Along Along => _along ??= new(this); internal DropDown? Drop => _drop;
    /// <summary>Is this the window of the drop-down app?</summary>
    internal bool Dropped(IntPtr h) => _drop?.Has(h) == true;
    /// <summary>The drop-down app was chosen, changed or turned off: the window of another one gets its own place back.</summary>
    internal void Dropping() { if (Posing) return; bool on = DropDown.Wanted(Settings); if (_drop != null && (!on || _drop.Id != Settings.DropApp)) { _drop.Dispose(); _drop = null; } if (on) _drop ??= new DropDown(this); }
    /// <summary>Waits until no window is flying to or from a strip.</summary>
    internal async System.Threading.Tasks.Task StagesIdle() { for (int i = 0; i < 40 && _stages.Any(s => !s.Idle); i++) await System.Threading.Tasks.Task.Delay(30); }
    /// <summary>A window goes to another screen: only the strip there may count it as put aside.</summary>
    /// <param name="opens">It is minimized now and will be open there.</param>
    internal void HandOver(IntPtr h, IntPtr screen, bool put, bool opens) { foreach (var s in _stages) { s.Count(h, put && s.Monitor == screen); if (opens && s.Monitor == screen) s.Expect(h); } _spots.Remove(h); }
    /// <summary>Gives a minimized window a place, perhaps on another screen, without opening it, or opens it there.</summary>
    internal void PlaceSmall(IntPtr h, Native.RECT to, Native.MonitorInfo mon, int show, bool max)
    {
        _spots.Remove(h); bool other = Native.MonitorFromWindow(h, 2) != mon.Handle; var p = Native.PlaceAs(h, to, mon, show, max); if (show != 7 || !other || Dropped(h)) return;
        _aims[h] = mon.Handle; if (!max) _fit[h] = p.Normal; // for when it opens
    }
    /// <summary>Windows went to other places or screens all at once, which Windows reports only for the one in use.</summary>
    internal void Settled()
    {
        _stands = (Tracker.Foreground, Native.MonitorFromWindow(Tracker.Foreground, 2)); Homes(); Remember(); _bars.ForEach(b => b.Fit()); FitIsland(); Carry(); if (DocksApart) _docks.ForEach(d => d.OnWindowsChanged()); else _docks.ForEach(d => d.Evaluate()); UpdateStages(); _stages.ForEach(s => s.Reveal()); Stay.Fit();
    }
    internal IntPtr ScreenOf(IntPtr h) => _shift?.Target(h) ?? _drop?.Target(h) ?? (_aims.Count > 0 && _aims.TryGetValue(h, out var aim) ? aim : null as IntPtr?) ?? _arrivals?.Target(h) ?? _back?.Target(h) ?? _places?.ScreenOf(h) ?? Native.MonitorFromWindow(h, 2);
    private Arrivals? _arrivals;
    /// <summary>The user starts an app: notes on which screen its window should open, if they want that (Settings.OpenOn). Without a screen that was clicked, as with a key, it is the one in use.</summary>
    internal void Starting(AppEntry a, IntPtr clicked = default)
    {
        if (Settings.OpenOn.Length == 0 || !a.IsProgram || Posing || Native.Monitors().Count < 2) return;
        (_arrivals ??= new Arrivals(this)).Expect(a.Id, Settings.OpenOn == "click" && clicked != IntPtr.Zero ? clicked : InUse().Handle);
    }
    /// <summary>The screen with the window in use, or with the pointer if there is none.</summary>
    internal Native.MonitorInfo InUse()
    {
        var h = Tracker.Foreground; if (Tracker.ActiveApp == null || !Native.IsWindow(h) || Native.IsIconic(h)) return Pointed();
        var at = Native.MonitorFromWindow(h, 2); return Native.Monitors().Find(m => m.Handle == at) ?? Pointed();
    }
    private void Opening(Win w)
    {
        if (_drop?.Opened(w) == true) return;
        var rule = Posing ? null : Arrivals.Rule(Settings.AppRules, w, Tracker.Windows, Places.Sizable); if (rule != null) _arrivals ??= new Arrivals(this);
        IntPtr? on = rule?.Screen.Length > 0 && Monitors.All.Find(d => d.Key == rule.Screen) is { } display ? Native.Monitors().Find(m => m.Device == display.Device)?.Handle : null; string place = rule?.Place ?? ""; // a screen that isn't connected doesn't count
        if (_places?.Opened(w, place.Length > 0 ? IntPtr.Zero : on ?? _arrivals?.Wish(w.App.Id)) == true) { if (Places.Sizable(w.Handle)) _arrivals?.Forget(w.App.Id); } else _arrivals?.Opened(w, on, place); // its old place, if no rule names one and it is on the screen the user wants
        if (rule?.Top == true && !OnTop.Is(w.Handle)) _ = OnTop.Set(this, w.Handle, true);
        if (!Settings.Stage || !Settings.StageBeside && (_guest != w.App.Id || Environment.TickCount64 > _guestUntil)) return;
        _stages.Find(s => s.Monitor == ScreenOf(w.Handle))?.Join(w);
    }
    /// <summary>What a click on an open app's icon does, and its shortcut key: brings it to the front, then steps through its windows, or minimizes the only one.</summary>
    /// <param name="only">The windows that the icon stands for, if not all of the app.</param>
    public void Use(AppEntry a, List<Win>? only = null)
    {
        var wins = only ?? Tracker.Windows.Where(w => w.App == a).ToList(); if (wins.Count == 0) { if (Tracker.Lost.Find(w => w.App == a) is { } lost) Frozen.Look(this, lost); else { Starting(a); a.Launch(); } return; }
        if (Tracker.Asking.Count > 0 && wins.Find(w => Tracker.Asking.Contains(w.Handle)) is { } waits) { Restore(waits); return; } // the dialog that waits comes first
        if (wins.Count == 1 && wins[0].Handle == Native.GetForegroundWindow() && !wins[0].Minimized) { Going(wins[0].Handle); wins[0].Minimize(); } else Step(a, 1, wins);
    }
    /// <summary>Brings an app to the front, or its next or previous window if it is there already.</summary>
    public void Step(AppEntry a, int by, List<Win>? only = null)
    {
        var wins = only ?? Tracker.Windows.Where(w => w.App == a).ToList(); if (wins.Count == 0) return; int front = wins.FindIndex(w => w.Handle == Native.GetForegroundWindow() && !w.Minimized); // Windows may count a minimized window as the one in use
        if (front < 0) Restore(wins.FirstOrDefault(w => !w.Minimized) ?? wins[0]); else if (wins.Count > 1) Restore(wins[(front + by + wins.Count) % wins.Count]);
    }
    /// <summary>The external monitor with the window in use, if Pier may change its brightness. Null means the laptop's own screen.</summary>
    internal Display? MonitorInUse()
    {
        if (!Settings.MonitorBrightness) return null; var at = Native.MonitorFromWindow(Tracker.Foreground, 2);
        return Native.Monitors().Find(m => m.Handle == at) is { } mon ? Monitors.External.FirstOrDefault(d => d.Device == mon.Device) : null;
    }
    internal static void NoAnswer(Display d) => Osd.Message("\uE706", L.T("{0}: the brightness can't be changed", d.Name.Length > 0 ? d.Name : L.T("External monitor")), null);
    private long _calmUntil;
    /// <summary>Brings a window up while something is being dragged. Windows may refuse to make it the active one then; it is lifted above the others instead.</summary>
    internal async void Lift(Win w)
    {
        if (w.Handle == Native.GetForegroundWindow()) return; _calmUntil = Environment.TickCount64 + 1500; // a refusal makes the app's icon ask for attention
        w.Activate(); await System.Threading.Tasks.Task.Delay(150); if (Native.GetForegroundWindow() == w.Handle || OnTop.Is(w.Handle)) return;
        const uint Flags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4000;
        Native.SetWindowPos(w.Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Flags); Native.SetWindowPos(w.Handle, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Flags);
    }
    /// <summary>A window that is kept on top would cover the dock and the top bar once it is used: they go above it again.</summary>
    internal void AboveOnTop()
    {
        if (!OnTop.Has(Settings, Native.GetForegroundWindow())) return;
        LiftCorners(); foreach (var w in _docks.Cast<Window>().Concat(_bars)) if (w.IsVisible) Native.SetWindowPos(Ui.Handle(w), Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
    }
    private long _overAt; private int _overs;
    /// <summary>The window in use may have put itself above all others just now, so the island goes above it again. If that window insists, it wins until it is quiet for two seconds: two programs mustn't take turns for ever.</summary>
    internal void IslandOver()
    {
        if (_island == null || !OnTop.Is(Native.GetForegroundWindow())) return; long now = Environment.TickCount64; _overs = now - _overAt < 2000 ? _overs + 1 : 0; _overAt = now; if (_overs < 5) { LiftCorners(); _island.Raise(); }
    }
    /// <summary>Runs something that minimizes many windows at once, without animating each one.</summary>
    public void Quietly(Action a) { _quietUntil = Environment.TickCount64 + 800; a(); }
    /// <summary>For Stage Manager, which draws its own movement: no Windows animation on top of it.</summary>
    public void Hush(int ms = 400) => Genie.Hush(Settings, ms);
    /// <summary>The same just before a window in front is minimized: Windows' animation would freeze the screen for a moment, or show the window twice.</summary>
    public void Close(IEnumerable<Win> wins) { var all = wins.ToList(); if (Settings.Stage && all.Any(w => !w.Minimized && Native.Class(w.Handle) == MinimizePress.Chromium)) Genie.Hush(Settings, 1200); all.ForEach(w => w.Close()); }
    public void Going(IntPtr h) { if (_stages.Any(s => s.Flies(h))) Genie.Hush(Settings, 1200); }
    // Chrome and apps built on it (VS Code, Edge) often clear their window before Windows has faded it out, which leaves an empty dark frame. Closing them is therefore without the fade.
    private MinimizePress? _press;
    /// <summary>Minimizes the window in use. Unlike Windows' own keys this is known beforehand, so the flight to the strip is always clean.</summary>
    public void MinimizeActive() { var h = Native.GetForegroundWindow(); if (Tracker.Windows.FirstOrDefault(w => w.Handle == h) is { Minimized: false } w) { Going(h); w.Minimize(); } }
    public void StageSwitch(bool byKey) { var at = Native.MonitorFromWindow(Tracker.Foreground, 2); if (StageOn(at) is { } stage) Switcher.Open(this, stage, byKey); else WindowSwitcher.Open(this, byKey, "stageswitch"); }
    /// <param name="here">Only those on one screen: the one in use, or, without the keyboard, the one with the pointer.</param>
    public void SwitchWindows(bool byKey, bool here = false) => WindowSwitcher.Open(this, byKey, here ? "switchhere" : "switch", !here ? IntPtr.Zero : byKey ? Native.MonitorFromWindow(Tracker.Foreground, 2) : Pointed().Handle);
    /// <summary>The overview: of all windows, of those on one screen, or of the app in use. Again closes it.</summary>
    internal void ShowWindows(string action, bool byKey)
    {
        var at = byKey ? InUse() : Pointed(); Overview.Toggle(this, action, at, action == "tasksapp" ? Tracker.Windows.Where(w => w.App == Tracker.ActiveApp).ToList() : null, action == "taskshere" ? at.Handle : IntPtr.Zero);
    }
    /// <summary>The screen with the pointer.</summary>
    internal Native.MonitorInfo Pointed() { var all = Native.Monitors(); return Native.GetCursorPos(out var p) && all.Find(m => p.X >= m.Bounds.Left && p.X < m.Bounds.Right && p.Y >= m.Bounds.Top && p.Y < m.Bounds.Bottom) is { } at ? at : all.Find(m => m.Primary) ?? all[0]; }
    internal StageManager? StageOn(IntPtr monitor) => _stages.Find(s => s.Monitor == monitor);
    /// <summary>Stage Manager on the screen in use, or the only one there is.</summary>
    internal StageManager? StageHere() => StageOn(InUse().Handle) ?? (_stages.Count == 1 ? _stages[0] : null);
    public FocusTimer Focus { get; private set; } = null!;
    public void ScreenOff() => Native.PostMessageW(_listener!.Handle, 0x112, new IntPtr(0xF170), new IntPtr(2));
    public void StageNext() => _stages.FirstOrDefault(s => s.Monitor == Native.MonitorFromWindow(Tracker.Foreground, 2))?.Next();
    /// <summary>Is the window being worked in maximized on this screen, or placed so that it fills a part of it?</summary>
    internal bool Fills(IntPtr monitor) => Tracker.MaximizedOn(monitor) || Tracker.ActiveApp != null && Native.MonitorFromWindow(Tracker.Foreground, 2) == monitor && !Native.IsIconic(Tracker.Foreground) && Placed(Tracker.Foreground);
    private bool Placed(IntPtr h) => Native.Arranged(h) || Snap.Holds(h);
    private readonly Dictionary<IntPtr, Native.RECT> _spots = new(); // where snapped windows stand; for a minimized one Windows only tells its size from before
    private void Remember()
    {
        foreach (var gone in _spots.Keys.Where(k => !Native.IsWindow(k)).ToList()) _spots.Remove(gone);
        foreach (var w in Tracker.Windows) if (!w.Minimized) { if (Placed(w.Handle) && Native.GetWindowRect(w.Handle, out var r) && r.Left > -30000) _spots[w.Handle] = r; else _spots.Remove(w.Handle); }
    }
    /// <summary>Where a window is, or will be when it comes back.</summary>
    internal Native.RECT Place(IntPtr h) => Native.IsIconic(h) && _spots.TryGetValue(h, out var r) ? r : Native.RestoredRect(h);
    /// <summary>
    /// Windows that Stage Manager had put aside on other workspaces when it was turned off. They come back once the user is there: Windows
    /// often minimizes them again on arrival if they were restored from afar.
    /// </summary>
    private readonly HashSet<IntPtr> _later = new();
    private void BringLater()
    {
        _later.RemoveWhere(h => !Native.IsWindow(h)); var here = Tracker.Windows.Select(w => w.Handle).Where(_later.Contains).ToList();
        foreach (var h in here) { _later.Remove(h); if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 4); }
    }
    /// <summary>Windows also makes the desktop active on the way to another workspace. A moment later it is known which of the two it was.</summary>
    private async void DesktopClicked()
    {
        if (Tracker.Switching) return; await System.Threading.Tasks.Task.Delay(120);
        if (!Tracker.Switching && Native.Class(Native.GetForegroundWindow()) is "Progman" or "WorkerW" && Native.GetCursorPos(out var p)) _stages.Find(s => s.Holds(p))?.Clear(); // only the screen that was clicked
    }
    public void UpdateStages() => _stages.ForEach(s => s.Update());
    private readonly HashSet<IntPtr> _lost = new(), _moved = new(); private readonly Dictionary<IntPtr, (string Screen, Native.RECT Place)> _homes = new(); private int _count;
    /// <summary>Notes where minimized windows on the other screens belong, because once a screen has gone, Windows gives them places that no longer exist.</summary>
    private void Homes()
    {
        if (_count < 2 && _homes.Count == 0) return; var mons = Native.Monitors(); if (mons.Count != _count) return; // a screen is just coming or going
        foreach (var h in _homes.Keys.Where(h => !Native.IsWindow(h)).ToList()) { _homes.Remove(h); _moved.Remove(h); }
        foreach (var w in Tracker.Windows)
        {
            bool known = _homes.TryGetValue(w.Handle, out var home); if (known && (_moved.Contains(w.Handle) || mons.All(m => m.Device != home.Screen))) continue; // its screen is away, or it is about to go home
            if (w.Minimized && mons.Find(m => m.Handle == Native.MonitorFromWindow(w.Handle, 2)) is { Primary: false } on) _homes[w.Handle] = (on.Device, Native.Placement(w.Handle).Normal); else if (known) _homes.Remove(w.Handle);
        }
    }
    /// <summary>The screen is back: windows that Pier had to move meanwhile go home, and those at the side stay there. Windows returns the others itself.</summary>
    private async void Home()
    {
        var mons = Native.Monitors(); var back = _moved.Where(h => Native.IsWindow(h) && _homes.TryGetValue(h, out var home) && mons.Any(m => m.Device == home.Screen)).ToList(); if (back.Count == 0) return; var to = back.ToDictionary(h => h, h => _homes[h].Place); // one may be closed while the others are on their way
        for (int pass = 0; pass < 2; pass++) // a screen with another scale makes Windows resize it once in between
        {
            foreach (var h in back) { var p = Native.Placement(h); p.ShowCmd = Native.IsIconic(h) ? 7 : p.ShowCmd == 3 ? 3 : 4; p.Flags |= 4; /* a hung app can't hold Pier up */ p.Normal = to[h]; Native.SetWindowPlacement(h, ref p); }
            await System.Threading.Tasks.Task.Delay(150);
        }
        foreach (var h in back) if (Native.IsIconic(h)) _fit[h] = to[h]; _moved.ExceptWith(back); UpdateStages();
    }
    private readonly Dictionary<IntPtr, Native.RECT> _fit = new();
    /// <summary>Minimized windows that Pier took to another screen, and that screen. Some programs remember themselves where they were and open there again: until this is put right, they count as being on the new screen.</summary>
    private readonly Dictionary<IntPtr, IntPtr> _aims = new();
    /// <summary>A window that went home minimized from a screen with another scale is resized by Windows once more when it opens, to half or double: then it gets its own size back.</summary>
    private async void Fit()
    {
        foreach (var h in _aims.Keys.Where(h => !Native.IsWindow(h) || !Native.IsIconic(h) && !_fit.ContainsKey(h)).ToList()) _aims.Remove(h);
        foreach (var (h, to) in _fit.ToList())
        {
            if (Native.IsWindow(h) && Native.IsIconic(h)) continue; _fit.Remove(h); if (_lost.Contains(h)) { _aims.Remove(h); continue; }
            for (int pass = 0; pass < 2; pass++) // a screen with another scale makes Windows resize it once in between
            {
                await System.Threading.Tasks.Task.Delay(120); if (!Native.IsWindow(h) || Native.IsIconic(h)) break; // that happens a moment after it has opened
                var p = Native.Placement(h); bool back = _aims.TryGetValue(h, out var aim) && Native.MonitorFromWindow(h, 2) != aim; if (p.ShowCmd != 1 || p.Normal.Equals(to) || !back && (p.Normal.Left != to.Left || p.Normal.Top != to.Top)) break; // moved or maximized since: its size is the user's
                p.ShowCmd = 4; p.Flags |= 4; p.Normal = to; Native.SetWindowPlacement(h, ref p);
            }
            if (_aims.Remove(h)) { await System.Threading.Tasks.Task.Delay(60); UpdateStages(); }
        }
    }
    /// <summary>A screen went away: Windows moves the open windows to another one, but a minimized window would open where that screen was, out of sight.</summary>
    private void Lost()
    {
        int n = Native.Monitors().Count; if (n != _count) _aims.Clear(); if (n < _count) _lost.UnionWith(Tracker.Windows.Where(w => w.Minimized).Select(w => w.Handle)); else if (n > _count) _lost.Clear(); _count = n; // once the screen is back, Windows puts them there again
    }
    private void InSight()
    {
        foreach (var w in Tracker.Windows)
        {
            if (w.Minimized || !(_lost.Contains(w.Handle) || w.Handle == Tracker.Foreground && Native.MonitorFromWindow(w.Handle, 0) == IntPtr.Zero)) continue;
            var f = Snapper.Frame(w.Handle); if (f.Left < -30000 || Native.IsIconic(w.Handle)) { Look(); continue; } _lost.Remove(w.Handle); // just coming back: for a moment it still has the place and the size of a minimized one
            if (Native.Monitors().Find(m => m.Handle == Native.MonitorFromWindow(w.Handle, 2)) is not { Work: var a }) continue;
            if (_homes.ContainsKey(w.Handle)) _moved.Add(w.Handle); int wide = Math.Min(f.Width, a.Width), high = Math.Min(f.Height, a.Height), l = Math.Clamp(f.Left, a.Left, a.Right - wide), t = Math.Clamp(f.Top, a.Top, a.Bottom - high);
            if (l != f.Left || t != f.Top || wide != f.Width || high != f.Height) _ = Snap.Put(w.Handle, new Native.RECT { Left = l, Top = t, Right = l + wide, Bottom = t + high }, true);
        }
    }
    private int _looks; private bool _looking;
    private async void Look() { if (_looking || _looks >= 20) return; _looking = true; _looks++; await System.Threading.Tasks.Task.Delay(100); _looking = false; InSight(); if (!_looking) _looks = 0; }
    private (IntPtr Window, IntPtr Monitor) _stands;
    /// <summary>The window in use was taken to another screen, which isn't a change of the active app: both screens look again, once it has come to rest.</summary>
    private async void OtherScreen()
    {
        if (_shift?.Busy == true) return; // it tells when it is done
        var h = Tracker.Foreground; var now = (h, Native.MonitorFromWindow(h, 2)); if (_stages.Count == 0 || _count < 2 || now == _stands) return;
        bool moved = _stands.Window == h; if (moved && StageOn(_stands.Monitor) == null) Tracker.Kept.Remove(h); /* it stood with nobody there */ _stands = now; if (!moved) return;
        for (int i = 0; i < 40; i++) { Native.GetWindowRect(h, out var was); await System.Threading.Tasks.Task.Delay(250); if (!Native.GetWindowRect(h, out var r) || r.Equals(was)) break; }
        UpdateStages();
    }
    /// <summary>Gives the dock the keyboard, or takes it back: the one on the screen in use, or another if there is none or a full-screen app covers it.</summary>
    internal void DockKeys()
    {
        var at = InUse().Handle; (_docks.Find(d => d.HasKeys) ?? _docks.Where(d => !Tracker.FilledOn(d.Monitor)).OrderByDescending(d => d.Monitor == at).FirstOrDefault())?.TakeKeys();
    }
    public void ToggleDock() => _docks.ForEach(d => d.ToggleByUser());
    public void RebuildDocks() => _docks.ForEach(d => d.Rebuild());
    public void ResetDocks() => _docks.ForEach(d => d.Reset());
    public void Replace(Settings s, string? profile = null) { bool open = profile != null && _settingsWindow != null; if (open) _settingsWindow!.Close(); s.Profile = profile ?? Settings.Profile; s.ProfileScreens = Settings.ProfileScreens; s.SavedDocking = Settings.SavedDocking; s.SavedTaskbarState = Settings.SavedTaskbarState; s.SavedMinAnimate = Settings.SavedMinAnimate; s.SavedWallpaper = Settings.SavedWallpaper; s.SavedLight = Settings.SavedLight; s.SavedTheme = Settings.SavedTheme; s.ThemeSet = Settings.ThemeSet; s.ThemeAt = Settings.ThemeAt; s.SavedOnTop = Settings.SavedOnTop; s.SavedAside = Settings.SavedAside; s.SavedDrop = Settings.SavedDrop; s.SavedBanners = Settings.SavedBanners; s.WallColour = Settings.WallColour; s.Rename(Catalog.Current); Settings = s; if (profile != null) _past?.Clear(); ApplySettings(); if (open) { ShowSettings(); _settingsWindow!.Open("Profiles"); } }
    private bool _raising;
    /// <summary>Puts the rounded and the hot corners back on top. A window that was clicked or placed since then would cover them.</summary>
    private void CornersOnTop()
    {
        if (_raising || _extras.Count == 0) return; _raising = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _raising = false; LiftCorners(); });
    }
    /// <summary>The same at once. Whatever goes to the front stays just below the corners (KeepUnderCorners), or below the calm screen while that is there, so when a window on top covers them, they must go first.</summary>
    private void LiftCorners() { foreach (var x in _extras) if (Ui.Live(x) is var h && h != IntPtr.Zero) Native.SetWindowPos(h, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE); }
    private static readonly int[] Again = { 150, 350, 1000, 2500, 6000 }; private DispatcherTimer? _again; private int _step;
    /// <summary>Looks again a few times. Opening Start lifts the taskbar above everything, and it comes down later, in front of the corners, without an event.</summary>
    private void CornersAgain()
    {
        if (_extras.Count == 0) return;
        if (_again == null) { _again = new DispatcherTimer(DispatcherPriority.Background); _again.Tick += (_, _) => { CornersOnTop(); if (++_step < Again.Length) _again.Interval = TimeSpan.FromMilliseconds(Again[_step]); else _again.Stop(); }; }
        _again.Stop(); _step = 0; _again.Interval = TimeSpan.FromMilliseconds(Again[0]); _again.Start();
    }
    /// <summary>Windows' events leave out Pier's own windows, so the bar and the dock tell when they moved up.</summary>
    private void KeepUnderCorners(Window w) => System.Windows.Interop.HwndSource.FromHwnd(Ui.Handle(w))?.AddHook((IntPtr h, int m, IntPtr p, IntPtr l, ref bool _) =>
    {
        if (m == 0x46 && (Calm?.Lowest ?? _extras.FirstOrDefault()) is { } low && (System.Runtime.InteropServices.Marshal.ReadInt32(l, 32) & 4) == 0 && Ui.Live(w is TopBarWindow bar && _island is { Ready: true } island && island.Monitor == bar.Monitor ? island : low) is var top && top != IntPtr.Zero /* on quitting, WPF closes the windows one after another, and the corners of the first screen before the bar of the second */) System.Runtime.InteropServices.Marshal.WriteIntPtr(l, 8, top); // about to move up: only as far as just below the lowest corner, so that they never blink. The bar stays below its island too: an order given here is taken as it is, even if it puts a window in front of one it owns
        if (m == 0x47 && (System.Runtime.InteropServices.Marshal.ReadInt32(l, 32) & 4) == 0) CornersOnTop(); // position changed, stacking order included
        return IntPtr.Zero;
    });

    public void ShowWelcome() { var w = new WelcomeWindow(this); w.Show(); w.Activate(); }

    /// <summary>Steps aside for a full-screen app, on that app's monitor only, for as long as it fills it: also while another screen is in use.</summary>
    public void Recheck() { Tracker.UpdateForeground(); Visibility(); }
    /// <summary>The screen in use, if a full-screen app fills it, or zero.</summary>
    internal IntPtr FullscreenOn => Tracker.Fullscreen ? Native.MonitorFromWindow(Tracker.Foreground, 2) : IntPtr.Zero;
    /// <summary>
    /// The screen for a small pop-up: the one in use, also under a full-screen app. The volume belongs to what is heard, so it goes to a full-screen app that is
    /// playing on another screen: whoever watches a video there looks at it, although the last click was somewhere else.
    /// </summary>
    internal Native.MonitorInfo PopupOn(bool sound)
    {
        var all = Native.Monitors(); if (Posing || all.Count < 2) return all.Find(m => m.Primary) ?? all[0];
        var at = FullscreenOn; if (at == IntPtr.Zero && sound) foreach (var (screen, h) in Tracker.FilledBy) if (Tracker.Windows.Find(w => w.Handle == h) is { } w && Status.Plays(w.App)) { at = screen; break; }
        return all.Find(m => m.Handle == at) ?? InUse();
    }
    internal IntPtr IslandOn => _island?.Monitor ?? IntPtr.Zero;
    private void Visibility()
    {
        if (_docks.Concat<Window>(_bars).Concat(_extras).Any(w => Ui.Live(w) == IntPtr.Zero)) return; // quitting: WPF closes the windows one after another, and a closed one can't be shown
        bool Free(IntPtr monitor) => !Tracker.FilledOn(monitor);
        foreach (var d in _docks) d.SetVisible(Free(d.Monitor)); foreach (var b in _bars) b.SetVisible(Free(b.Monitor)); _island?.SetVisible(Free(_island.Monitor) || Island.Holds); Share(); MakeRoom();
        foreach (var s in _stages) s.Show(Free(s.Monitor));
        foreach (var x in _extras) { bool on = Free((IntPtr)x.Tag); if (on != x.IsVisible) if (on) x.Show(); else x.Hide(); }
    }

    /// <summary>Applies settings shortly after the last change, so dragging a slider rebuilds once.</summary>
    public void ApplySettings()
    {
        if (_apply == null) { _apply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; _apply.Tick += (_, _) => { _apply.Stop(); Settings.Save(); Moving(true); Well.Theme(); Theme.Apply(Settings); Status.Configure(Settings); L.Load(Settings.Language); PowerMode.Apply(Settings, true); DayWallpaper.Update(Settings); Notices(); Dropping(); Remembering(); Returning(); Leaving(); Reopening(); Clipping(); Hinting(); Offering(); Grabbing(); Guarding(); Colouring(); Pinned.Apply(); Build(); Focus.Apply(); }; }
        _apply.Stop(); _apply.Start();
    }

    /// <summary>Only the order of the symbols in the top bar has changed: the bars move them, and nothing is built again.</summary>
    internal void ArrangeBars() { Settings.Save(); foreach (var b in _bars) b.Arrange(); }
    internal bool BarShows(string key) => _bars.Count == 0 || _bars[0].Shows(key);
    public void SetPins(List<string> pins) { Settings.Pins = pins; Settings.Save(); foreach (var d in _docks) d.Rebuild(); }
    public void TogglePin(string id) { var p = Settings.Pins.ToList(); if (!p.Remove(id)) p.Add(id); SetPins(p); }

    /// <param name="whole">The full screen, whichever form the user chose.</param>
    internal async void ToggleLaunchpad(Native.MonitorInfo m, bool whole = false)
    {
        if (_launchpad is { Leaving: false }) { _launchpad.Finish(); return; }
        if (!Settings.Launchpad) { Osd.Message("\uF0E2", L.T("Launchpad is off. Click to turn it on."), () => { Settings.Launchpad = true; ApplySettings(); }); return; } // a shortcut key or a hot corner still asked for it
        Preview.Dismiss();
        bool small = Settings.LaunchpadSmall && !whole; if (!small && !Motion.Simple) DrawWithCard(true); Window w = small ? new SmallLaunchpad(this, m) : new LaunchpadWindow(this, m); _launchpad = (ILaunchpad)w;
        w.Closed += (_, _) => { if (_launchpad == w) { _launchpad = null; DrawWithCard(false); } Trim(); }; // another may have been opened while this one was leaving
        w.Show();
        var before = Catalog.Apps; await Catalog.UpdateAsync(); // pick up newly installed apps
        if (!before.SequenceEqual(Catalog.Apps)) { (_launchpad as LaunchpadWindow)?.Renew(); if (Settings.Rename(Catalog.Current)) Settings.Save(); Well.Renamed(); Tracker.Reset(); _docks.ForEach(d => d.Rebuild()); }
    }

    private Past? _past;
    /// <summary>The changes made in Settings, to take them back.</summary>
    internal Past Past => _past ??= new Past(() => Settings, () => Well.Rules);
    internal void OpenSettings(string page) => _settingsWindow?.Open(page);
    public void ShowSettings()
    {
        if (_settingsWindow == null) { _settingsWindow = new SettingsWindow(this); _settingsWindow.Closed += (_, _) => { _settingsWindow = null; Trim(); }; _settingsWindow.Show(); }
        _settingsWindow.Activate();
    }

    private void OnDisplay(object? s, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        _back?.Hold(); Lost(); Build(); Stay.Renew(); Pinned.Screens(); Focus.Rebuild(); if (_screens == null) { _screens = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; _screens.Tick += (_, _) => { _screens.Stop(); Home(); int n = Native.Monitors().Count; Profiles.Follow(this, n); _back?.Rest(Scenes.Follow(this, n)); }; } // docking a laptop sends several of these
        _screens.Stop(); _screens.Start();
    });
    // ---- the colour of the wallpaper (Looks.cs) -----------------------------------------------------------------
    private News.Watch? _wall;
    /// <summary>While the highlight colour is that of the wallpaper, Windows says when there is another one. Nothing is asked at intervals.</summary>
    private void Colouring()
    {
        bool want = Settings.Accent == Looks.Wall && !Posing; if (want == (_wall != null)) { if (want) Looks.Look(this); return; }
        _wall?.Dispose(); _wall = null; if (!want) return; _wall = new News.Watch(() => Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"), Dispatcher, () => Looks.Look(this)); Looks.Look(this);
    }
    /// <summary>Another colour: what is on the screen takes it from the resources; the island keeps its own.</summary>
    internal void Recolour() { Theme.Apply(Settings); if (Settings.Look == Looks.Soft) { _island?.Paint(); _docks.ForEach(d => d.Reset()); _stages.ForEach(s => s.Recolour()); } }
    private volatile bool _asked;
    /// <summary>The theme or accent colour may have changed. Windows sends this for many other settings too, and often several times at once.</summary>
    private void OnPreference(object s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || Settings.Appearance != "system" || _asked) return;
        _asked = true; Dispatcher.BeginInvoke(() => { _asked = false; bool was = Theme.Dark; Theme.Apply(Settings); if (was != Theme.Dark) _docks.ForEach(d => d.Reset()); });
    }

    /// <summary>On a crash: put the taskbar back first, then leave a local note. Nothing is sent anywhere.</summary>
    private void Fail(Exception? x)
    {
        foreach (var step in new Action[] // each on its own: if one fails, the others still count
        {
            () => Taskbar.Restore(Settings), () => { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(Path.Combine(Settings.Dir, "crash.txt"), $"{DateTime.Now}\n{x}"); },
            Badges.Restore, Pier.DeskIcons.Restore, () => Banners.Restore(Settings), () => Genie.TakeOver(Settings, false), () => Snapper.TakeOver(Settings, false), () => Evening.TakeOver(Settings, false, false), () => Daylight.Restore(Settings), () => DropDown.Restore(Settings), () => OnTop.Restore(Settings), Unguard
        })
            try { step(); } catch (Exception) { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplay; SystemEvents.UserPreferenceChanged -= OnPreference;
        _grab?.Dispose(); Pinned?.Dispose(); _back?.Dispose(); _where?.Dispose(); Closed?.Dispose(); DeskIcons?.Dispose(); Calm?.Dispose(); Still?.Dispose(); _shots?.Dispose(); FileJobs.Leave(); _drop?.Dispose(); Stay?.Dispose(); Pairs?.Dispose(); _places?.Dispose(); /* before the windows at the side come back */ Offers?.Dispose(); Clips?.Dispose(); if (!Posing) Shelf.Sweep(); Hints?.Dispose(); _bluetooth?.Dispose(); _charge?.Dispose(); _stages.ForEach(s => s.BringBack(_later)); CloseAll(); _press?.Dispose(); Snap?.Dispose(); Genie.TakeOver(Settings, false); Snapper.TakeOver(Settings, false);
        _badges?.Leave(); Tray?.Dispose(); Tray = null; Spaces?.Dispose(); OnTop.Restore(Settings); Monitors.Leave(); _waits?.Dispose(); Awake.Dispose(); Well?.Dispose(); Island?.Dispose(); Focus?.Dispose(); Preview?.Close(); Tracker?.Dispose(); Status?.Dispose(); _listener?.Dispose();
        Taskbar.Restore(Settings); if (_later.Count > 0) BringAll(); Unguard();
        base.OnExit(e);
    }

    /// <summary>
    /// Pier ends while windows are still at the side on other workspaces. They are written down, because Windows may minimize them again if Pier
    /// starts once more before the user goes there. On an empty workspace they stay minimized: Windows could make one of them active and go to its workspace.
    /// </summary>
    private void BringAll()
    {
        Settings.SavedAside = _later.Where(Native.IsWindow).Select(OnTop.Key).ToList(); Settings.Save();
        Thread.Sleep(300); var front = Native.GetForegroundWindow(); if (Tracker.Windows.All(w => w.Handle != front)) return; // Windows has given the bar's room back by now
        foreach (var h in _later) if (Native.IsWindow(h) && Native.IsIconic(h)) Native.ShowWindowAsync(h, 4);
    }

    private async System.Threading.Tasks.Task Bench(string file)
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        double start = (DateTime.Now - p.StartTime).TotalMilliseconds;
        await System.Threading.Tasks.Task.Delay(3000); p.Refresh(); long ws = p.WorkingSet64, priv = p.PrivateMemorySize64;
        var c0 = p.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew(); int frames = 0; double last = 0;
        void Tick() { frames++; double at = sw.Elapsed.TotalSeconds, dt = at - last; last = at; _docks[0].Pose(0.5 + 0.45 * Math.Sin(at * 3), dt); }
        var pace = new Pacer(Tick) { Limit = Motion.Rate() }; pace.Start(); await System.Threading.Tasks.Task.Delay(8000); pace.Stop();
        p.Refresh(); double sec = sw.Elapsed.TotalSeconds;
        File.WriteAllText(file, $"{Motion.Now}: start {start:0} ms; memory: working set {ws >> 20} MB, private {priv >> 20} MB; animating: {frames / sec:0} fps, {(p.TotalProcessorTime - c0).TotalSeconds / sec * 100:0.0}% of one core\n");
        await BenchIsland(file, p);
        Shutdown();
    }

    /// <summary>Pier doing nothing, then the island at rest with a song in it, then opening and closing all the time.</summary>
    private async System.Threading.Tasks.Task BenchIsland(string file, System.Diagnostics.Process p)
    {
        async System.Threading.Tasks.Task<double> Measure(double seconds, Action? each)
        {
            p.Refresh(); var from = p.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew(); while (sw.Elapsed.TotalSeconds < seconds) { each?.Invoke(); await System.Threading.Tasks.Task.Delay(each == null ? (int)(seconds * 1000) : 600); }
            p.Refresh(); return (p.TotalProcessorTime - from).TotalSeconds / sw.Elapsed.TotalSeconds * 100;
        }
        double idle = await Measure(10, null); p.Refresh(); File.AppendAllText(file, $"idle: {idle:0.00}% of one core; private {p.PrivateMemorySize64 >> 20} MB\n"); if (_island == null) return; Island.Demo(); await System.Threading.Tasks.Task.Delay(6000); double rest = await Measure(10, null); bool open = false; long Now() { p.Refresh(); return p.PrivateMemorySize64 >> 20; } long before = Now();
        async System.Threading.Tasks.Task<string> Move(bool sparing) { _island!.Sparing = sparing; _island.Frames = 0; double cpu = await Measure(7, () => _island.Pose(open = !open, false)); return $"{cpu:0.0}% at {_island.Frames / 7.0:0} frames/s"; }
        string full = await Move(false), spare = await Move(true); if (open) _island!.Pose(false, false); long used = Now(); var clock = System.Diagnostics.Stopwatch.StartNew(); Tidy(); double pause = clock.Elapsed.TotalMilliseconds; long direct = Now(); await System.Threading.Tasks.Task.Delay(10500); long priv = Now();
        File.AppendAllText(file, $"island: resting {rest:0.00}%, opening and closing {full}, on battery {spare}; private {before} MB before, {used} after moving, {direct} after a cleanup of {pause:0} ms, {priv} later\n");
    }

    // ---- snapshots of our own windows, for checking the look without capturing the user's screen ------------

    private async System.Threading.Tasks.Task Snapshot(string dir)
    {
        Directory.CreateDirectory(dir); await System.Threading.Tasks.Task.Delay(1500);
        void Save(Window w, string name)
        {
            var c = (FrameworkElement)w.Content; w.UpdateLayout(); var dpi = VisualTreeHelper.GetDpi(w);
            var v = new DrawingVisual(); var r = new Rect(0, 0, w.ActualWidth, w.ActualHeight);
            using (var dc = v.RenderOpen()) { dc.DrawRectangle(w is DockWindow or IslandWindow or WellCard ? Brushes.SteelBlue : w.Background, null, r); dc.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, Viewbox = new Rect(-c.Margin.Left, -c.Margin.Top, r.Width, r.Height), ViewboxUnits = BrushMappingMode.Absolute }, null, r); }
            var b = new RenderTargetBitmap((int)(r.Width * dpi.DpiScaleX), (int)(r.Height * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32); b.Render(v);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(dir, name + ".png")); enc.Save(f);
        }
        Well.Demo(); await System.Threading.Tasks.Task.Delay(100); foreach (var (name, card) in Well.DemoCards()) { await System.Threading.Tasks.Task.Delay(50); Save(card, "card-" + name); }
        Save(_docks[0], "dock"); _docks[0].Pose(0.4); Save(_docks[0], "dock-hover");
        if (_bars.Count > 0) { Save(_bars[0], "bar"); if (Looks.On) { var (tiles, stop) = _bars[0].QuickTiles(null); var w = new Window { Content = tiles, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false }.Themed(Window.BackgroundProperty, "Panel"); ((FrameworkElement)tiles).Margin = new Thickness(12); w.Show(); await System.Threading.Tasks.Task.Delay(100); Save(w, "quick"); stop(); w.Close(); } }
        if (_island is { } island)
        {
            Settings.FocusDim = false; Island.Demo(); void Take(string name, bool open = false) { island.Pose(open, true); Save(island, "island-" + name); }
            Take("music"); Take("player", true); Focus.Start(25); Take("two"); Take("timer", true); Osd.Level("\uE994", 0.6); Take("volume"); Osd.Message("\uE702", L.T("{0} connected", "Headphones"), null); Take("message"); Island.Suggest(new Hints.Hint("\uE769", L.T("Pause the music?"), L.T("{0} is using the microphone", "Teams"), new[] { (L.T("Pause"), (Action)(() => { })) }, _ => { })); Take("hint"); Island.DismissHint(); Island.DemoOffer(true); Take("offer"); Island.DemoOffer(false); island.Choose(null); Take("offer-small"); island.Choose("offer"); Take("offer-open", true); island.Choose(null); Island.DemoOffer(null); island.Pose(false, true); Osd.Stay("\uEA8F", "14:00  Call the dentist about the appointment next week, and ask whether the earlier one is still free"); Take("reminder"); Island.DismissStays(); var copies = Pier.Clips.Demo(this); Island.DemoClips(copies, true); Take("copied"); Island.DemoClips(copies); island.Choose("clips"); await System.Threading.Tasks.Task.Delay(50); Take("clips"); island.Pose(true, true); await System.Threading.Tasks.Task.Delay(700); Take("clips-open", true); Island.DemoOffer(false); island.Choose("offer"); island.Pose(true, true); await System.Threading.Tasks.Task.Delay(700); Take("offer-clips", true); Island.DemoOffer(null); island.Choose(null); Island.DemoClips(null); island.Pose(false, true); Focus.Stop();
            Island.DemoMore(true); Take("begins"); Island.DismissHint(); Watch.Toggle(); await System.Threading.Tasks.Task.Delay(1300); Watch.Lap(); await System.Threading.Tasks.Task.Delay(700); Watch.Lap(); Take("many"); Island.DemoCode(); Take("code"); Island.DismissHint(); foreach (var item in new[] { "use", "watch", "job", "bell", "down", "meet", "next", "todo", "shelf", "used" }) { island.Choose(item); await System.Threading.Tasks.Task.Delay(50); Take(item); island.Pose(true, true); await System.Threading.Tasks.Task.Delay(500); Take(item + "-open", true); }
            Island.BeginPrompt("Good morning, and thank you for coming.\n\nToday I would like to show you three things: what we planned, what we learned, and what comes next.\n\nLet us begin with the plan."); Island.Reading!.At = 0.12; Take("prompter"); Island.EndPrompt(); Island.DemoMirror(true); Take("mirror"); Island.DemoMirror(true, Uri.UriSchemeHttps + "://example.com/menu/table-12"); Take("mirror-link"); Island.DemoMirror(true, "5901234123457"); Take("mirror-code"); Island.DemoMirror(false);
            Island.Offer(true); Take("drop"); Island.Offer(false); Watch.Stop(); Island.DemoMore(false); Well.Rules.FocusTimes = new Schedule { On = true, From = "00:00", To = "23:59" }; Island.Refresh(); island.Choose("calm"); Take("calm"); island.Pose(true, true); Take("calm-open", true); Well.Rules.FocusTimes.On = false; island.Choose(null);
        }
        ShowSettings(); await System.Threading.Tasks.Task.Delay(300); for (int i = 0; i < _settingsWindow!.PageCount; i++) { _settingsWindow.Open(i); await System.Threading.Tasks.Task.Delay(80); Save(_settingsWindow, "settings" + i); } _settingsWindow.PoseFind("dark", false); await System.Threading.Tasks.Task.Delay(80); Save(_settingsWindow, "settings-search"); _settingsWindow.PoseFind(L.T("Blur what is behind the dock and top bar"), true); await System.Threading.Tasks.Task.Delay(400); Save(_settingsWindow, "settings-found"); _settingsWindow.Close();
        var clip = ClipWindow.Demo(this); await System.Threading.Tasks.Task.Delay(100); Save(clip, "clipboard"); clip.Close();
        ToggleLaunchpad(Native.Monitors().First(m => m.Primary), true); var lp = _launchpad as Window; await System.Threading.Tasks.Task.Delay(900); if (lp != null) Save(lp, "launchpad");
        var box = new SmallLaunchpad(this, Native.Monitors().First(m => m.Primary)) { ShowActivated = false }; box.Show(); await System.Threading.Tasks.Task.Delay(300); Save(box, "launchpad-small"); box.Pose("set"); await System.Threading.Tasks.Task.Delay(500); Save(box, "launchpad-small-results"); box.Close();
        if (Tracker.Windows.Count > 0) { var sw = WindowSwitcher.Demo(this); await System.Threading.Tasks.Task.Delay(500); Save(sw, "switcher"); sw.Close(); var (all, close) = Overview.Demo(this); await System.Threading.Tasks.Task.Delay(500); Save(all, "overview"); close(); if (Halves.Demo(this) is { } half) { await System.Threading.Tasks.Task.Delay(500); Save(half.Window, "halves"); half.Close(); } }
        Shutdown();
    }
}
