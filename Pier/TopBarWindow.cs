using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Networking.Connectivity;

namespace Pier;

/// <summary>State shared by every top bar. Each part updates on a Windows event; the clock wakes once a minute.</summary>
public sealed partial class Status : IDisposable
{
    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background), _meterTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private readonly Meters _meters = new(); private readonly NetSpeed _net = new(); private Settings _s;
    private GlobalSystemMediaTransportControlsSessionManager? _media; private Player? _player; private readonly System.Collections.Generic.List<Player> _others = new(); // the one Windows thinks of as the current one, and those that were asked about
    private bool _disposed; private InUse? _inUse;
    public string UseGlyphs { get; private set; } = ""; public string UseText { get; private set; } = "";
    internal System.Collections.Generic.List<(string Kind, string Glyph, string Text)> Using { get; private set; } = new();
    private void ReadUse()
    {
        _shows = Shows(_s); var now = InUse.Kinds.Where(k => _shows || k.Key == "microphone").Select(k => (k.Key, k.Glyph, k.Name, Apps: InUse.Read(k.Key))).Where(k => k.Apps.Count > 0).ToList();
        Mic = string.Join(", ", now.Where(k => k.Key == "microphone").SelectMany(k => k.Apps)); if (!_shows) now.Clear(); // the suggestions need only this
        bool lamp = _s.MicLamp && _shows && Mic.Length > 0; if (lamp) { Mics ??= new Audio.Mics(a => _ui.BeginInvoke(a), Told); MicSince ??= InUse.Since("microphone") ?? DateTime.Now; } else { Mics?.Dispose(); Mics = null; MicSince = null; }
        Using = now.Select(k => (k.Key, k.Glyph, $"{L.T(k.Name)}: {string.Join(", ", k.Apps)}")).ToList(); if (lamp) now.RemoveAll(k => k.Key == "microphone"); /* it has a lamp of its own */ UseGlyphs = string.Join(" ", now.Select(k => k.Glyph)); UseText = string.Join("\n", now.Select(k => $"{L.T(k.Name)}: {string.Join(", ", k.Apps)}")); Raise();
    }
    /// <summary>The microphones, while an app uses one and the user wants the lamp (Talk.cs).</summary>
    internal Audio.Mics? Mics { get; private set; } internal bool Lamp => Mics?.Any == true; internal bool MicOff => Mics?.Off == true; internal DateTime? MicSince { get; private set; } internal void Told() => Raise();
    /// <summary>A made-up call, for pictures only.</summary>
    internal void DemoMic(bool on) { Mic = on ? "Teams" : ""; MicSince = on ? DateTime.Now.AddMinutes(-24.5) : null; }
    /// <summary>The apps using the microphone, for the suggestions.</summary>
    internal string Mic { get; private set; } = ""; private bool _shows; private static bool Shows(Settings s) => s.ShowInUse && (s.TopBar || s.Island);
    public Audio Audio { get; }
    public string MediaTitle { get; private set; } = ""; public bool Playing { get; private set; }
    /// <summary>A VPN is connected. Told from the kind of network adapter; no names are read.</summary>
    public bool Vpn { get; private set; }
    public string NetGlyph { get; private set; } = ""; public string NetText { get; private set; } = "";
    public double Cpu { get; private set; } public double Memory { get; private set; } public string Speed { get; private set; } = ""; public bool HasDisk { get; private set; }
    /// <summary>For symbols that show only when they matter: the PC has much to do, much is being transferred, there is no connection.</summary>
    public bool Busy { get; private set; } public bool Flowing { get; private set; } public bool Offline { get; private set; }
    private readonly Need _busyCpu = new(0.8, 0.6, 2, 6), _busyMemory = new(0.9, 0.85, 1, 6), _flow = new(1e6, 3e5, 1, 3); // looked at every 5 seconds
    /// <summary>The meters were read. Told apart from Changed, so that hidden meters go on with their graph without the whole bar being looked at.</summary>
    internal event Action? Metered;
    public event Action? VolumeChanged;
    public void ReadDisks() { bool d = Disks.Removable().Any(); if (d != HasDisk) { HasDisk = d; Raise(); } }
    public event Action? Changed;
    public event Action? Minute;
    public event Action? MediaChanged; // the player told something new, perhaps only the picture

    public Status(Settings s)
    {
        _s = s;
        Audio = new Audio(a => _ui.BeginInvoke(a), () => { Raise(); if (!_disposed) VolumeChanged?.Invoke(); });
        _clock.Tick += (_, _) => Retime();
        _meterTimer.Tick += (_, _) => ReadMeters();
        Arm(); Configure(s);
        NetworkInformation.NetworkStatusChanged += OnNet; ReadNet();
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPower;
        StartMedia(); ReadDisks();
    }
    public void Configure(Settings s)
    {
        _s = s; Arm(); ReadVpn(); if (Shows(s) || Hints.Listens(s)) { if (_inUse == null) { _inUse = new InUse(a => _ui.BeginInvoke(a), ReadUse); ReadUse(); } else if (_shows != Shows(s) || (Mics != null) != (s.MicLamp && _shows && Mic.Length > 0)) ReadUse(); } else { _inUse?.Dispose(); _inUse = null; Mics?.Dispose(); Mics = null; MicSince = null; UseGlyphs = UseText = Mic = ""; Using = new(); }
        if ((s.ShowMeters || s.ShowNetSpeed) && s.TopBar) { ReadMeters(); _meterTimer.Start(); }
        else _meterTimer.Stop();
        Raise();
    }
    /// <summary>How often the meters and the network speed are read.</summary>
    internal void Pace() => _meterTimer.Interval = TimeSpan.FromSeconds(Motion.Simple ? 10 : 5);
    internal void Retime() { if (_disposed) return; Arm(); Raise(); Minute?.Invoke(); }
    private void Raise() { if (!_disposed) Changed?.Invoke(); }
    private void Arm() { var n = DateTime.Now; bool seconds = _s.TopBar && _s.TimeFormat.Contains('s'); // wake every second only if seconds are shown
        _clock.Interval = TimeSpan.FromMilliseconds((seconds ? 1000 : 60_000 - n.Second * 1000) - n.Millisecond + 30); _clock.Start(); }
    private void ReadMeters()
    {
        string was = Speed; bool news = false;
        if (_s.ShowNetSpeed)
        {
            var (down, up) = _net.Read(); Speed = $"{NetSpeed.Text(up)} ↑\n{NetSpeed.Text(down)} ↓"; bool flows = _flow.Look(Math.Max(down, up)), now = !_s.BarNeeded.Contains("speed") || flows; news |= flows != Flowing || now && Speed != was; Flowing = flows; // the same speed again needs no redraw
        }
        if (_s.ShowMeters)
        {
            var (c, m) = _meters.Read(); Cpu = c / 100.0; Memory = m / 100.0; bool busy = _busyCpu.Look(Cpu) | _busyMemory.Look(Memory); news |= busy != Busy; Busy = busy; Metered?.Invoke();
        }
        if (news) Raise();
    }
    private void OnPower(object s, Microsoft.Win32.PowerModeChangedEventArgs e) => _ui.BeginInvoke(() => { Power.Sample(); Arm(); Raise(); PowerMode.Apply(_s, e.Mode == Microsoft.Win32.PowerModes.Resume); });

    // Asks Windows for the current connection. This is a local call and sends nothing.
    private void OnNet(object? s) => _ui.BeginInvoke(() => { _net.Again(); ReadNet(); ReadVpn(); Raise(); });
    private void ReadNet()
    {
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile(); Offline = p == null;
            if (p == null) (NetGlyph, NetText) = ("\uF384", "Not connected");
            else if (p.IsWlanConnectionProfile) (NetGlyph, NetText) = (p.GetSignalBars() switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" }, "Wi-Fi connected");
            else (NetGlyph, NetText) = ("\uE839", "Connected");
        }
        catch (Exception e) when (Player.Odd(e)) { (NetGlyph, NetText) = ("", ""); Offline = false; }
    }

    private void ReadVpn()
    {
        try { Vpn = _s.Island && _s.IslandNetwork && NetworkInformation.GetConnectionProfiles().Any(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None && p.NetworkAdapter?.IanaInterfaceType is 23 or 53 or 131); } // PPP, virtual, tunnel
        catch (Exception e) when (Player.Odd(e)) { }
    }

    private async void StartMedia()
    {
        try
        {
            _media = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); if (_disposed) return;
            _media.CurrentSessionChanged += OnCurrent; _media.SessionsChanged += OnSessions;
            HookSession();
        }
        catch (Exception e) when (Player.Odd(e)) { }
    }
    private void OnCurrent(GlobalSystemMediaTransportControlsSessionManager m, CurrentSessionChangedEventArgs e) => _ui.BeginInvoke(HookSession);
    private void OnSessions(GlobalSystemMediaTransportControlsSessionManager m, SessionsChangedEventArgs e) { if (_s.MusicSkip.Count > 0) _ui.BeginInvoke(HookSession); } // otherwise only the current one counts
    private void HookSession()
    {
        if (_disposed) return;
        try { var s = _media?.GetCurrentSession(); if (s != null && Skipped(s.SourceAppUserModelId ?? "")) s = _media!.GetSessions().FirstOrDefault(x => !Skipped(x.SourceAppUserModelId ?? "")); if (s != null && s == _player?.Session) return; /* its events have told everything */ _player?.Dispose(); _player = null; if (s != null) _player = new Player(s, () => _ui.BeginInvoke(ReadMedia), () => _ui.BeginInvoke(() => { ReadMedia(); MediaChanged?.Invoke(); })); } catch (Exception e) when (Player.Odd(e)) { }
        ReadMedia();
    }
    private static string Song(GlobalSystemMediaTransportControlsSessionMediaProperties? p) => p == null ? "" : string.IsNullOrEmpty(p.Artist) ? p.Title ?? "" : $"{p.Title} – {p.Artist}";
    private Player? _nameless, _asking;
    /// <summary>Some players play, but never say what, or Windows answers with an error. Between two songs that is normal for a moment, so this asks again; then the name of the app stands for the title.</summary>
    private async void Unnamed(Player s)
    {
        if (_asking == s) return; _asking = s; await System.Threading.Tasks.Task.Delay(2500); if (_asking == s) _asking = null; if (_disposed || s != _player) return;
        try { if (Song(await s.Session.TryGetMediaPropertiesAsync()).Length == 0) _nameless = s; } catch (Exception e) when (Player.Odd(e)) { _nameless = s; }
        if (_disposed || s != _player) return; if (!s.Playing) _nameless = null; ReadMedia();
    }
    /// <summary>What a player is called: Windows gives the ID of its app, or only the name of its program file.</summary>
    private static string NameOf(string id)
    {
        if (Catalog.Find(id) is { } a) return a.Name; string file = Path.GetFileName(id); var all = ((App)Application.Current).Tracker.Windows;
        return all.FirstOrDefault(w => w.App.Id.Equals(id, StringComparison.OrdinalIgnoreCase) || file.Length > 0 && file.Equals(Path.GetFileName(w.App.Exe), StringComparison.OrdinalIgnoreCase))?.App.Name ?? (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(file) : L.T("Music"));
    }
    private Player.Able? _able;
    private async void ReadMedia()
    {
        var s = _player; string title = "";
        try { if (s != null) title = Song(await s.Session.TryGetMediaPropertiesAsync()); }
        catch (Exception e) when (Player.Odd(e)) { } // the player just closed, or can't say
        bool playing = s?.Playing == true; if (_disposed || s != _player) return;
        if (title.Length > 0) _nameless = null; else if (s != null && _nameless == s) title = NameOf(s.Id); else if (s != null && playing) Unnamed(s);
        if (title == MediaTitle && playing == Playing && s?.Can == _able) return;
        _able = s?.Can; MediaTitle = title; Playing = playing; Raise();
    }
    /// <summary>Title, artist and cover from the player itself, read when the pop-up opens. No online lookup.</summary>
    internal async System.Threading.Tasks.Task<(string Title, string Artist, ImageSource? Cover)> MediaDetails(int size = 440)
    {
        try
        {
            if (_player == null || await _player.Session.TryGetMediaPropertiesAsync() is not { } p) return ("", "", null);
            BitmapImage? cover = null;
            if (p.Thumbnail != null)
            {
                using var from = (await p.Thumbnail.OpenReadAsync()).AsStreamForRead(); using var copy = new MemoryStream(); await from.CopyToAsync(copy); copy.Position = 0;
                try { cover = new BitmapImage(); cover.BeginInit(); cover.CacheOption = BitmapCacheOption.OnLoad; cover.DecodePixelWidth = size; cover.StreamSource = copy; cover.EndInit(); cover.Freeze(); } catch (Exception e) when (Board.Odd(e)) { cover = null; }
            }
            return (string.IsNullOrEmpty(p.Title) && _nameless == _player ? MediaTitle : p.Title ?? "", p.Artist ?? "", cover);
        }
        catch (Exception e) when (Player.Odd(e)) { return (_nameless != null && _nameless == _player ? MediaTitle : "", "", null); }
    }
    internal (double At, double Length)? MediaPosition() => _player?.Position;
    internal async void MediaSeek(double seconds) { try { if (_player is { } p && await p.Session.TryChangePlaybackPositionAsync((long)(seconds * 1e7))) p.Moved(seconds); } catch (Exception e) when (Player.Odd(e)) { } }
    /// <summary>The player of one app, whichever Windows thinks of as the current one: whether it tells Windows what it plays, whether it plays, and the song.</summary>
    internal async System.Threading.Tasks.Task<(bool Known, bool Playing, string Title)> PlayerOf(AppEntry app)
    {
        try
        {
            if (Of(app) is not { } s) return (false, false, ""); string title = Song(await s.Session.TryGetMediaPropertiesAsync()); return (true, s.Playing, title);
        }
        catch (Exception e) when (Player.Odd(e)) { return (false, false, ""); }
    }
    private (string App, bool Yes, long At) _heard;
    /// <summary>Is this app playing something now? Some players tell Windows nothing, but they can be heard. Kept for a moment, because dragging the volume asks many times.</summary>
    internal bool Plays(AppEntry app)
    {
        if (_heard.App == app.Id && Environment.TickCount64 - _heard.At < 1500) return _heard.Yes; bool yes = false;
        yes = Of(app)?.Playing == true;
        yes = yes || Audio.Apps().Any(a => a.Playing && a.App?.Id == app.Id); _heard = (app.Id, yes, Environment.TickCount64); return yes;
    }
    /// <summary>The player of an app. One that was asked about is kept as long as Windows lists it, so that it is told of changes and needn't be asked again.</summary>
    private Player? Of(AppEntry app)
    {
        if (_disposed) return null; if (_player != null && Its(_player.Id, app)) return _player;
        try
        {
            var all = _media?.GetSessions(); if (all == null) return null; _others.RemoveAll(o => { if (all.Contains(o.Session)) return false; o.Dispose(); return true; });
            if (all.FirstOrDefault(s => Its(s.SourceAppUserModelId ?? "", app)) is not { } one) return null; var p = _others.Find(o => o.Session == one); if (p == null) _others.Add(p = new Player(one)); return p;
        }
        catch (Exception e) when (Player.Odd(e)) { return null; } // it has just ended
    }
    /// <summary>Starts it. A player that Windows doesn't know yet gets the message of a keyboard's Play key, sent to its own window only.</summary>
    internal async void PlayIn(AppEntry app, IntPtr h)
    {
        try { if (Of(app) is { } s && await s.Session.TryPlayAsync()) return; } catch (Exception e) when (Player.Odd(e)) { }
        await System.Threading.Tasks.Task.Run(() => Native.SendMessageTimeoutW(h, 0x319, h, (IntPtr)(46 << 16), 2, 2000, out _));
    }
    public async void Media(int action)
    {
        try
        {
            if (_player?.Session is not { } s) return;
            if (action < 0) await s.TrySkipPreviousAsync(); else if (action > 0) await s.TrySkipNextAsync(); else await s.TryTogglePlayPauseAsync();
        }
        catch (Exception e) when (Player.Odd(e)) { }
    }
    public void Dispose()
    {
        _disposed = true; _clock.Stop(); _meterTimer.Stop(); _inUse?.Dispose(); Mics?.Dispose(); Audio.Dispose();
        NetworkInformation.NetworkStatusChanged -= OnNet; Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPower;
        try { if (_media != null) { _media.CurrentSessionChanged -= OnCurrent; _media.SessionsChanged -= OnSessions; } } catch (Exception e) when (Player.Odd(e)) { } _player?.Dispose(); _others.ForEach(o => o.Dispose()); _others.Clear();
    }
}

public sealed partial class TopBarWindow : Window
{
    /// <summary>In the look "Soft" the groups float as pills over the wallpaper. Only a maximized window brings the strip back. The room is the same for both, or that window would change its size.</summary>
    private readonly bool _floats; private bool? _strip; private readonly BarRow _left; private double BarHeight => _floats ? 31 : 25; private double Rim => _floats ? 4 : 2;
    /// <summary>How high the island is at rest beneath this bar.</summary>
    internal double Pill => _floats ? 28 : 24;
    private readonly App _app; private readonly Native.MonitorInfo _mon; private readonly IntPtr _hwnd; private readonly AppBar _bar;
    private readonly TextBlock _active = Ui.Label(""), _title = Ui.Label("", 12.5), _play = Ui.Glyph("", 11),
        _keys = Ui.Label("", 12), _net = Ui.Glyph(""), _waves = Waves(14), _vol = Ui.Glyph(""), _bat = Ui.Glyph("", 16), _batText = Ui.Label("", 12), _clock = Ui.Label("");
    private readonly StackPanel _mediaBox = new() { Orientation = Orientation.Horizontal }; private readonly TextBlock _focusText = Ui.Label("", 12); private readonly Border _focusBox, _batBox, _volBox, _keyBox, _netBox, _meterBox; private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly TextBlock _mic = Ui.Glyph("", 13), _micTime = Ui.Label("", 12); private readonly Border _micBox; private static readonly Brush Heard = new SolidColorBrush(Color.FromRgb(0x2F, 0xB8, 0x55)), Unheard = new SolidColorBrush(Color.FromRgb(0xF0, 0x45, 0x3A));
    private readonly TextBlock _use; private readonly Border _useBox; private Slider? _slider; private readonly Glass? _glass; private readonly Graph _cpu = new("CPU"), _mem = new("MEM"); private readonly TextBlock _speed = Ui.Label("", 8.6); private readonly Border _eject, _awake;

    /// <param name="later">Takes its room only with Arrive.</param>
    internal TopBarWindow(App app, Native.MonitorInfo mon, bool later = false)
    {
        _app = app; _mon = mon; _leaving = later;
        Title = "Pier Bar"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true;
        AllowsTransparency = Glass.For(app.Settings); _floats = Looks.On && AllowsTransparency; SetResourceReference(BackgroundProperty, "BarFill");
        _active.FontWeight = FontWeights.SemiBold; _title.MaxWidth = 260;

        var left = _left = new BarRow { Margin = new Thickness(8, Rim, 0, Rim) }; _right.Margin = new Thickness(_right.Margin.Left, Rim, _right.Margin.Right, Rim);
        Border menu = null!; menu = Ui.Button(Ui.Glyph("\uE80F", 13), () => SystemMenu(menu)); Says(menu, "Pier menu"); left.Children.Add(menu);
        Border name = null!; name = Ui.Button(_active, () => AppMenu(name)); left.Children.Add(name);
        Border drives = null!; drives = Ui.Button(Ui.Glyph("\uEDA2", 13), () => DriveMenu(drives)); Says(drives, "Drives"); left.Children.Add(drives); AddNow(left);

        Border song = null!; song = Ui.Button(_title, () => MediaPopup(song)); _mediaBox.Children.Add(song);
        _mediaBox.MouseRightButtonUp += (_, e) => { var m = new ContextMenu(); foreach (var i in _app.Status.MediaItems()) m.Items.Add(i); if (m.Items.Count == 0) return; e.Handled = true; Ui.Open(this, m, song); };
        _mediaBox.Children.Add(Ui.Button(Ui.Glyph("\uE892", 11), () => _app.Status.Media(-1)));
        _mediaBox.Children.Add(Ui.Button(_play, () => _app.Status.Media(0)));
        _mediaBox.Children.Add(Ui.Button(Ui.Glyph("\uE893", 11), () => _app.Status.Media(1)));
        Put("song", _mediaBox);
        _speed.LineHeight = 10.5; _speed.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; _speed.TextAlignment = TextAlignment.Right; _speed.MinWidth = 48; _speed.Margin = new Thickness(6, 0, 6, 0); _speed.FontWeight = FontWeights.SemiBold;
        Put("speed", _speed); Put("meters", _meterBox = Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { _cpu, _mem } }, UsagePopup, new Thickness(2, 2, 2, 2)), L.T("CPU and memory use")));
        _focusText.Margin = new Thickness(5, 0, 0, 0); _focusText.FontWeight = FontWeights.SemiBold; Put("focus", _focusBox = Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Glyph("\uE916", 13), _focusText } }, FocusPopup), L.T("Focus timer")));
        _timeText.Margin = new Thickness(5, 0, 0, 0); Put("time", _timeBox = Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Glyph(Wellbeing.Glyph, 13), _timeText } }, TimePopup), L.T("Screen time")));
        Put("spaces", _spaces); ShowSpaces(); AddTray();
        _awake = Named(Ui.Button(Ui.Glyph(Awake.Glyph, 13), () => AwakeMenu(_awake!)), L.T("Keep the PC awake")); Put("awake", _awake); ShowAwake();
        _eject = Ui.Button(Ui.Glyph("\uF847", 13), () => EjectMenu(_eject!)); Put("eject", _eject);
        Put("keys", _keyBox = Ui.Button(_keys, () => LayoutMenu(_keyBox!)));
        _use = Ui.Glyph("", 13); _use.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9A, 0x3C)); _micTime.Margin = new Thickness(5, 0, 0, 0); Put("use", _micBox = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { _mic, _micTime } }, () => Talk.Toggle(_app))); Put("use", _useBox = Ui.Button(_use, () => Shell.Open("ms-settings:privacy")));
        _volBox = Ui.Button(_vol, VolumePopup); Says(_volBox, "Volume"); Put("volume", _volBox);
        _volBox.MouseWheel += (_, e) => _app.Status.Audio.Level += e.Delta > 0 ? 0.02 : -0.02;
        Put("network", _netBox = Named(Ui.Button(new Grid { Children = { _waves, _net } }, WifiPopup), L.T("Network")));
        _batBox = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { _batText, _bat } }, BatteryPopup); Named(_batBox, L.T("Battery")); _bat.Margin = new Thickness(5, 0, 0, 0);
        Put("battery", _batBox); Put("devices", _devBox = Ui.Button(_devices, DevicesPopup)); ShowDevices();
        if (_app.Settings.Launchpad) Put("search", Named(Ui.Button(Ui.Glyph("\uE721", 12), () => _app.ToggleLaunchpad(_mon)), L.T("Search")));
        Border quick = null!; quick = Ui.Button(Ui.Glyph("\uE9E9", 13), () => QuickPopup(quick)); Says(quick, "Quick settings"); Put("quick", quick);
        Border clock = null!; clock = Ui.Button(new Grid { Children = { _clock } }, () => Popup(clock, new StackPanel { Children = { new Month(int.TryParse(_app.Settings.WeekStart, out int day) && day is >= 0 and < 7 ? (DayOfWeek)day : System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek, _app.Settings.WeekNumbers), new WorldClocks(_app) } })); Put("clock", clock);

        var dock = new DockPanel(); DockPanel.SetDock(_right, Dock.Right); Arrange(); dock.Children.Add(_right); dock.Children.Add(left); Content = dock; Level(_micTime, _active, _title, _keys, _batText, _clock, _focusText, _timeText, _nowText);
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd); _bar = new AppBar(_hwnd, _mon.Device); if (AllowsTransparency) _glass = Glass.TryCreate(_hwnd); if (_floats) { _left.Changed += Soon; _right.Changed += Soon; } _left.Changed += Moved; _right.Changed += Moved; if (AllowsTransparency && _app.Settings.TopBarTint) _tint = new BarTint(_glass?.Handle ?? _hwnd);
        HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
        _hide.Tick += (_, _) => { _hide.Stop(); Place(); };
        _app.Status.Changed += Refresh; _app.Status.Metered += Meter; _app.Focus.Changed += ShowFocus; _app.Well.Changed += ShowTime; _app.Awake.Changed += ShowAwake; ShowTime(); ShowFocus(); Refresh(); if (_app.Settings.ShowMeters) Meter(); OnActive(); Place(); Shelf.Accept(this, _app);
    }

    /// <summary>
    /// Puts the texts of the bar on one line. Centred each on its own, a larger and a smaller one end up a pixel apart, and both below the symbols, because a line of
    /// text has more room above its letters than below.
    /// </summary>
    private void Level(params TextBlock[] all)
    {
        double k = _mon.Scale, inside = Math.Round(Rim * k) + Math.Round(2 * k) /* the margin of the row and that of a button */, line = Math.Round(Math.Round(BarHeight * k) / 2 + 0.35 * 12.5 * k); // half a capital letter below the middle
        foreach (var t in all) { t.VerticalAlignment = VerticalAlignment.Top; t.Margin = new Thickness(t.Margin.Left, (line - Math.Round(t.FontFamily.Baseline * t.FontSize * k) - inside) / k, t.Margin.Right, 0); }
    }
    /// <summary>A weak Wi-Fi signal is only the lower part of the symbol. The whole one is faintly behind it, as in Windows, or it would look as if it had slipped down.</summary>
    internal static bool Weak(string glyph) => glyph is "\uE872" or "\uE873" or "\uE874";
    internal static TextBlock Waves(double size) { var t = Ui.Glyph("\uE701", size); t.Opacity = 0.35; return t; }

    /// <summary>Is this the bar itself, with nothing of it there? The panels have no background, so between two items the window's own is hit.</summary>
    private bool Empty(object at) => at == this || at is BarRow || at is FrameworkElement e && e.TemplatedParent == this;
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_app.Settings.BarWheel && _app.Status.Audio.Available && Empty(e.OriginalSource)) { e.Handled = true; _app.Status.Audio.Level += 0.02 * e.Delta / 120; } // a touchpad sends many small steps
        base.OnMouseWheel(e);
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e); if (!Empty(e.OriginalSource)) return;
        string act = e.ChangedButton == MouseButton.Middle ? _app.Settings.BarMiddle : e.ChangedButton == MouseButton.Left && e.ClickCount == 2 ? _app.Settings.BarDouble : ""; if (act.Length == 0) return;
        e.Handled = true; Dispatcher.BeginInvoke(() => { if (act == "launchpad") _app.ToggleLaunchpad(_mon); else Actions.Run(act); }); // after the click: an action may close this window
    }

    private IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == AppBar.Message) { if ((int)w == 1) Dispatcher.BeginInvoke(Place); else if ((int)w == 2) Dispatcher.BeginInvoke(_app.Recheck); /* Windows is often wrong about this, and may never say it is over */ }
        return IntPtr.Zero;
    }
    internal IntPtr Monitor => _mon.Handle;
    internal bool PopupOpen => _open;
    public void SetVisible(bool on) { if (on && !IsVisible) { Show(); Place(); } else if (!on && IsVisible) { Hide(); _glass?.Show(false); _tint?.Hide(); } }
    private bool _hides; private readonly BarTint? _tint;
    /// <summary>Hidden just now, apart from the strip that brings it back.</summary>
    internal bool Away { get; private set; }
    /// <summary>The pointer left the island, which had kept the bar open.</summary>
    internal void LetGo() { if (_hides && !IsMouseOver) _hide.Start(); }
    internal void IslandChanged() { Refresh(); ShowFocus(); }
    private bool Hides => _app.Settings.TopBarAutoHide || _app.Settings.TopBarHideMaximized && _app.Tracker.MaximizedOn(_mon.Handle);
    /// <summary>The window in use changed, or its size: hide or come back, and take on its colour if it is maximized.</summary>
    public void Fit() { if (Hides != _hides) Place(); else { Ground(); Tint(); } }
    /// <summary>The strip, or only the pills. A nearly unseen colour keeps the room between them for the wheel and the double click.</summary>
    private void Ground()
    {
        if (!_floats) return; bool strip = _app.Tracker.AnyMaximized(_mon.Handle); if (_strip == strip) return; bool first = _strip == null; _strip = strip; _shade = 0; _left.Float(!strip); _right.Float(!strip);
        if (strip) { SetResourceReference(BackgroundProperty, "BarFill"); if (!first && !Motion.Simple && FindResource("BarFill") is SolidColorBrush b) { var c = b.Color; var ground = new SolidColorBrush(Color.FromArgb(1, c.R, c.G, c.B)); var come = new ColorAnimation(c, TimeSpan.FromMilliseconds(160)); come.Completed += (_, _) => { if (Background == ground) SetResourceReference(BackgroundProperty, "BarFill"); }; Background = ground; ground.BeginAnimation(SolidColorBrush.ColorProperty, come.Paced()); } }
        else Background = Unseen; if (strip) Lift(); else Soon(); // the name of the app changes at the same moment, so the rows must take their places first
    }
    private static readonly Brush Unseen = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); private bool _soon;
    /// <summary>A group changed its size: the blur behind it, too, once the row has its places.</summary>
    private void Soon() { if (_soon || _strip != false) return; _soon = true; Dispatcher.BeginInvoke(() => { _soon = false; if (Ui.Live(this) != IntPtr.Zero) Lift(); }, DispatcherPriority.Loaded); }
    private void Tint()
    {
        if (_tint == null) return; var h = _app.Tracker.Foreground; bool on = IsVisible && ActualHeight > 2 && _app.Tracker.MaximizedOn(_mon.Handle) && Native.IsWindow(h) && Native.GetWindowRect(_hwnd, out var r) && r.Height > 2 && _tint.Follow(h, r, _hides ? _mon.Bounds.Top : r.Bottom);
        if (!on) { _tint.Hide(); if (_shade != 0) { _shade = 0; if (_strip != false) SetResourceReference(BackgroundProperty, "BarFill"); } return; }
        byte want = _tint.Dark == Theme.Dark ? (byte)0x38 : (byte)0x98; if (_shade == want) return; _shade = want; // a light window under Pier's dark look, or the other way round, needs a stronger shade to keep the text readable
        if (FindResource("BarFill") is SolidColorBrush b) { var c = b.Color; c.A = want; Background = new SolidColorBrush(c); }
    }
    private byte _shade;
    public void Place()
    {
        if (_leaving || Ui.Live(this) == IntPtr.Zero) return; // asked for just before the bar was closed: it would take the room from the new one
        if (_sliding) { _again = true; return; } // asking Explorer for the room takes up to 0.1 s while it is making room
        int px = (int)Math.Round(BarHeight * _mon.Scale); var r = _mon.Bounds; r.Bottom = r.Top + px; bool sweeps = _floats && IsVisible && Looks.Lively(_app.Settings);
        _hides = Hides; if (_hides) { _bar.Release(); if (!IsMouseOver && !_open && !_app.IslandNeedsBar) r.Bottom = r.Top + 2; } // hidden: a two-pixel strip that brings it back
        bool goes = _hides && r.Height <= 2; if (goes && !_up && sweeps) { Sweep(true, Place); return; } // first out of sight, and only then small
        bool comes = _up && !goes; if (comes) { Ground(); if (sweeps) Raise(); else Down(); }
        if (!_hides) r = _bar.Reserve(1, _mon.Bounds, px);
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE);
        if (_glass != null) { _glass.Place(r.Left, r.Top, r.Width, r.Height); if (!_floats) _glass.Shape(0, 0, r.Width, r.Height, 0); _glass.Show(IsVisible && r.Height > 2); }
        Ground(); if (_rise.Y < 0 || _floats) Lift(); if (_rise.Y >= 0) Tint(); bool away = _hides && r.Height <= 2; if (away != Away) { Away = away; _app.FitIsland(); }
        if (goes) _up = _floats; else if (comes && sweeps) Sweep(false, Tint);
    }
    // ---- hiding itself, and coming back (Settings.Lively) ---------------------------------------------------
    // The pills go up one after another, and come back beginning where the pointer is. The strip over a maximized window moves as a whole.
    private bool _up; private Pacer? _sweep; private System.Collections.Generic.IEnumerable<BarRow> Rows => new[] { _left, _right }.Where(IsAncestorOf);
    /// <summary>All of it above the edge, before the window gets its height back.</summary>
    private void Raise()
    {
        if (_strip != false) { foreach (var r in Rows) r.Fixed(); _rise.Y = -BarHeight; Hang(); return; }
        _rise.BeginAnimation(TranslateTransform.YProperty, null); _rise.Y = 0; foreach (var r in Rows) { r.Loose(); for (int i = 0; i < r.Count; i++) r.Lift(i, -BarHeight - 2); }
    }
    /// <summary>At its place, without movement.</summary>
    private void Down() { _up = false; _sweep?.Stop(); foreach (var r in Rows) r.Fixed(); _rise.BeginAnimation(TranslateTransform.YProperty, null); _rise.Y = 0; }
    private void Sweep(bool up, Action done)
    {
        if (_strip != false) { _up = up; if (up) foreach (var r in Rows) r.Fixed(); Run(up, () => { if (!up) _rise.BeginAnimation(TranslateTransform.YProperty, null); if (!up) _rise.Y = 0; done(); }); return; }
        double wide = Math.Max(1, ActualWidth), from = Native.GetCursorPos(out var p) ? Math.Clamp((p.X - _mon.Bounds.Left) / _mon.Scale, 0, wide) : wide / 2, high = BarHeight + 2, speed = 1 / Motion.Length, most = 0; long start = 0;
        var all = new System.Collections.Generic.List<(BarRow Row, int At, double Wait, double Y)>(); foreach (var r in Rows) { r.Loose(); double at = r.TranslatePoint(default, (UIElement)Content).X; int i = 0; foreach (var g in r.Grounds) { double wait = Math.Abs(at + g.X + g.Width / 2 - from) / wide * (up ? 0.16 : 0.22); most = Math.Max(most, wait); all.Add((r, i, wait, r.Lifted(i))); i++; } }
        _sliding = _up = true; Pacer pace = null!; pace = _sweep = new Pacer(Frame) { Limit = Motion.Rate() }; pace.Start();
        void Frame()
        {
            if (Ui.Live(this) == IntPtr.Zero || pace != _sweep) { pace.Stop(); return; } long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (start == 0) start = now; double t = (now - start) / (double)System.Diagnostics.Stopwatch.Frequency * speed; bool over = t >= most + (up ? 0.18 : 0.42);
            foreach (var (row, i, wait, y) in all) { double own = t - wait; row.Lift(i, up ? y + (-high - y) * Math.Pow(Math.Clamp(own / 0.18, 0, 1), 2) : over ? 0 : y * Swing(own)); }
            if (over) { pace.Stop(); _sliding = false; if (!up) { _up = false; foreach (var r in Rows) r.Fixed(); } } Lift(); if (!over) return; if (_again) { _again = false; Place(); } if (_up == up) done();
        }
        static double Swing(double t) { if (t <= 0) return 1; const double W = 19, Z = 0.66; double d = W * Math.Sqrt(1 - Z * Z); return Math.Exp(-Z * W * t) * (Math.Cos(d * t) + Z * W / d * Math.Sin(d * t)); }
    }
    // ---- from screen to screen ----------------------------------------------------------------------------
    // The bar that follows the user (Settings.BarWhere) isn't moved: the screens may have other scales. A new one slides in there, while the old one slides out, gives its room back and closes.
    private bool _leaving; private readonly TranslateTransform _rise = new();
    /// <summary>In use, so it should stay where it is for now.</summary>
    internal bool Busy => _open || IsMouseOver && Ui.Pointed(_hwnd);
    /// <summary>Shows the new bar, coming down from the edge.</summary>
    internal void Arrive()
    {
        _leaving = false; bool slides = Slides && !Hides; if (slides) { _rise.Y = -BarHeight; Hang(); } Show(); Place(); if (slides) Run(false, Tint);
    }
    /// <summary>Goes up and away. Afterwards its room is free again.</summary>
    internal void Depart(Action done)
    {
        _leaving = true; IsHitTestVisible = false; _hide.Stop(); _tint?.Hide(); if (!IsVisible || Away || !Slides) { done(); return; } Run(true, done);
    }
    /// <summary>Not in Efficient, and only with blur: without it the window can't be transparent.</summary>
    private bool Slides => !Motion.Simple && AllowsTransparency;
    private bool _sliding, _again;
    private void Run(bool up, Action done)
    {
        _sliding = true; var move = new DoubleAnimation(up ? -BarHeight : 0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase { EasingMode = up ? EasingMode.EaseIn : EasingMode.EaseOut } };
        move.Completed += (_, _) => { CompositionTarget.Rendering -= Follow; _sliding = false; if (Ui.Live(this) == IntPtr.Zero) return; Lift(); if (_again) { _again = false; Place(); } done(); };
        Hang(); CompositionTarget.Rendering -= Follow; CompositionTarget.Rendering += Follow; /* once: it may still be arriving when it has to go */ _rise.BeginAnimation(TranslateTransform.YProperty, move.Paced());
    }
    private void Follow(object? sender, EventArgs e) => Lift();
    /// <summary>The content moves within the window. If the window itself went over the edge, it could show on a screen above, and WPF would give it the scale of another one.</summary>
    private void Hang() { if (VisualTreeHelper.GetChildrenCount(this) == 0) ApplyTemplate(); if (VisualTreeHelper.GetChildrenCount(this) > 0 && VisualTreeHelper.GetChild(this, 0) is UIElement all) all.RenderTransform = _rise; } // with the colour of the bar, which belongs to the window
    /// <summary>Windows draws the blur, so it must be told how much of the bar is there.</summary>
    private void Lift()
    {
        if (_glass == null) return; double k = _mon.Scale; if (_strip != false) { _glass.Panes(1); _glass.Shape(0, 0, _mon.Bounds.Width, Math.Max(0, (int)Math.Round((BarHeight + _rise.Y) * k)), 0); return; }
        int n = 0; var all = new[] { _left, _right }.Where(IsAncestorOf).SelectMany(r => { var at = r.TranslatePoint(default, (UIElement)Content); return r.Grounds.Select((g, i) => (At: new Rect(g.X + at.X + r.Moved(i), at.Y + r.Lifted(i), g.Width, g.Height), Seen: r.Seen(i))); }).Where(g => g.At.Height > 4).ToList();
        _glass.Panes(all.Count); foreach (var (g, seen) in all) _glass.Shape(Math.Round(g.X * k), Math.Round((g.Y + _rise.Y) * k), Math.Round(g.Width * k), Math.Round(g.Height * k), g.Height / 2 * k, n++, seen);
    }
    private bool _open; private Popup? _pop; // the last one: an earlier one may report its end only after this has opened
    protected override void OnMouseEnter(MouseEventArgs e) { _hide.Stop(); if (_hides) Place(); }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_hides) _hide.Start(); }
    public void OnActive() { Set(_active, _app.Tracker.ActiveApp?.Name ?? "Desktop"); if (_app.Settings.ShowKeyboard) Refresh(); }

    private static void Set(TextBlock t, string s) { if (t.Text != s) t.Text = s; } // unchanged text costs no redraw
    private void ShowFocus() { var f = _app.Focus; if (_app.IslandShows && _app.Island.HasTimer) { _focusBox.Visibility = Visibility.Collapsed; return; } Set(_focusText, f.Text); _focusText.Opacity = f.Paused ? 0.5 : 1; _focusText.Visibility = f.Running ? Visibility.Visible : Visibility.Collapsed; _focusBox.Visibility = f.Running || _app.Settings.ShowFocus ? Visibility.Visible : Visibility.Collapsed; }
    private void Meter() { _cpu.Add(_app.Status.Cpu); _mem.Add(_app.Status.Memory); }
    /// <summary>Shows a symbol always, never, or only while it matters, as the user chose. One whose pop-up may be open stays until that closes.</summary>
    private void Symbol(UIElement at, bool wanted, string key, bool matters)
    {
        bool on = wanted && (matters || !_app.Settings.BarNeeded.Contains(key)); if (on || !_open) at.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Refresh()
    {
        var s = _app.Status; var p = Power.Read();
        Rolls.To(_clock, Clock(_app.Settings), !_app.Settings.TimeFormat.Contains('s') && Looks.Lively(_app.Settings)); if (_app.Settings.NowTime) ShowNow();
        var opt = _app.Settings; Symbol(_meterBox, opt.ShowMeters, "meters", s.Busy); Symbol(_speed, opt.ShowNetSpeed, "speed", s.Flowing); if (opt.ShowNetSpeed) Set(_speed, s.Speed);
        _useBox.Visibility = s.UseGlyphs.Length > 0 ? Visibility.Visible : Visibility.Collapsed; Set(_use, s.UseGlyphs); _useBox.ToolTip = s.UseText;
        bool lamp = s.Lamp && !(_app.IslandShows && _app.Island.HasMic); _micBox.Visibility = lamp ? Visibility.Visible : Visibility.Collapsed;
        if (lamp) { bool off = s.MicOff; Set(_mic, off ? Talk.Off : Talk.On); _mic.Foreground = off ? Unheard : Heard; string time = opt.MicTime ? Talk.Time(s) : ""; Set(_micTime, time); _micTime.Visibility = time.Length > 0 ? Visibility.Visible : Visibility.Collapsed; string says = L.T(off ? "Windows microphone: off" : "Windows microphone: on") + "  ·  " + s.Mic; _micBox.ToolTip = says + "\n" + L.T("Click to change it"); System.Windows.Automation.AutomationProperties.SetName(_micBox, says); }
        _eject.Visibility = s.HasDisk ? Visibility.Visible : Visibility.Collapsed;
        _mediaBox.Visibility = s.MediaTitle.Length > 0 && !(_app.IslandShows && _app.Island.HasMusic) ? Visibility.Visible : Visibility.Collapsed;
        Set(_title, s.MediaTitle); Set(_play, s.Playing ? "\uE769" : "\uE768");
        Set(_net, s.NetGlyph); _waves.Visibility = Weak(s.NetGlyph) ? Visibility.Visible : Visibility.Collapsed; _net.ToolTip = s.NetText; Symbol(_netBox, opt.ShowNetwork, "network", s.Offline);
        _keyBox.Visibility = _app.Settings.ShowKeyboard ? Visibility.Visible : Visibility.Collapsed; if (_app.Settings.ShowKeyboard) Set(_keys, Layout());
        double v = s.Audio.Level; Symbol(_volBox, opt.ShowVolume && s.Audio.Available, "volume", s.Audio.Muted || v == 0);
        Set(_vol, s.Audio.Muted || v == 0 ? "\uE74F" : v < 0.34 ? "\uE993" : v < 0.67 ? "\uE994" : "\uE995");
        if (_slider != null && !_slider.IsMouseCaptureWithin) { _told = true; _slider.Value = v * 100; _told = false; }
        Symbol(_batBox, opt.ShowBattery && p.HasBattery, "battery", p.Percent <= opt.LowBattery);
        int step = Math.Clamp((int)Math.Round(p.Percent / 10.0), 0, 10);
        Set(_batText, p.Percent + "%" + (_app.Settings.ShowBatteryTime && !p.Charging && p.Seconds > 0 ? $"  {p.Seconds / 3600}:{p.Seconds / 60 % 60:00}" : ""));
        Set(_bat, p.Charging ? step switch { 10 => "\uEA93", 9 => "\uE83E", _ => ((char)(0xE85A + step)).ToString() } : step == 10 ? "\uE83F" : ((char)(0xE850 + step)).ToString());
    }

    internal static string Clock(Settings s)
    {
        static string F(string f, string or) { try { return f.Trim().Length == 0 ? or : DateTime.Now.ToString(f.Trim().Length == 1 ? "%" + f.Trim() : f); } catch (FormatException) { return or; } }
        return (F(s.DateFormat, "") + "  " + F(s.TimeFormat, DateTime.Now.ToShortTimeString())).Trim();
    }
    private string Layout()
    {
        uint t = Native.GetWindowThreadProcessId(_app.Tracker.Foreground, out _); int id = (int)((long)Native.GetKeyboardLayout(t) & 0xFFFF); if (id == 0) return ""; // a console window doesn't tell
        try { return System.Globalization.CultureInfo.GetCultureInfo(id).TwoLetterISOLanguageName.ToUpperInvariant(); } catch (ArgumentException) { return ""; }
    }
    private void EjectMenu(UIElement at)
    {
        var m = new ContextMenu(); foreach (var d in Disks.Removable()) { string root = d.Name; m.Items.Add(Ui.Item(L.T("Eject {0}", root.TrimEnd('\\')), () => Who.Eject(_app, root))); }
        Ui.Open(this, m, at);
    }
    /// <summary>What Narrator says for a button that shows only a symbol.</summary>
    private static void Says(UIElement b, string text) => System.Windows.Automation.AutomationProperties.SetName(b, L.T(text));
    /// <summary>A drive that is busy, asleep or far away may take seconds to tell its name and room. The menu waits only a moment for that; the rest is filled in when it comes.</summary>
    private async void DriveMenu(UIElement at)
    {
        var drives = System.IO.DriveInfo.GetDrives().Select(d => (Root: d.Name, Text: System.Threading.Tasks.Task.Run(() => Told(d)))).ToList(); await System.Threading.Tasks.Task.WhenAny(System.Threading.Tasks.Task.WhenAll(drives.Select(d => d.Text)), System.Threading.Tasks.Task.Delay(150)); if (!IsLoaded) return; // a Build() closed the bar meanwhile
        var m = new ContextMenu(); foreach (var (n, p) in new[] { ("Home", Environment.SpecialFolder.UserProfile), ("Desktop", Environment.SpecialFolder.DesktopDirectory), ("Documents", Environment.SpecialFolder.MyDocuments) }) { string path = Environment.GetFolderPath(p); m.Items.Add(Ui.Item(n, () => Shell.Open(path))); }
        m.Items.Add(Ui.Item("Downloads", () => Shell.Open("shell:Downloads"))); m.Items.Add(new Separator());
        foreach (var (root, text) in drives) { var item = Ui.Item(text.IsCompleted ? text.Result : root, () => Shell.Open(root)); m.Items.Add(item); if (!text.IsCompleted) Later(item, text); }
        Ui.Open(this, m, at);
        static async void Later(MenuItem item, System.Threading.Tasks.Task<string> text) => item.Header = (await text).Replace("_", "__");
        static string Told(System.IO.DriveInfo d)
        {
            string text = d.Name; try { if (d.IsReady) text = $"{(d.VolumeLabel.Length > 0 ? d.VolumeLabel : d.DriveType == System.IO.DriveType.Removable ? L.T("Removable disk") : L.T("Local disk"))} ({d.Name.TrimEnd('\\')})   " + L.T("{0} GB free", (d.AvailableFreeSpace / 1e9).ToString("0")); } catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { } return text;
        }
    }
    private void ShowAwake() { _awake.Visibility = _app.Awake.On ? Visibility.Visible : Visibility.Collapsed; _awake.ToolTip = L.T("Keep the PC awake") + ": " + _app.Awake.Text; }
    private void AwakeMenu(UIElement? at)
    {
        var a = _app.Awake; var m = new ContextMenu(); if (a.Why.Length > 0) { m.Items.Add(Ui.Item(a.Why, () => { }, false)); m.Items.Add(new Separator()); } foreach (int n in new[] { 30, 60, 120, 240, 0 }) m.Items.Add(Ui.Item(n == 0 ? L.T("Until I turn it off") : n < 60 ? L.T("{0} min", n) : L.T("{0} h", n / 60), () => a.Start(n), true, a.ByHand && a.Minutes == n));
        if (a.On) { m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Turn off", a.Stop)); }
        if (Power.Read() is { HasBattery: true, Charging: false }) { m.Items.Add(new Separator()); m.Items.Add(Ui.Item("On battery, Windows may still let it sleep", () => { }, false)); } m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Rules for this…", () => { _app.ShowSettings(); _app.OpenSettings("General"); }));
        Ui.Open(this, m, at);
    }
    private Slider? _light; private bool _told;
    /// <summary>A slider for the built-in screen's brightness, or nothing if it can't be changed.</summary>
    private StackPanel? BrightnessRow(double width)
    {
        if (Brightness.Get() is not double b) return null;
        var s = _light = new Slider { Minimum = 0, Maximum = 100, Value = b * 100, IsMoveToPointEnabled = true, Width = width, VerticalAlignment = VerticalAlignment.Center };
        s.ValueChanged += (_, _) => { if (!_told) Brightness.Set(s.Value / 100); }; s.Unloaded += (_, _) => { if (_light == s) _light = null; };
        var icon = Ui.Glyph("\uE706"); icon.Margin = new Thickness(7, 0, 7, 0); return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, s } };
    }
    /// <summary>A slider for an external monitor. It wakes up once the monitor has told its brightness.</summary>
    private static StackPanel MonitorRow(Display d, double width)
    {
        string name = d.Name.Length > 0 ? d.Name : L.T("External monitor"); var title = new TextBlock { Text = name, FontSize = 12, Margin = new Thickness(7, 0, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "SubText");
        var s = new Slider { Minimum = 0, Maximum = 100, IsMoveToPointEnabled = true, Width = width, VerticalAlignment = VerticalAlignment.Center, IsEnabled = false, Opacity = 0.5 }; System.Windows.Automation.AutomationProperties.SetName(s, name);
        var icon = Ui.Glyph("\uE706"); icon.Margin = new Thickness(7, 0, 7, 0); var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, s } }; var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Children = { title, row } };
        void Off() { row.Visibility = Visibility.Collapsed; title.Text = L.T("{0}: the brightness can't be changed", name); title.TextWrapping = TextWrapping.Wrap; }
        async void Fill() { if (await Monitors.Read(d) is not { } now) { Off(); return; } s.Value = now * 100; s.IsEnabled = true; s.Opacity = 1; s.ValueChanged += async (_, _) => { if (!await Monitors.Set(d, s.Value / 100)) Off(); }; }
        Fill(); return box;
    }
    /// <summary>Keeps an open menu's slider right when the brightness keys are used.</summary>
    public void ShowBrightness(int percent) { if (_light is not { IsMouseCaptureWithin: false } s) return; _told = true; s.Value = percent; _told = false; }
    private void QuickPopup(UIElement at)
    {
        if (Looks.On) { var (tiles, stop) = QuickTiles(at); Popup(at, tiles, stop); return; }
        var p = new StackPanel { Width = 250 };
        if (BrightnessRow(205) is { } light) { light.Margin = new Thickness(0, 0, 0, 8); p.Children.Add(light); }
        if (_app.Settings.MonitorBrightness) foreach (var d in Monitors.External) p.Children.Add(MonitorRow(d, 205));
        void Row(string g, string t, Action a) { var icon = Ui.Glyph(g); icon.Width = 26; p.Children.Add(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, Ui.Label(t) } }, a, new Thickness(7, 6, 7, 6))); }
        Row("\uE793", Theme.SystemIsDark() ? "Switch Windows to light" : "Switch Windows to dark", Actions.ToggleDark);
        Row("\uE7C4", _app.Settings.Stage ? "Turn off Stage Manager" : "Turn on Stage Manager", () => Actions.Run("stage"));
        Row(Awake.Glyph, _app.Awake.On ? L.T("Keep the PC awake") + ": " + _app.Awake.Text : "Keep the PC awake", () => AwakeMenu(null));
        Row(Layouts.Glyph, "Window layouts", () => { var m = new ContextMenu(); Layouts.Fill(m, _app); Ui.Open(this, m, null); });
        Row("\uE701", "Wi-Fi networks", () => Shell.Open("ms-availablenetworks:")); Row("\uE702", "Bluetooth", () => Shell.Open("ms-settings:bluetooth")); var devices = new StackPanel(); devices.Margin = new Thickness(26, 0, 0, 4); p.Children.Add(devices); var end = Devices(devices);
        Row("\uF08C", "Night light", () => Shell.Open("ms-settings:nightlight")); Row("\uE708", "Focus", () => Shell.Open("ms-settings:quiethours")); Row("\uE709", "Airplane mode", () => Shell.Open("ms-settings:network-airplanemode"));
        var label = Ui.Label("Second screen", 12, "SubText"); label.Margin = new Thickness(7, 8, 0, 2); p.Children.Add(label); var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (_, t, a) in Search.Projection) row.Children.Add(Ui.Button(Ui.Label(t, 12), () => Search.Project(a)));
        p.Children.Add(row); Popup(at, p, end);
    }

    /// <summary>The same as tiles, for the look "Soft".</summary>
    internal (UIElement, Action) QuickTiles(UIElement? at)
    {
        var s = _app.Settings; var p = new StackPanel { Width = 312 }; void Shut() { Ui.CloseOwned(_hwnd); } void Then(Action a) { Shut(); a(); }
        p.Children.Add(Looks.Rows(2, Looks.Wide("\uE701", "Wi-Fi", _app.Status.NetText, !_app.Status.Offline, () => Then(() => Shell.Open("ms-availablenetworks:"))), Looks.Wide("\uE702", "Bluetooth", "", false, () => Then(() => Shell.Open("ms-settings:bluetooth")))));
        if (BrightnessRow(205) is { } row) { row.Children.Remove(_light!); p.Children.Add(Looks.Thick(_light!, "\uE706")); }
        var a = _app.Status.Audio; if (a.Available) { var v = _slider = new Slider { Minimum = 0, Maximum = 100, Value = a.Level * 100, IsMoveToPointEnabled = true }; System.Windows.Automation.AutomationProperties.SetName(v, L.T("Volume")); v.ValueChanged += (_, _) => { if (!_told) a.Level = v.Value / 100; }; v.Unloaded += (_, _) => { if (_slider == v) _slider = null; }; p.Children.Add(Looks.Thick(v, "\uE767")); }
        if (s.MonitorBrightness) foreach (var d in Monitors.External) { var one = MonitorRow(d, 262); one.Margin = new Thickness(3, 6, 3, 0); p.Children.Add(one); }
        bool dark = Theme.SystemIsDark(); p.Children.Add(Looks.Rows(4,
            Looks.Small("\uE793", "Dark", dark, () => Then(Actions.ToggleDark)), Looks.Small("\uE7C4", "Stage Manager", s.Stage, () => Then(() => Actions.Run("stage"))), Looks.Small(Awake.Glyph, "Keep the PC awake", _app.Awake.On, () => AwakeMenu(null)), Looks.Small(Layouts.Glyph, "Window layouts", null, () => { var m = new ContextMenu(); Layouts.Fill(m, _app); Ui.Open(this, m, null); }),
            Looks.Small("\uF08C", "Night light", null, () => Then(() => Shell.Open("ms-settings:nightlight"))), Looks.Small("\uE708", "Focus", null, () => Then(() => Shell.Open("ms-settings:quiethours"))), Looks.Small("\uE709", "Airplane mode", null, () => Then(() => Shell.Open("ms-settings:network-airplanemode"))),
            Looks.Small("\uEBC6", "Second screen", null, () => { var m = new ContextMenu(); foreach (var (_, t, how) in Search.Projection) m.Items.Add(Ui.Item(t, () => Search.Project(how))); Ui.Open(this, m, null); })));
        var devices = new StackPanel { Margin = new Thickness(0, 4, 0, 0) }; p.Children.Add(devices); return (p, Devices(devices));
    }

    /// <param name="done">Stops what runs only while the pop-up is open. It is called in every case: also if the pop-up doesn't open, and if the bar is closed under it.</param>
    private Popup? Popup(UIElement at, UIElement child, Action? done = null)
    {
        Ui.CloseOwned(_hwnd); // a click elsewhere closes the one before, but Narrator presses without a click
        if (Ui.JustShut(at) || Ui.Place(at) is not var (root, spot)) { done?.Invoke(); return null; } // without its symbol there is no place for it: the song may have gone to the island while its picture was read
        var back = Ui.Borrow(_hwnd);
        var box = new Border { Child = child, Padding = new Thickness(12), CornerRadius = new CornerRadius(Looks.On ? 22 : 8), BorderThickness = new Thickness(1) }.Glassy().Themed(Border.BorderBrushProperty, Looks.On ? "DockEdge" : "Hover");
        bool grows = Looks.On && Frost.From(box, Around(at), _app.Settings); _open = true; var pop = new Popup { PlacementTarget = root, PlacementRectangle = spot, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4, Child = Looks.On ? new Border { Padding = new Thickness(8, 0, 8, 0), Child = box } : box, HorizontalOffset = Looks.On ? -8 : 0 }; // its round corners stay away from the edge of the screen
        _pop = pop;
        pop.Closed += (_, _) => { done?.Invoke(); done = null; back(null); if (_pop == pop) { _pop = null; _open = false; } Ui.Shut(at); Refresh(); _app.Used(); if (_hides) _hide.Start(); }; bool springs = !grows && Looks.Springs(_app.Settings); if (grows || springs) box.Opacity = 0; /* before it opens, or Windows shows it whole for a frame or two, without its glass */ pop.IsOpen = true; if (grows) Looks.Appear(() => pop.IsOpen, box); else if (springs) Looks.Spring(() => pop.IsOpen, box); Ui.Opened(at, () => pop.IsOpen); Ui.Owned(_hwnd, () => pop.IsOpen = false);
        box.Focusable = true; box.FocusVisualStyle = null; box.KeyDown += (_, e) => { if (e.Key != Key.Escape) return; e.Handled = true; if (e.OriginalSource is TextBox { Text.Length: > 0 } t) t.Clear(); else pop.IsOpen = false; };
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (pop.IsOpen && !box.IsKeyboardFocusWithin) Keyboard.Focus(box); }); return pop;
    }
    /// <summary>The pill that a symbol stands on, in pixels of the screen; with the strip behind it, the symbol itself.</summary>
    private Native.RECT? Around(UIElement at)
    {
        if (!Native.GetWindowRect(_hwnd, out var w) || !at.IsVisible) return null; double k = _mon.Scale; var spot = new Rect(at.TranslatePoint(default, this), at.RenderSize);
        if (_strip == false) foreach (var r in Rows) if (r.IsAncestorOf(at)) { var o = r.TranslatePoint(default, this); double x = at.TranslatePoint(new Point(at.RenderSize.Width / 2, 0), r).X; int i = 0; foreach (var g in r.Grounds) { double by = r.Moved(i++); if (x >= g.Left + by && x <= g.Right + by) spot = new Rect(g.X + o.X + by, o.Y, g.Width, g.Height); } }
        return new Native.RECT { Left = w.Left + (int)Math.Round(spot.Left * k), Top = w.Top + (int)Math.Round(spot.Top * k), Right = w.Left + (int)Math.Round(spot.Right * k), Bottom = w.Top + (int)Math.Round(spot.Bottom * k) };
    }
    private void VolumePopup()
    {
        var a = _app.Status.Audio;
        var s = _slider = new Slider { Width = 180, Minimum = 0, Maximum = 100, Value = a.Level * 100, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        s.ValueChanged += (_, _) => { if (!_told) a.Level = s.Value / 100; }; System.Windows.Automation.AutomationProperties.SetName(s, L.T("Volume")); // also by key and with Narrator
        s.Unloaded += (_, _) => { if (_slider == s) _slider = null; };
        var all = new StackPanel { Width = 270 }; all.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Button(Ui.Glyph("\uE74F"), () => a.Muted = !a.Muted), s, Ui.Button(Ui.Glyph("\uE713"), () => Shell.Open("ms-settings:sound")) } });
        if (BrightnessRow(180) is { } light) { light.Margin = new Thickness(0, 6, 0, 4); all.Children.Add(light); }
        void List(string title, Audio from)
        {
            var devices = from.Devices(); if (devices.Count == 0) return; var head = Ui.Label(title, 12, "SubText"); head.Margin = new Thickness(7, 10, 0, 2); all.Children.Add(head); var ticks = new System.Collections.Generic.List<TextBlock>();
            foreach (var d in devices)
            {
                var tick = Ui.Glyph(d.Current ? "\uE73E" : "", 12); tick.Width = 20; ticks.Add(tick);
                all.Children.Add(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { tick, new TextBlock { Text = d.Name, MaxWidth = 225, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, "Text") } }, () => { if (Audio.Use(d.Id)) foreach (var t in ticks) t.Text = t == tick ? "\uE73E" : ""; }, new Thickness(7, 5, 7, 5)));
            }
        }
        var apps = a.Apps();
        if (apps.Count > 0)
        {
            var head = Ui.Label("Apps", 12, "SubText"); head.Margin = new Thickness(7, 10, 0, 2); all.Children.Add(head); var rows = new StackPanel(); all.Children.Add(new ScrollViewer { MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = rows });
            foreach (var x in apps)
            {
                FrameworkElement pic; if (x.App != null) { var im = new Image { Width = 20, Height = 20 }; Fill(im, x.App); pic = im; } else pic = Centre(Ui.Glyph("\uE7F5", 15)); static TextBlock Centre(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; return t; }
                var off = Ui.Glyph("\uE74F", 10); off.HorizontalAlignment = HorizontalAlignment.Right; off.VerticalAlignment = VerticalAlignment.Bottom; void Show() { pic.Opacity = x.Muted ? 0.35 : 1; off.Visibility = x.Muted ? Visibility.Visible : Visibility.Collapsed; } Show();
                var mute = Ui.Button(new Grid { Width = 24, Children = { pic, off } }, () => { x.Muted = !x.Muted; Show(); }, new Thickness(5, 4, 5, 4)); mute.ToolTip = x.Name; System.Windows.Automation.AutomationProperties.SetName(mute, x.Name + ", " + L.T("Mute"));
                var name = Ui.Label("", 12); name.Text = x.Name; name.Width = 84; name.Margin = new Thickness(4, 0, 8, 0); var v = new Slider { Width = 116, Minimum = 0, Maximum = 100, Value = x.Level * 100, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center }; v.ValueChanged += (_, _) => x.Level = v.Value / 100; System.Windows.Automation.AutomationProperties.SetName(v, x.Name);
                rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { mute, name, v } });
            }
            async void Fill(Image im, AppEntry e) => im.Source = await Icons.GetAsync(e.ShellPath, e.Name, (int)(20 * VisualTreeHelper.GetDpi(this).DpiScaleX));
        }
        List("Output", a); var mic = new Audio(_ => { }, () => { }, true); List("Input", mic);
        if (mic.Available)
        {
            var level = new Slider { Width = 180, Minimum = 0, Maximum = 100, Value = mic.Level * 100, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center }; level.ValueChanged += (_, _) => mic.Level = level.Value / 100; System.Windows.Automation.AutomationProperties.SetName(level, L.T("Input"));
            TextBlock mark = null!; mark = Ui.Glyph(mic.Muted ? "\uF781" : "\uE720"); all.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { Ui.Button(mark, () => { mic.Muted = !mic.Muted; mark.Text = mic.Muted ? "\uF781" : "\uE720"; }), level } });
        }
        Popup(_volBox, all, mic.Dispose);
    }
    private void LayoutMenu(UIElement at)
    {
        int n = Native.GetKeyboardLayoutList(0, null); var all = new IntPtr[n]; n = Native.GetKeyboardLayoutList(n, all); var target = _app.Tracker.Foreground; var now = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(target, out _)); var m = new ContextMenu();
        foreach (var k in all.Take(n))
        {
            string name; try { name = System.Globalization.CultureInfo.GetCultureInfo((int)((long)k & 0xFFFF)).NativeName; } catch (ArgumentException) { name = $"{(long)k & 0xFFFF:X4}"; }
            m.Items.Add(Ui.Item(name, () => { Native.SetForegroundWindow(target); Native.PostMessageW(target, 0x50, IntPtr.Zero, k); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; t.Tick += (_, _) => { t.Stop(); Refresh(); }; t.Start(); }, true, k == now));
        }
        m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Keyboard settings", () => Shell.Open("ms-settings:regionlanguage"))); Ui.Open(this, m, at);
    }
    private async void MediaPopup(UIElement at)
    {
        var s = _app.Status; var (title, artist, cover) = await s.MediaDetails(); if (title.Length == 0 || _open) return;
        TextBlock Line(string t, double size, string color) => new TextBlock { Text = t, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center }.Themed(TextBlock.ForegroundProperty, color);
        var p = new StackPanel { Width = 220 }; var art = new Border { Width = 220, Height = 220, CornerRadius = Looks.R(10), Margin = new Thickness(0, 0, 0, 10) }; Popup? own = null; var open = Ui.Button(art, () => { s.MediaOpen(); if (own != null) own.IsOpen = false; }, new Thickness(0)); System.Windows.Automation.AutomationProperties.SetName(open, L.T("Open {0}", s.MediaName)); p.Children.Add(open); void Paint(ImageSource? c) { open.Visibility = c != null ? Visibility.Visible : Visibility.Collapsed; art.Background = c != null ? new ImageBrush(c) { Stretch = Stretch.UniformToFill } : null; } Paint(cover);
        var name = Line(title, 14, "Text"); name.FontWeight = FontWeights.SemiBold; p.Children.Add(name); var by = Line(artist, 12, "SubText"); p.Children.Add(by);
        DispatcherTimer? timer = null; Slider? slide = null; bool told = false, shut = false; int asked = 0;
        if (s.MediaPosition() is { } pos)
        {
            var bar = new Slider { Minimum = 0, Maximum = pos.Length, Value = pos.At, IsMoveToPointEnabled = true, Margin = new Thickness(0, 8, 0, 0) }; System.Windows.Automation.AutomationProperties.SetName(bar, title); slide = bar; bar.PreviewMouseLeftButtonUp += (_, _) => s.MediaSeek(bar.Value); bar.ValueChanged += (_, _) => { if (!told && !bar.IsMouseCaptureWithin && Mouse.LeftButton != MouseButtonState.Pressed) s.MediaSeek(bar.Value); /* with the keyboard */ }; p.Children.Add(bar);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; timer.Tick += (_, _) => { if (!bar.IsMouseCaptureWithin && s.MediaPosition() is { } x) { told = true; bar.Maximum = x.Length; bar.Value = x.At; told = false; } }; timer.Start(); // only while the pop-up is open
        }
        var play = Ui.Glyph(s.Playing ? "\uE769" : "\uE768", 18); var more = new MusicKeys(_app, new Thickness(7, 6, 7, 6), 5); void Mark() { Set(play, s.Playing ? "\uE769" : "\uE768"); more.Look(); } s.Changed += Mark; s.MediaChanged += Again;
        async void Again() { int turn = ++asked; var (t, a, c) = await s.MediaDetails(); if (shut || turn != asked || t.Length == 0) return; Set(name, t); Set(by, a); Paint(c); if (slide != null) System.Windows.Automation.AutomationProperties.SetName(slide, t); } // the next song
        p.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Children = { more.Shuffle, more.Back, Ui.Button(Ui.Glyph("\uE892", 16), () => s.Media(-1), new Thickness(8, 6, 8, 6)), Ui.Button(play, () => s.Media(0), new Thickness(8, 6, 8, 6)), Ui.Button(Ui.Glyph("\uE893", 16), () => s.Media(1), new Thickness(8, 6, 8, 6)), more.On, more.Repeat } });
        own = Popup(at, p, () => { shut = true; timer?.Stop(); s.Changed -= Mark; s.MediaChanged -= Again; });
    }
    private void AppMenu(UIElement at)
    {
        if (_app.Tracker.ActiveApp is not { } app) return;
        var h = _app.Tracker.Foreground; var w = new Win(h, app); var m = new ContextMenu();
        m.Items.Add(Ui.Item("New window", () => { _app.Starting(app, _mon.Handle); app.Launch(); })); m.Items.Add(Ui.Item("Minimize", w.Minimize)); if (_app.Tracker.Windows.Contains(w)) { m.Items.Add(Ui.Item("Keep on top", () => OnTop.Toggle(_app, w), true, OnTop.Is(h))); if (_app.Settings.Stage) m.Items.Add(Ui.Item("Keep in every stage", () => _app.Stay.Toggle(w), true, _app.Stay.Has(h))); m.Items.Add(Ui.Item("Pin a small picture of it", () => _app.Pinned.Toggle(w), true, _app.Pinned.Has(h)));
            if (_app.Settings.OwnPlaces.Count == 0) m.Items.Add(Ui.Item("Save this window's place…", () => OwnPlaces.Ask(_app))); else { var own = new MenuItem { Header = L.T("Your own places") }; foreach (var p in _app.Settings.OwnPlaces) own.Items.Add(Ui.Item(p.Name, () => _app.Snap.Run(p.Id))); own.Items.Add(new Separator()); own.Items.Add(Ui.Item("Save this window's place…", () => OwnPlaces.Ask(_app))); m.Items.Add(own); } } m.Items.Add(Ui.Item("Close", w.Close));
        Ui.Open(this, m, at);
    }
    private void SystemMenu(UIElement at)
    {
        var m = new ContextMenu();
        if (_app.Settings.Launchpad) m.Items.Add(Ui.Item("Launchpad", () => _app.ToggleLaunchpad(_mon))); m.Items.Add(Ui.Item("Pier settings…", _app.ShowSettings));
        m.Items.Add(new Separator());
        m.Items.Add(Ui.Item("About this PC", () => Shell.Open("ms-settings:about"))); m.Items.Add(Ui.Item("Windows settings", () => Shell.Open("ms-settings:"))); m.Items.Add(Ui.Item("Task Manager", () => Shell.Open("taskmgr.exe"))); m.Items.Add(Ui.Item("App store", () => Shell.Open("ms-windows-store:"))); m.Items.Add(new Separator());
        m.Items.Add(Ui.Item("Sleep", () => Native.SetSuspendState(false, false, false))); m.Items.Add(Ui.Item("Hibernate…", () => { if (MessageBox.Show(L.T("Hibernate now?"), "Pier", MessageBoxButton.OKCancel) == MessageBoxResult.OK) Native.SetSuspendState(true, false, false); }));
        m.Items.Add(Ui.Item("Lock", () => Native.LockWorkStation()));
        m.Items.Add(Ui.Item("Sign out…", () => Ask("Sign out now?", "/l")));
        m.Items.Add(Ui.Item("Restart…", () => Ask("Restart this PC now?", "/r /t 0")));
        m.Items.Add(Ui.Item("Shut down…", () => Ask("Shut down this PC now?", "/s /t 0")));
        m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Quit Pier", _app.Shutdown));
        Ui.Open(this, m, at);
    }
    private static void Ask(string q, string args)
    {
        if (MessageBox.Show(L.T(q) + " " + L.T("Unsaved work may be lost."), "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK)
            Shell.Open(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args);
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); if (!e.Cancel) Ui.CloseOwned(_hwnd); }
    protected override void OnClosed(EventArgs e) { _app.Status.Changed -= Refresh; _app.Status.Metered -= Meter; _app.Focus.Changed -= ShowFocus; _app.Well.Changed -= ShowTime; _app.Awake.Changed -= ShowAwake; _tint?.Dispose(); _glass?.Dispose(); _bar.Release(); _hide.Stop(); CompositionTarget.Rendering -= Follow; base.OnClosed(e); }
}

/// <summary>
/// Gives the top bar the colour of the maximized window below it. Windows itself stretches a thin line from the top of that window
/// across the bar, live, so Pier never sees the pixels.
/// </summary>
internal sealed class BarTint : IDisposable
{
    private readonly HwndSource _src; private readonly IntPtr _above; private IntPtr _thumb, _window; private bool _shown, _gone;
    /// <summary>Did the window tell Windows that it is dark?</summary>
    public bool Dark { get; private set; }
    /// <summary>above: the window it lies just beneath. That is the bar's glass if there is one, which softens the edges of tabs and buttons in the colour.</summary>
    public BarTint(IntPtr above)
    {
        _above = above; _src = new HwndSource(new HwndSourceParameters("Pier Tint") { Width = 1, Height = 1, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000) }); Layer.ClickThrough(_src);
    }
    /// <summary>visibleTop: where the window begins on the screen. The edge that Windows keeps outside the screen is skipped.</summary>
    public bool Follow(IntPtr window, Native.RECT bar, int visibleTop)
    {
        if (_gone || !Native.GetWindowRect(window, out var w)) return false;
        if (window != _window) { Drop(); if (Native.DwmRegisterThumbnail(_src.Handle, window, out _thumb) != 0) { _thumb = IntPtr.Zero; return false; } _window = window; }
        Dark = Native.DwmGetWindowAttribute(window, 20, out int dark, 4) == 0 && dark != 0; Native.DwmQueryThumbnailSourceSize(_thumb, out var size); if (size.W < 1 || size.H < 60) return false;
        int skip = Math.Clamp(visibleTop - w.Top, 0, 40), side = Math.Clamp(bar.Left - w.Left, 0, 40);
        var p = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Opacity = 255, Visible = true, Dest = new Native.RECT { Left = 0, Top = 0, Right = bar.Width, Bottom = bar.Height }, Source = new Native.RECT { Left = side, Right = size.W - side, Top = skip + 2, Bottom = skip + 4 } };
        if (Native.DwmUpdateThumbnailProperties(_thumb, ref p) != 0) return false;
        Native.SetWindowPos(_src.Handle, _above, bar.Left, bar.Top, bar.Width, bar.Height, Native.SWP_NOACTIVATE | 0x40); _shown = true; return true;
    }
    public void Hide() { if (_gone || !_shown) return; _shown = false; Native.ShowWindow(_src.Handle, 0); Drop(); }
    private void Drop() { if (_thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(_thumb); _thumb = _window = IntPtr.Zero; }
    public void Dispose() { if (_gone) return; Drop(); _gone = true; _src.Dispose(); }
}
