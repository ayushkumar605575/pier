using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>What the island has to tell. It outlives the window, which is made anew whenever settings or screens change.</summary>
internal sealed partial class IslandState : IDisposable
{
    public sealed record Brief(string Glyph, string Text, double? Value, Action? Click, bool Warn, News.Item? From = null, Hints.Hint? Hint = null, Clip? Clip = null, IReadOnlyList<InUse.Use>? Uses = null);
    private readonly App _app; private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(2.5) }, _away = new() { Interval = TimeSpan.FromMilliseconds(150) }, _drag = new() { Interval = TimeSpan.FromSeconds(1) }, _brief = new(), _rest = new() { Interval = TimeSpan.FromSeconds(60) }, _gap = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private bool _rested = true, _playing, _plugged, _demo; private int _percent, _load; private string _song = ""; private List<string> _using = new(); private string _net = ""; private bool _vpn; private Downloads? _downloads; private List<Downloads.Item>? _demoLoads; private DayNote? _hidden; private IntPtr _dragged;

    public event Action? Changed;
    /// <summary>Something short, such as the volume. It goes by itself.</summary>
    public Brief? Now { get; private set; }
    /// <summary>Reminders. They stay until clicked.</summary>
    public List<(string Glyph, string Text)> Stays { get; } = new();
    public bool HasMusic { get; private set; }
    /// <summary>Paused for a while: only its picture is left, after everything else.</summary>
    public bool Rests => _rested && !_demo; public bool Playing => _demo || _app.Status.Playing;
    /// <summary>The sign for camera, microphone and location (Privacy.cs).</summary>
    public bool HasUse => _app.Settings.Island && _app.Status.Signs; private string _look = "";
    public bool HasTimer => _app.Settings.IslandTimer && _app.Focus.Running;
    public string Title { get; private set; } = ""; public string Artist { get; private set; } = ""; private ImageSource? _cover; public ImageSource? Cover { get => _cover; private set { if (_cover == value) return; _cover = value; Tint = Looks.On ? Looks.Tint(value) : null; } }
    /// <summary>The colour of the cover, worked out once for each song, and only for the look that shows it.</summary>
    public Color? Tint { get; private set; }
    public List<Downloads.Item>? Loads => _demoLoads ?? _downloads?.Items;
    public (DateTime At, DayNote Note)? Next { get; private set; }
    /// <summary>What the user's own programs report.</summary>
    public List<Signals.Item>? Jobs => _demoJobs ?? ((_works is { Items.Count: > 0 } || _app.Awaited.Any()) && (_works?.Items ?? new()) is var w ? (_signals?.Items ?? new()).Concat(w).Concat(_app.Awaited).Where(i => i.State != "info").OrderBy(i => i.State switch { "wait" => 0, "fail" => 1, "done" => 2, "busy" => 3, _ => 4 }).ToList() : _signals?.Items.Where(i => i.State != "info").ToList()); private Signals? _signals; private Works? _works; private List<Signals.Item>? _demoJobs;
    /// <summary>What only informs, such as how much of a plan is used. Its sign shows the one that is fullest.</summary>
    public List<Signals.Item> Levels => _demoLevels ?? _signals?.Items.Where(i => i.State == "info").ToList() ?? new(); public Signals.Item? Fullest => Levels.MaxBy(i => i.Progress ?? 0); private List<Signals.Item>? _demoLevels;
    public void OpenJob(Signals.Item i) { if (i.Name.StartsWith(Waits.Key)) _app.Waits.Open(i); else if (i.Name.StartsWith(Works.Key)) _works?.Open(i); else _signals?.Open(i); }
    public void DropJob(Signals.Item i) { if (i.Name.StartsWith(Waits.Key)) _app.Waits.Hide(i); else if (i.Name.StartsWith(Works.Key)) _works?.Drop(i); else _signals?.Drop(i); }
    /// <summary>A program told the taskbar how far it is.</summary>
    internal void Work(IntPtr h, int state, double value) => _works?.Got(h, state, value);
    /// <summary>This program already tells more by itself, in a file of its own (Signals.cs).</summary>
    internal bool Told(string exe) => _signals?.Items.Any(i => i.State != "info" && i.App.Equals(exe, StringComparison.OrdinalIgnoreCase)) == true;
    /// <summary>Other apps' notifications, if the user wants them here.</summary>
    public News? News { get; private set; } private List<News.Item>? _demoNews;
    public List<News.Item> Waiting => _demoNews ?? News?.Items ?? new(); public int Unread => _demoNews?.Count ?? News?.Count ?? 0;
    /// <summary>Do Not Disturb is on, and the user wants to see that here.</summary>
    public bool Quiet => News?.Quiet == true && _app.Settings.NotifyQuiet;
    /// <summary>Not over a full-screen app: it waits in the list then.</summary>
    private void Arrived(News.Item i) { string text = i.Name.Length > 0 && i.Name != i.Title ? $"{i.Name}  ·  {i.Title}" : i.Title; Show(new Brief("\uEA8F", _app.Settings.NotifyText && i.Text.Length > 0 ? $"{text}: {i.Text}" : text, null, () => News?.Open(i), false, i), Code(i) != null ? 12000 : 6000); }
    /// <summary>The sign-in code in a notification, if the user wants a button for it. It is looked for again each time and never kept.</summary>
    public string? Code(News.Item i) => _app.Settings.NotifyCodes ? OneTime.Find(i.Title, i.Text) : null;
    /// <summary>Copies it. It goes into no clipboard history, and the notification has done its work.</summary>
    public async void CopyCode(News.Item i)
    {
        if (Code(i) is not { } code) return; bool done = _demoNews != null || await _app.CopySecret(code); if (done) News?.Drop(i); if (Now?.From == i) Dismiss(); Osd.Message(done ? "\uE8C8" : "\uE783", L.T(done ? "Copied. Paste it with Ctrl+V." : "Another program is using the clipboard. Try again."), null);
    }
    /// <summary>Everything that is going on, the most pressing first.</summary>
    public List<string> Items()
    {
        var all = new List<string>(); bool job = Jobs is { Count: > 0 }, asks = job && Jobs![0].State != "busy"; if (asks) all.Add("job"); bool use = HasUse, used = use && _app.Status.Using.Count > 0; if (used) all.Add("use"); if (HasTimer) all.Add("timer"); if (Calm != null) all.Add("calm"); if (_app.Watch.On) all.Add("watch"); if (job && !asks) all.Add("job"); if (Loads is { Count: > 0 }) all.Add("down"); if (Meet is { } meet) { if (meet.Start - DateTime.Now < TimeSpan.FromMinutes(5)) all.Insert(0, "meet"); else all.Add("meet"); } if (Next != null) all.Add("next"); bool bell = Quiet || Unread > 0, first = Quiet && Unread > 0; if (first) all.Add("bell"); if (HasMusic && !Rests) all.Add("music"); if (bell && !first) all.Add("bell"); if (HasClips && (Asked || Recent && !ClipOffered)) all.Add("clips"); if (_app.Settings.IslandTodo && Todo.All.Count > 0) all.Add("todo"); if (_app.Settings.IslandShelf && Shelf.Any) all.Add("shelf"); if (HasMusic && Rests) all.Add("music"); if (use && !used) all.Add("use"); if (Levels.Count > 0) all.Add("used");
        if (Fitting is { } f && (f.Clip != null ? !Asked : !HasMusic)) all.Insert(Math.Min(1, all.Count), "offer"); return all; // a player that is known already has its own place
    }
    /// <summary>A break from focus, focus at set times, or bedtime mode: what the pill says, what it is, and how to end it.</summary>
    public (string Glyph, string Text, string Title, string End, Action Stop)? Calm
    {
        get
        {
            var w = _app.Well; var now = DateTime.Now; if (!_app.Settings.IslandCalm) return null;
            if (w.PauseUntil is { } p && p > now) return (Wellbeing.FocusGlyph, Wellbeing.Text(Math.Ceiling((p - now).TotalMinutes) * 60), "Break from focus", "End", w.EndRest);
            if (w.FocusUntil(now) is { } f) return (Wellbeing.FocusGlyph, f.ToString("t"), "Focus", "End", w.SkipFocus);
            return w.BedOn ? (Wellbeing.BedGlyph, w.BedUntil?.ToString("t") ?? "", "Bedtime mode", "Turn off", w.ToggleBed) : null;
        }
    }
    /// <summary>Counts up when a song starts, so the window knows when to move the little bars.</summary>
    public int Starts { get; private set; }

    public IslandState(App app)
    {
        _app = app; var p = Power.Read(); _plugged = p.Charging; _percent = p.Percent; _playing = app.Status.Playing;
        _brief.Tick += (_, _) => { if (Now?.Click != null && _app.IslandReading) return; Dismiss(); }; // one that can be clicked waits for the pointer to leave
        _rest.Tick += (_, _) => { if (_app.IslandHeld) return; _rest.Stop(); _rested = true; Tell(); };
        _gap.Tick += (_, _) => { _gap.Stop(); Music(true); };
        app.Status.Changed += OnStatus; app.Status.MediaChanged += LoadSoon; app.Focus.Changed += Tell; app.Well.Changed += Tell; Music();
        app.Watch.Changed += Tell; app.Status.Minute += Look; Notes.Changed += Look; Appointments.Changed += Look; Shelf.Changed += Tell; Todo.Changed += Tell; _net = app.Status.NetText; _vpn = app.Status.Vpn;
        _settle.Tick += (_, _) => { _settle.Stop(); Network(); }; _away.Tick += (_, _) => { _away.Stop(); if (Hovered) { Hovered = false; Tell(); } };
        _let = OnLet; _drag.Tick += (_, _) => { if (Native.IsWindowVisible(_dragged)) _unseen = 0; else if (_holder == IntPtr.Zero || ++_unseen >= Unseen) Offer(false); }; // in case its end wasn't reported
    }
    private void Tell() => Changed?.Invoke();
    internal void Told() => Tell();

    /// <summary>What fits the app in front (Offers.cs), and whether it has just come up.</summary>
    public Offers.Offer? Fitting => _demoOffer ?? _app.Offers?.Now; public bool Pops => _demoOffer != null ? _demoPops : _app.Offers?.Fresh == true; private Offers.Offer? _demoOffer; private bool _demoPops;

    // ---- what other parts of Pier report -------------------------------------------------------------------

    /// <summary>These return false if the island can't show it now; the caller then uses the ordinary pop-up.</summary>
    public bool Level(string glyph, double value) => Show(new Brief(glyph, $"{Math.Round(Math.Clamp(value, 0, 1) * 100)}%", Math.Clamp(value, 0, 1), null, false), 1400);
    public bool Message(string glyph, string text, Action? click, bool warn = false, int ms = 4500) => Show(new Brief(glyph, text, null, click, warn), ms);
    /// <summary>A suggestion with buttons (Hints.cs). An open island doesn't change under the pointer: there it is a line that means its first button.</summary>
    public bool Suggest(Hints.Hint h) => Show(new Brief(h.Glyph, h.Text, null, h.Yes[0].Do, false, null, h), 12000);
    private bool Show(Brief b, int ms)
    {
        if (!_app.IslandReady || Stays.Count > 0 || Holds) return false;
        Now = b; _brief.Stop(); _brief.Interval = TimeSpan.FromMilliseconds(ms); _brief.Start(); Tell(); return true;
    }
    public bool Stay(string glyph, string text)
    {
        if (!_app.IslandReady || Holds) return false;
        _brief.Stop(); Now = null; Stays.Add((glyph, text)); Tell(); return true;
    }
    public void Dismiss() { _brief.Stop(); Now = null; Tell(); }
    public void DismissStays() { Stays.Clear(); Tell(); }

    // ---- what Windows reports ------------------------------------------------------------------------------

    private void OnStatus()
    {
        Music(); var p = Power.Read(); var st = _app.Status; string look = HasUse ? Uses.Look(st) + "|" + string.Join("|", st.Using.Select(u => u.App)) + Talk.Time(st) : ""; if (look != _look) { _look = look; Tell(); }
        if (p.HasBattery)
        {
            bool turned = p.Charging != _plugged; int was = _percent; _plugged = p.Charging; _percent = p.Percent;
            if (p.Charging && !turned && was < 100 && p.Percent == 100) Message("\uE83E", L.T("Battery full"), null);
            if (turned) Message(p.Charging ? "\uE83E" : "\uE83F", $"{L.T(p.Charging ? "Plugged in" : "On battery")}  ·  {p.Percent}%", null);
            else if (!p.Charging && (was > 20 && p.Percent <= 20 || was > 10 && p.Percent <= 10)) { string low = $"{L.T("Battery low")}  ·  {p.Percent}%"; if (_app.Settings.Island) Osd.Message("\uE851", low, null, true); } // also over a full-screen app
        }
        var now = st.Using.Where(u => u.Kind != InUse.Place).ToList(); var fresh = now.Find(u => !_using.Contains(u.Kind + u.App)); _using = now.Select(u => u.Kind + u.App).ToList(); // the location is only a sign, without a word
        if (fresh != null) Begin(now.Where(u => u.App == fresh.App).ToList());

        if (_app.Settings.IslandNetwork && (_app.Status.NetText != _net || _app.Status.Vpn != _vpn)) { if (!_settle.IsEnabled) _settle.Start(); } // a network that changes goes through several states
    }
    /// <summary>An app begins to use the camera or microphone.</summary>
    private void Begin(List<InUse.Use> all) => Show(new Brief(InUse.Kinds.First(k => k.Key == Uses.Order(all).First()).Glyph, $"{all[0].Name}  ·  {Uses.Does(all)}", null, null, true, Uses: all), 5000);
    private void Network()
    {
        string net = _app.Status.NetText; bool vpn = _app.Status.Vpn, other = vpn != _vpn; if (net == _net && !other || net.Length == 0) return; _net = net; _vpn = vpn;
        if (other) Message("\uE705", L.T(vpn ? "VPN connected" : "VPN disconnected"), null); else Message(_app.Status.NetGlyph, L.T(net == "Not connected" ? "No network" : net == "Connected" ? "Network connected" : net), null);
    }

    /// <summary>Is a reminder near? Asked once a minute, and when a note changes.</summary>
    private void Look()
    {
        var next = _app.Settings.Island && _app.Settings.IslandNext ? Notes.Next(TimeSpan.FromMinutes(30), _hidden) : null; bool meet = LookMeet(); if (next == null && Next == null && !meet) return; Next = next; Tell();
    }
    public void HideNext() { _hidden = Next?.Note; Next = null; Look(); Tell(); }

    // ---- files being dragged -------------------------------------------------------------------------------

    /// <summary>A file is being dragged and could be dropped here.</summary>
    public bool Offered => _offered || Hovered; private bool _offered; public bool Hovered { get; private set; }
    /// <summary>A file is on its way out of the shelf.</summary>
    public bool Taking { get; set; }
    /// <summary>Windows shows the picture of what is dragged in a window of its own. Coming from Explorer or the desktop, it is a file. Over a window that takes no files the picture
    /// goes, and over the next one that does there is a new one, so its end says nothing about the drag. That is over when the program it comes from lets go of the mouse.</summary>
    public void DragSeen(IntPtr h)
    {
        if (!_app.Settings.Island || !_app.Settings.IslandShelf || Taking || Native.Class(h) != "SysDragImage") return; if (_offered) { _dragged = h; _unseen = 0; return; }
        if (Native.Class(_app.Tracker.Foreground) is not ("CabinetWClass" or "Progman" or "WorkerW")) return;
        _dragged = h; _unseen = 0; Offer(true); _drag.Start(); uint thread = Native.GetWindowThreadProcessId(h, out _); if (thread != 0) _holder = Native.ListenThread(0x0009, _let, thread);
    }
    public void DragGone(IntPtr h) { if (_offered && h == _dragged && _holder == IntPtr.Zero) Offer(false); }
    /// <summary>The mouse was let go: dropped somewhere, or given up with Esc.</summary>
    private void OnLet(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time) { if (_offered && hook == _holder) Offer(false); }
    private readonly Native.WinEventProc _let; private IntPtr _holder; private int _unseen; private const int Unseen = 20;
    private void Unhold() { if (_holder != IntPtr.Zero) Native.UnhookWinEvent(_holder); _holder = IntPtr.Zero; }
    internal void Offer(bool on) { _drag.Stop(); Unhold(); if (_offered == on) return; _offered = on; Tell(); }
    /// <summary>Which half a dragged file is over: the shelf, or the question who uses it.</summary>
    public bool Asks { get; private set; } public void Aim(bool asks) { if (Asks == asks) return; Asks = asks; if (Hovered) Tell(); }
    /// <summary>The last file was dropped on the question, so the shelf needn't open.</summary>
    public bool Questioned { get; private set; }
    public void Hover(bool on) { _away.Stop(); if (!on) _away.Start(); else if (!Hovered) { Hovered = true; Tell(); } } // moving over a window's parts counts as leaving and coming again
    public void DropDone(bool asked) { _away.Stop(); _drag.Stop(); Unhold(); _offered = Hovered = Asks = false; Questioned = asked; Tell(); }

    /// <summary>Music that was paused for a minute makes room: only its small picture stays, so that it can be continued here. It doesn't go back to the top bar.</summary>
    private Player.Able? _able;
    private void Music(bool sure = false)
    {
        if (_demo) return; var s = _app.Status; bool playing = s.Playing;
        if (s.MediaTitle.Length > 0) _gap.Stop(); else if (HasMusic && !sure && _app.Settings.Island && _app.Settings.IslandMusic) { if (!_gap.IsEnabled) _gap.Start(); return; } // between two songs a player has none for a moment
        if (playing) { _rest.Stop(); _rested = false; } else if (_playing && !_rested) { _rest.Stop(); _rest.Start(); }
        bool has = _app.Settings.Island && _app.Settings.IslandMusic && s.MediaTitle.Length > 0, song = s.MediaTitle != _song;
        var able = s.MediaAble; bool more = able != _able; _able = able; if (has == HasMusic && !song && playing == _playing) { if (more && has) Tell(); return; } // shuffle or repeat
        if (playing && (song || !_playing)) Starts++;
        bool load = has && (song || !HasMusic); HasMusic = has; _playing = playing; _song = s.MediaTitle;
        if (load) { (Title, Artist) = (_song, ""); LoadSoon(); } else if (!has) { _load++; Title = Artist = ""; Cover = null; } // lets go of the picture
        Tell();
    }
    /// <summary>Players report a new song in several steps, the picture last. This waits for the end of them.</summary>
    private async void LoadSoon()
    {
        if (!HasMusic || _demo) return; int mine = ++_load; await Task.Delay(200); if (mine != _load) return;
        var (title, artist, cover) = await _app.Status.MediaDetails(160); if (mine != _load || title.Length == 0) return;
        (Title, Artist, Cover) = (title, artist, cover); Tell();
    }

    /// <summary>After settings changed or the windows were made anew.</summary>
    public void Refresh()
    {
        if (!_app.Settings.Island) { _brief.Stop(); Now = null; foreach (var (glyph, text) in Stays) Osd.StayBelow(glyph, text); Stays.Clear(); }
        bool watch = _app.Settings.Island && _app.Settings.IslandDownloads; if (watch) _downloads ??= new Downloads(Tell); else { _downloads?.Dispose(); _downloads = null; }
        if (_app.Settings.Island && _app.Settings.IslandSignals) _signals ??= new Signals(_app, Tell); else { _signals?.Dispose(); _signals = null; }
        if (_app.Settings.Island && _app.Settings.IslandWork && _app.Settings.HideTaskbar && !_app.Posing) _works ??= new Works(_app, Tell); else { _works?.Dispose(); _works = null; }
        if (_app.Settings.Island && _app.Settings.IslandNotify && !_app.Posing) { if (News == null) News = new News(_app, Tell, Arrived); else News.Apply(); } else { News?.Dispose(); News = null; if (!_app.Posing) Banners.Restore(_app.Settings); }
        if (Reading != null && !Actions.On(_app.Settings, "prompter")) EndPrompt(); if (Mirror != null) if (Actions.On(_app.Settings, "mirror")) Mirror.Reads = _app.Settings.MirrorCodes; else EndMirror();
        if (!_app.Settings.Island) _app.Watch.Stop(); if (!_app.Settings.IslandNetwork || !_app.Settings.Island) { _settle.Stop(); } if (!_settle.IsEnabled) { _net = _app.Status.NetText; _vpn = _app.Status.Vpn; }
        Look(); Music(); Tell();
    }
    /// <summary>Made-up music, for pictures and measurements.</summary>
    internal void Demo() { _demo = HasMusic = true; _load++; Cover = null; Title = "Clair de Lune"; Artist = "Claude Debussy"; Starts++; Tell(); }
    /// <summary>A made-up copy, for pictures only.</summary>
    internal void DemoOffer(bool? pops)
    {
        _demoPops = pops == true; _demoOffer = pops == null ? null : new Offers.Offer("clip", "\uE77F", L.T("Paste into {0}?", "Word"), "12 Harbour Street", new[] { (L.T("Paste"), (Action)(() => { })) }, new Clip { Text = "12 Harbour Street" }, true, ""); Tell();
    }
    internal void DismissHint() => Dismiss();
    /// <summary>The made-up notification with a code, as if it had just come.</summary>
    internal void DemoCode() => Arrived(_demoNews![0]);
    /// <summary>Made-up downloads, files and a reminder, for pictures only. Nothing of it is saved.</summary>
    internal void DemoMore(bool on)
    {
        _app.Status.DemoUse(on); _demoJobs = on ? new() { new("a", "Claude is waiting for you", null, "wait", "", default), new("b", "Building the installer", 64, "busy", "", default), new(Works.Key + "1", "7-Zip", 38, "busy", "", default) } : null; _demoLevels = on ? new() { new("c", "Claude, 5 h", 62, "info", "", default, DateTime.Today.AddHours(15)), new("d", "Claude, 7 d", 41, "info", "", default, DateTime.Today.AddDays(3).AddHours(9)) } : null;
        _demoNews = on ? new() { new(3, "", "Messages", "Example Bank", "482913 is your sign-in code. Never share it with anyone.", DateTime.Today.AddHours(9.1)), new(1, "Microsoft.Windows.Explorer", "Mail", "Anna", "Are you coming on Friday? We start at seven.", DateTime.Today.AddHours(9)), new(2, "", "Calendar", "Team meeting", "In 15 minutes, room 4", DateTime.Today.AddHours(8.75)) } : null;
        _demoLoads = on ? new() { new() { Name = "ubuntu-24.04.iso", Size = 1_834_000_000 }, new() { Name = "Holiday photos.zip", Size = 48_300_000 } } : null; Next = on ? (DateTime.Now.AddMinutes(10), new DayNote { Text = "Call the dentist" }) : null; Meet = on ? new Meeting("Weekly planning", DateTime.Now.AddMinutes(12.5), DateTime.Now.AddMinutes(42.5), false, "", Uri.UriSchemeHttps + "://teams.microsoft.com/l/demo") : null;
        if (on) Todo.Demo("Buy milk", "Water the plants", "Send the report", "Call the bank"); else Todo.Demo();
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows); Shelf.Demo(on ? new() { System.IO.Path.Combine(win, "notepad.exe"), System.IO.Path.Combine(win, "Web"), System.IO.Path.Combine(win, "win.ini"), System.IO.Path.Combine(win, "explorer.exe"), System.IO.Path.Combine(win, "regedit.exe") } : null, on && Splits ? Clips.Demo(_app).Items.Where(c => c.Text == null) : null); Tell();
    }
    public void Dispose() { Mirror?.Dispose(); Mirror = null; Appointments.Changed -= Look; _settle.Stop(); _away.Stop(); _drag.Stop(); Unhold(); _downloads?.Dispose(); _signals?.Dispose(); _works?.Dispose(); News?.Dispose(); _app.Watch.Changed -= Tell; _app.Status.Minute -= Look; Notes.Changed -= Look; Shelf.Changed -= Tell; _brief.Stop(); _rest.Stop(); _gap.Stop(); _recent?.Stop(); _load++; _app.Status.Changed -= OnStatus; _app.Status.MediaChanged -= LoadSoon; _app.Focus.Changed -= Tell; _app.Well.Changed -= Tell; }
}

/// <summary>
/// The island: a black pill at the top centre of the main screen, attached to its edge (or at rest free of it: IslandForm.cs). The pill is a single shape that a spring moves inside the window, so a frame
/// needs no layout. The window keeps its width and its top edge; only its height is set, once before and once after a movement. Clicks beside the pill pass through.
/// Frames are drawn only during movement, and with nothing to show the window is hidden.
/// </summary>
internal sealed partial class IslandWindow : Window
{
    private sealed class View { public string Key = ""; /* how it arrives, if it is news (Arriving.cs) */ public Arriving? Enter; public FrameworkElement Root = null!; /* behind all of it, also behind the row that Switched adds */ public Border? Behind; public Action Fill = () => { }; public Action? Second; public Size Size; public readonly ScaleTransform Zoom = new(); }

    /// <summary>One of the other things that are going on, beside the pill: a sign, or further out only a black dot. Pointing at it opens it.</summary>
    private sealed class Spot
    {
        public Knob Box = null!; public readonly ScaleTransform Zoom = new(); public readonly TranslateTransform At = new(); public Spring Size; public string Item = ""; public object? Look; public bool Dot; public int Side; public double Wide;
        public Rect Place(double low) => new(At.X, 0, Wide, low);
    }

    private const double Wide = 460, Tall = 350; private static double Radius => Looks.On ? 28 : 24;
    private readonly App _app; private readonly IslandState _state; private Native.MonitorInfo _mon; private TopBarWindow? _bar; private readonly IntPtr _hwnd;
    private readonly Canvas _root = new() { Width = Wide, Height = Tall, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, _inside = new() { Width = Wide, Height = Tall };
    private readonly RectangleGeometry _shape = new(); private readonly Path _body = new(); private readonly Spot[] _spots = new Spot[4];
    private readonly DispatcherTimer _enter = new() { Interval = TimeSpan.FromMilliseconds(140) }, _leave = new() { Interval = TimeSpan.FromMilliseconds(320) }, _second = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _tidy = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(8) }; private bool _used; private int _moves;
    private readonly Pacer _pacer; private bool _ticking, _allowed = true, _closed, _over, _open; private string? _pick; private List<string> _others = new(), _items = new(); private Point? _press; private bool _down, _sliding; private Rect _was; /* where it was when it became smaller under the pointer; until the pointer leaves that place too, it stays open */ private long _wasAt; private int _swiped; private long _swipeAt;
    private Spring _w, _h, _side; private double _mix = 1; private long _last, _beatUntil; private View? _view, _old; private Beat? _beat; private int _starts;
    private double _low; // height of the resting pill

    internal IslandWindow(App app, Native.MonitorInfo mon, TopBarWindow? bar)
    {
        _app = app; _state = app.Island; _mon = mon; _form = app.Settings.IslandShape; _idle = app.Settings.IslandIdle; _starts = _state.Starts; _pacer = new Pacer(Tick);
        Title = "Pier Island"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        Paint();
        _inside.Clip = _shape; var rim = new Path { Data = _brim, Fill = Faint }; _body.Data = _shape; _body.Themed(System.Windows.Shapes.Shape.FillProperty, "Island"); foreach (var e in new UIElement[] { rim, _petals, _body, _inside }) { _root.Children.Add(e); e.MouseEnter += (_, _) => { if (!_open) _pick = null; }; /* the pointer went on from a sign to the pill */ } Content = _root;
        for (int i = 0; i < _spots.Length; i++) // the first beside the pill on the right, the second on the left, then a dot on each side
        {
            var s = _spots[i] = new Spot { Dot = i > 1, Side = i % 2 == 0 ? 1 : -1 }; s.Box = new Knob(() => { _pick = s.Item; _open = true; Decide(); _wasAt = Environment.TickCount64 + 8000; _leave.Start(); /* pressed by Narrator: no pointer will leave it */ }) { Background = Faint, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new TransformGroup { Children = { s.Zoom, s.At } }, Visibility = Visibility.Collapsed };
            s.Box.MouseEnter += (_, _) => { if (!_open) _pick = s.Item; }; _root.Children.Add(s.Box);
        }
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd); Belong(bar);
        _enter.Tick += (_, _) => { if (Told) return; _enter.Stop(); Unfold(); }; // a message stays where it is while the pointer goes to click it
        _leave.Tick += (_, _) => { if (IsMouseCaptureWithin || _menu?.IsOpen == true) return; if (_open && In(_was)) { _wasAt = Environment.TickCount64; return; } if (Environment.TickCount64 - _wasAt < 500) return; /* on its way from a sign to what opened */ _was = default; _leave.Stop(); Unask(false); _over = _open = false; _pick = null; Todo.Tidy(); Decide(); _bar?.LetGo(); };
        _second.Tick += (_, _) => _view?.Second?.Invoke();
        _tidy.Tick += (_, _) => { _tidy.Stop(); _used = false; _moves = 0; App.Tidy(); }; // what the open island used, or several movements, once it has been still for a while
        Shelf.Accept(this, app); AddHandler(DropEvent, new DragEventHandler((_, _) => { if (Shelf.All.Count == 0 || _state.Questioned) return; _pick = "shelf"; Decide(); _leave.Stop(); _leave.Start(); }), true);
        System.Windows.Interop.HwndSource.FromHwnd(_hwnd)!.AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool done) => { if (m == 0x20E) { done = true; Swipe((short)((long)w >> 16)); } return IntPtr.Zero; });
        MouseDown += (_, _) => { _down = true; if (Mouse.Captured == null) Mouse.Capture(this, CaptureMode.SubTree); }; // while a button is held, Windows doesn't report that the pointer left, and a quick drag is gone before its first move
        MouseLeftButtonDown += (_, e) => _press = _state.HasMusic && _view?.Key is not ("shelf+" or "offer+" or "offer!" or "clips+" or "clip" or "prompt" or "mirror") ? e.GetPosition(this) : null; // beside a file, a drag means the file
        MouseMove += (_, e) => { if (_press is not { } from) return; if (e.LeftButton != MouseButtonState.Pressed) { _press = null; return; } double by = e.GetPosition(this).X - from.X; if (!_sliding && Math.Abs(by) > 8) _sliding = CaptureMouse(); if (_sliding) { _side.At = _side.To = Math.Clamp(by * 0.35, -18, 18); _side.V = 0; Draw(); } };
        LostMouseCapture += (_, e) => { if (e.OriginalSource != this || !_sliding) return; _sliding = false; _side.To = 0; Wake(); };
        MouseLeftButtonUp += (_, e) => { var from = _press; _press = null; bool slid = _sliding; ReleaseMouseCapture(); if (slid) { double by = from is { } p ? e.GetPosition(this).X - p.X : 0; if (Math.Abs(by) >= 40) _app.Status.Media(by < 0 ? 1 : -1); return; } if (On(e) && !Within<Slider>(e.OriginalSource)) Press(); };
        MouseWheel += (_, e) => { if (_view?.Key == "prompt") { Turn(e.Delta); return; } if (_strip != null) { Scroll(e.Delta * -1.05); return; } var a = _app.Status.Audio; if (!a.Available) return; a.Level += e.Delta > 0 ? 0.02 : -0.02; if (!_app.Settings.Popups) _state.Level(Osd.Speaker(a), a.Level); };
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle && _state.HasMusic && On(e)) _app.Status.Media(0); };
        AddHandler(MouseUpEvent, new MouseButtonEventHandler((_, _) => { _down = false; ReleaseMouseCapture(); }), true); // after the others, which ask whether the click began here
        MouseRightButtonUp += (_, e) => { if (On(e)) Menu(); };
        _app.Status.Audio.Switched += Deaf; _state.Changed += Decide; _w.At = _w.To = _low * 2; Decide();
    }
    /// <summary>A click counts only if it began here and ends here.</summary>
    private bool On(MouseEventArgs e) => _down && InputHitTest(e.GetPosition(this)) != null;
    private static SolidColorBrush Ink(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    private static bool Within<T>(object? at) { for (var d = at as DependencyObject; d is Visual; d = VisualTreeHelper.GetParent(d)) if (d is T) return true; return false; }

    private void Belong(TopBarWindow? bar)
    {
        _bar = bar; _low = bar?.Pill ?? 28; _enter.Interval = TimeSpan.FromMilliseconds(_app.Settings.IslandOpens == "slow" ? 650 : 140); Grow(_low); foreach (var s in _spots) { s.Box.Width = s.Wide = s.Dot ? DotWide : _low; s.Box.Height = _low; s.Box.Child = null; } Native.SetWindowLongPtrW(_hwnd, -8, bar != null ? Ui.Handle(bar) : IntPtr.Zero); // an owned window always stays above its owner
    }

    /// <summary>The bar that goes along with the user leaves this screen or comes to it, while the island stays. It needn't move for that, unless it was made for no bar and is too high for one.</summary>
    internal void Lose(TopBarWindow bar) { if (_next is { } n && n.Bar == bar) _next = (n.Mon, null); if (_bar != bar) return; _bar = null; Native.SetWindowLongPtrW(_hwnd, -8, IntPtr.Zero); /* Windows would close it together with its owner */ }
    internal void Join(TopBarWindow bar) { if (_next != null || _low != bar.Pill) { MoveTo(_next?.Mon ?? _mon, bar); return; } _bar = bar; Native.SetWindowLongPtrW(_hwnd, -8, Ui.Handle(bar)); Decide(); }

    internal IntPtr Monitor => (_next?.Mon ?? _mon).Handle; internal double Scale => _mon.Scale;
    /// <summary>In use by the pointer.</summary>
    internal bool Held => IsVisible && _over;
    /// <summary>In use, and it would go with the bar. A top bar that hides by itself waits for it.</summary>
    internal bool NeedsBar => Held && !_app.Settings.IslandTop && Covers;
    /// <summary>A message is under the pointer, and may be about to be clicked.</summary>
    internal bool Reading => Held && Told;
    private bool Told => _view?.Key is "note" or "news" or "using" or "hint" or "offer!";
    internal bool Ready => _allowed && !_closed; internal bool Shows => Ready && !Quiet && !_state.Holds;
    /// <summary>Over the window in use, with no bar around it, only what is new or waiting is shown. Elsewhere the island stays when the bar hides.</summary>
    private bool Quiet => Aside || !_app.Settings.IslandTop && (_bar == null || _bar.Away) && Covers;
    /// <summary>The app in use, on this screen, is one in which the user doesn't want the island.</summary>
    private bool Aside => _app.Settings.IslandAway.Count > 0 && _app.Tracker.ActiveApp is { } a && _app.Settings.IslandAway.Contains(a.Id) && Native.MonitorFromWindow(_app.Tracker.Foreground, 2) == _mon.Handle;
    /// <summary>Another window came forward, perhaps one that is kept on top as well.</summary>
    internal void Raise() { if (IsVisible && !_closed && (_app.Settings.IslandTop || _state.Holds) && _menu?.IsOpen != true) Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 0x200 /* not its bar */); }
    private double Reach => _app.Settings.IslandSides ? 175 : 155; // from the middle to the end of the widest resting pill and what is beside it. Always the same, or the island would come and go with its own width
    /// <summary>The window in use reaches under the resting island: it is maximized, or placed at the top of the screen.</summary>
    private bool Covers
    {
        get
        {
            if (_app.Tracker.MaximizedOn(_mon.Handle)) return true; var h = _app.Tracker.Foreground; if (_app.Tracker.ActiveApp == null || !Native.IsWindow(h) || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return false;
            var r = Snapper.Frame(h); double mid = _mon.Bounds.Left + _mon.Bounds.Width / 2.0, by = Reach * _mon.Scale; return r.Left < mid + by && r.Right > mid - by && r.Top < _mon.Bounds.Top + _low * _mon.Scale && r.Bottom > _mon.Bounds.Top;
        }
    }

    /// <summary>How far it reaches to each side of the middle, with what is beside it, or where it is about to: the bar makes room for that (MakeRoom.cs). Not while it is only opened for a look, or the bar would move each time the pointer rests here.</summary>
    internal (double Left, double Right)? Takes { get; private set; }
    private void Take()
    {
        bool there = _allowed && _next == null && _h.To > 0; if (there && _open) return; double Side(int side) => _w.To / 2 + _spots.Where(s => s.Side == side && s.Size.To > 0).Select(s => 5 + (s.Dot ? _low + 4 : 0) + s.Wide).DefaultIfEmpty().Max();
        (double, double)? now = there ? (Side(-1), Side(1)) : null; if (now == Takes) return; Takes = now; _app.MakeRoom();
    }

    private (Native.MonitorInfo Mon, TopBarWindow? Bar)? _next;
    /// <summary>The island goes on at another screen: it shrinks away here and grows there. The window is kept, because a new one for each change would cost far more.</summary>
    internal void MoveTo(Native.MonitorInfo mon, TopBarWindow? bar) { if (_closed) return; _next = (mon, bar); Leave(); Decide(); if (!IsVisible) Arrive(); }
    private void Arrive()
    {
        if (_next is not { } to || _closed) return; _next = null; _mon = to.Mon; Belong(to.Bar); _tall = _low + 12; _w.To = _low * 2; _w.Rest(); _h.To = 0; _h.Rest(); foreach (var s in _spots) { s.Size.To = 0; s.Size.Rest(); } Place(); Place(); /* unseen; twice, because of the other scale */ Decide();
    }
    public void SetVisible(bool on) { if (on == _allowed) return; _allowed = on; if (on) Decide(); else { Take(); Stop(); Land(); Deaf(); _w.Rest(); _h.At = 0; _h.V = 0; Leave(); Hide(); Later(); Arrive(); } }
    private double _tall;
    /// <summary>Makes the window just high enough. Its picture in memory is as large as the window, so a resting island shouldn't keep a tall one.</summary>
    private void Fit(bool shrink) { double need = Math.Min(Tall, Math.Ceiling(Math.Max(shrink ? 0 : _h.At, _h.To) * 1.06 + 12)); if (need > _tall || shrink && need < _tall) { _tall = need; Place(); } }
    private void Place() { int w = (int)Math.Ceiling(Wide * _mon.Scale), h = (int)Math.Ceiling(_tall * _mon.Scale); Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, _mon.Bounds.Left + (_mon.Bounds.Width - w) / 2, _mon.Bounds.Top, w, h, Native.SWP_NOACTIVATE); }

    // ---- what to show --------------------------------------------------------------------------------------

    private string Choose()
    {
        _others.Clear(); if (_next != null) return ""; _items = _state.Items(); if (_state.Reading != null) return "prompt"; if (_state.Mirror != null || _state.Posed) return "mirror"; if (_open && _state.HasClips && (!_state.ClipOffered || _pick == "clips") && _items.Count > 0) { if (_pick == "clips") _items.Remove(_state.ClipOffered ? "offer" : ""); if (!_items.Contains("clips")) _items.Add("clips"); } if (_state.Stays.Count > 0) return "stay"; if (_state.Offered && !_state.Taking && (_state.Hovered || !Quiet)) return "drop"; bool open = _open && _items.Count > 0 && (!Quiet || _state.Taking || _state.Asked); if (_state.Now is { } now && !open) { string tells = now.Value != null ? "level" : now.Hint != null ? "hint" : now.From != null ? "news" : now.Uses != null ? "using" : now.Clip == null ? "note" : _state.Pops && _state.Fitting?.Clip == now.Clip ? "offer!" /* tells the same, and more */ : "clip"; if (tells == "clip" && !Quiet) { string about = _state.Shelved(now.Clip!) ? "shelf" : "clips"; _others.AddRange(_items.Where(i => i != about && (i != "music" || _state.Rests) && (i != "offer" || _state.Fitting?.Clip != now.Clip)).Take(_app.Settings.IslandSides ? _spots.Length : 1)); } /* what is beside the pill stays there; a song comes back after it */ return tells; } // an open island tells it in a line of its own, and keeps its shape
        if (_state.Pops && _state.Fitting != null && !open) return "offer!"; if (Quiet && !_state.Taking && !_state.Asked) return ""; if (_items.Count == 0) return _idle.Length == 0 ? "" : "idle"; /* with or without a top bar, as everything here */
        bool sides = _app.Settings.IslandSides; string? pick = _open || !_over ? _pick : null; /* what is pointed at changes its place only when it opens */
        if (_open && _pick == "offer" && !_items.Contains("offer") && _items.Contains("clips")) _pick = "clips"; /* it was accepted: the cards stay */ string main = pick != null && _items.Contains(pick) ? pick : sides ? !_state.Rests && _items.Contains("music") ? "music" : _items[0] : _open && _items.Contains("offer") ? "offer" : _open && _state.JustCopied is { } fresh && _items.Contains(fresh) ? fresh : _items[0]; /* who points at the island after copying something wants that */ if (_open) { _pick = main; return main + "+"; } // something new mustn't take its place under the pointer
        _others.AddRange(_items.Where(i => i != main).Take(sides ? _spots.Length : 1)); return main;
    }

    private const double DotWide = 12;
    /// <summary>The signs and dots beside the pill. One is drawn again only when it shows something else.</summary>
    private void Beside()
    {
        for (int i = 0; i < _spots.Length; i++)
        {
            var s = _spots[i]; string item = i < _others.Count ? _others[i] : ""; s.Size.To = item.Length > 0 ? 1 : 0; s.Box.IsHitTestVisible = item.Length > 0; if (item.Length == 0) continue;
            object? look = s.Dot ? null : item switch { "music" => _state.Cover, "clips" => _state.Newest, "bell" => (_state.Unread, _state.Quiet), "job" => (Sign(item), _state.Jobs?.FirstOrDefault()?.Progress), "used" => (Sign(item), _state.Fullest?.Progress), "use" => Uses.Look(_app.Status), _ => Sign(item) }; if (s.Box.Child != null && s.Item == item && Equals(s.Look, look)) continue; if (s.Item == item && item == "bell" && s.Look is ValueTuple<int, bool> had && _state.Unread > had.Item1 && _app.Settings.IslandLively) s.Size.V = 7; /* one more: it jumps a little */
            if (!_open && _pick != null && _pick == s.Item && s.Box.IsMouseOver) _pick = item; /* it changed under the pointer, just before it opens */ s.Item = item; s.Look = look; AutomationProperties.SetName(s.Box, Called(item));
            s.Box.Child = s.Dot ? new Ellipse { Width = 4, Height = 4 }.Themed(System.Windows.Shapes.Shape.FillProperty, "Island")
                : Signed(_form, _low, item == "music" ? Picture(_low - (_form == "u" ? 6 : 7), _low / 2) : Mark(item, _form == "flower" ? 11 : 12));
        }
    }
    private static readonly Brush Faint = Ink("#01000000"); // where nothing at all is drawn, Windows passes the pointer on to the window below. So the whole height beside a dot counts, and a sign that is drawn again doesn't lose the pointer

    /// <summary>Looks at the state again. Called whenever something changed; it moves only if there is a difference.</summary>
    internal void Decide()
    {
        if (_closed || !_allowed) return;
        string key = Choose(); if (_state.Asked && key != "clips+") { Unask(false); if (!_over) { _open = false; _pick = null; } key = Choose(); } /* a reminder or the mirror took the place of the cards: the keys go back at once */ bool plain = Power.Read().Saver || !SystemParameters.ClientAreaAnimation;
        if (key == "prompt" && _app.Settings.PromptHide) Unseen(true); else if (_view?.Key != "prompt" && _old == null || key == "prompt") Unseen(false); // before it is drawn, and until it has faded away
        bool other = key.Length == 0 && _h.To > 0; if (key.Length == 0) { _second.Stop(); _h.To = 0; _w.To = _low * 2; Beside(); }
        else
        {
            bool fresh = !IsVisible; if (fresh) { _w.At = _low * 2; _h.At = 0; _w.V = _h.V = 0; _tall = _low + 12; Show(); Place(); }
            if (_view?.Key != key)
            {
                if (key.EndsWith('+')) { _used = true; _tidy.Stop(); } if (_view?.Key == "bell+") Dispatcher.BeginInvoke(() => _state.News?.Seen());
                if (_old != null) _inside.Children.Remove(_old.Root); _old = _view; _strip = null; _roll = null; _view = Make(key); _view.Key = key; _mix = 0; _age = 0;
                _view.Root.RenderTransformOrigin = new Point(0.5, 0); _view.Root.RenderTransform = _view.Zoom; _view.Root.Opacity = 0; _inside.Children.Add(_view.Root); if (_old != null) _old.Root.IsHitTestVisible = false; other = true;
            }
            if (_said != _state.Now) { _said = _state.Now; if (_view.Enter != null) _age = 0; /* another message in the same place */ } _view.Fill(); if (_view.Enter != null && (plain || !_app.Settings.IslandLively)) _age = Arriving.Lasts; _view.Enter?.Move(_age, Rings, _mon.Scale); _view.Root.InvalidateMeasure(); _view.Root.Measure(new Size(Wide - 20, Tall - 20)); _view.Size = _view.Root.DesiredSize;
            double k = _mon.Scale; _view.Size.Width = (Wide * k - 2 * Math.Round((Wide - _view.Size.Width) * k / 2)) / k; // its edges, and so its signs, stand on whole pixels
            _w.To = Math.Max(_view.Size.Width, _low); _h.To = Math.Max(_view.Size.Height, _low); _nap.To = key == "idle" ? 1 : 0; _lift.To = key == "idle" ? _idle == "line" ? 0 : 1 : _h.To <= _low && Free(_view.Size.Width <= _low + 1) ? 1 : 0; if (fresh) { _lift.Rest(); _nap.Rest(); }
            if (_open && IsMouseOver && !In(new Rect((Wide - _w.To) / 2, 0, _w.To, _h.To))) { var all = _shape.Rect; if (_brim.Rect is { IsEmpty: false } edge) all.Union(edge); if (_was.Height > 0) all.Union(_was); /* while it moves this is asked again, and the signs are already going */ foreach (var s in _spots) if (s.Size.At > 0.5) all.Union(s.Place(_low)); _was = all; }
            Fit(false); Pace();
            Beside();
        }
        Take();
        if (_starts != _state.Starts) { _starts = _state.Starts; if (key == "music" && !plain) _beatUntil = Stopwatch.GetTimestamp() + 4 * Stopwatch.Frequency; }
        Listen(key == "music" && !plain);
        if (plain) { _w.Rest(); _h.Rest(); _lift.Rest(); _nap.Rest(); foreach (var s in _spots) s.Size.Rest(); _side.Rest(); _belt.Rest(); }
        if (_w.At != _w.To || _h.At != _h.To || _lift.At != _lift.To || _nap.At != _nap.To || _spots.Any(s => s.Size.At != s.Size.To) || _mix < 1 || Arrives || _beatUntil != 0 || Rolls || _strip != null && _belt.At != _belt.To) { if (other) Fly(); else Land(); Wake(); } else if (IsVisible) { Land(); Draw(); if (_h.To == 0) { Clear(); Hide(); } }
    }

    private double _age = Arriving.Lasts; private IslandState.Brief? _said; private bool Arrives => _view?.Enter != null && _age < Arriving.Lasts;
    /// <summary>What has come is a reminder, whose sign is a bell.</summary>
    private bool Rings => _view?.Key == "stay" ? _state.Stays.Count > 0 && _state.Stays[0].Glyph == Bell : _view?.Key == "note" && _state.Now?.Glyph == Bell;

    private void Press()
    {
        if (_view == null) return; _enter.Stop();
        switch (_view.Key)
        {
            case "stay": _state.DismissStays(); break;
            case "note": case "news": var click = _state.Now?.Click; _state.Dismiss(); click?.Invoke(); break;
            case "using": _pick = "use"; _open = true; _state.Dismiss(); break;
            case "prompt": if (_state.Reading is { Over: false } r) { r.Running = !r.Running; Decide(); } break;
            case "clip": Unfold(); break; case "idle": case "mirror": case "level": case "drop": case "hint": case "offer!": break;
            default: if (!_open) { _open = true; Decide(); } break; // at once, without the short wait. It closes when the pointer leaves
        }
    }
    private void Unfold() { if (_view?.Key == "idle") return; /* nothing to open */ if (_state.Now?.Clip is { } c) { if (_pick == null || !_others.Contains(_pick)) /* otherwise a sign beside the message was meant */ _pick = _state.Shelved(c) ? "shelf" : _state.ClipOffered ? "offer" : "clips"; _open = true; _state.Dismiss(); return; } _open = true; Decide(); }
    private ContextMenu? _menu; // the island waits for it: with nothing left to show it would hide, and its menu with it
    private void Menu()
    {
        var m = _menu = new ContextMenu(); m.Items.Add(Ui.Item("Pier settings…", () => { _app.ShowSettings(); _app.OpenSettings("Island"); }));
        if (_state.Now?.From is { App.Length: > 0 } from) { int at = 0; foreach (var x in Hushes(from)) m.Items.Insert(at++, x); m.Items.Insert(at, new Separator()); }
        if (_state.HasMusic && _view?.Key is "music" or "music+") { int at = 0; foreach (var x in _app.Status.MediaItems()) m.Items.Insert(at++, x); if (at > 0) m.Items.Insert(at, new Separator()); }
        if (_app.Tracker.ActiveApp is { IsProgram: true } used) m.Items.Add(Ui.Item(L.T("Hide it while I use {0}", used.Name), () => { if (!_app.Settings.IslandAway.Remove(used.Id)) _app.Settings.IslandAway.Add(used.Id); _app.ApplySettings(); }, true, _app.Settings.IslandAway.Contains(used.Id)));
        if (Shelf.Any) m.Items.Add(Ui.Item("Clear the shelf", Shelf.Clear)); foreach (var a in new[] { "stopwatch", "prompter", "mirror" }) if (Actions.On(_app.Settings, a)) m.Items.Add(Ui.Item(Actions.Names[a], () => Actions.Run(a))); m.Items.Add(Ui.Item("Hide the island", () => { _app.Settings.Island = false; _app.ApplySettings(); })); Ui.Open(this, m);
    }
    /// <summary>Sideways on a touchpad: the next or the previous song, once for each swipe.</summary>
    private void Swipe(int by)
    {
        if (_strip != null) { Scroll(by * 1.05); return; } if (!_state.HasMusic || _state.Holds) return; long now = Environment.TickCount64; if (now - _swipeAt > 250) _swiped = 0; _swipeAt = now; if (Math.Abs(_swiped) >= 1000) return; // the rest of a swipe that already counted
        _swiped += by; if (Math.Abs(_swiped) < 120) return; int way = Math.Sign(_swiped); _swiped = way * 1000; _app.Status.Media(way); _side.V = -way * 420; Wake();
    }
    protected override void OnMouseEnter(MouseEventArgs e) { if (_next != null) return; _over = true; if (!_open || !In(_was)) { _was = default; _wasAt = 0; } /* the edge of the moving island may pass under a resting pointer */ _leave.Stop(); if (!_open && _app.Settings.IslandOpens != "click") _enter.Start(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _enter.Stop(); _leave.Stop(); _leave.Start(); }

    // ---- the views -----------------------------------------------------------------------------------------

    private static TextBlock Line(double size, double most, string colour = "Text") => new TextBlock { FontSize = size, MaxWidth = most, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, colour);
    private static TextBlock Clock(double size) { var t = Ui.Glyph("\uE916", size); t.Foreground = Orange; t.HorizontalAlignment = HorizontalAlignment.Center; return t; }
    private static readonly Brush Orange = Ink("#FFFF9F0A"), Red = Ink("#FFFF5A4F"); private static Brush Grey => Looks.On ? CardOver : Plain; private static readonly Brush Plain = Ink("#FF2C2C2E");
    private static void Set(TextBlock t, string s) { if (t.Text != s) t.Text = s; }
    private static StackPanel Row(double height, Thickness margin, params UIElement[] all) { var p = new StackPanel { Orientation = Orientation.Horizontal, Height = height, Margin = margin }; foreach (var x in all) p.Children.Add(x); return p; }
    private Border Do(string glyph, double size, string name, Action act) { var b = Ui.Button(Ui.Glyph(glyph, size), act, new Thickness(11, 8, 11, 8), 17); AutomationProperties.SetName(b, L.T(name)); return b; }

    /// <summary>The song's own picture, or a note if it has none.</summary>
    private Border Picture(double size, double round)
    {
        var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(round), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; Paint(b); return b;
    }
    private void Paint(Border b)
    {
        if (b.Tag is ImageSource old ? old == _state.Cover : b.Background != null && _state.Cover == null) return; bool next = b.Tag is ImageSource && IsVisible && _app.Settings.IslandLively && !Power.Read().Saver; b.Tag = _state.Cover; if (next) { Looks.Turn(b, () => Show(b)); return; } Show(b);
    }
    private void Show(Border b)
    {
        if (_state.Cover is { } c) { b.Child = null; b.Background = new ImageBrush(c) { Stretch = Stretch.UniformToFill }; }
        else { b.Background = Grey; var note = Ui.Glyph("\uE8D6", b.Width * 0.5); note.HorizontalAlignment = HorizontalAlignment.Center; b.Child = note; }
    }

    private View Make(string key) => key switch { "music" => Song(), "music+" => Switched(Player()), "timer" => Resting(), "timer+" => Switched(Timer()), "calm" => Calm(), "calm+" => Switched(CalmOpen()), "level" => Level(), "stay" => Reminder(), "watch" => Watch(), "watch+" => Switched(WatchOpen()), "down" => Loading(), "down+" => Switched(LoadingOpen()), "use" => UseSmall(), "use+" => Switched(UseOpen()), "using" => Begins(), "job" => Job(), "job+" => Switched(JobOpen()), "used" => Job(true), "used+" => Switched(JobOpen(true)), "news" => Fresh(), "hint" => Suggestion(), "offer!" => OfferCard(false), "prompt" => Prompting(), "mirror" => Mirroring(), "meet" => MeetSmall(), "meet+" => Switched(MeetOpen()), "offer" => OfferSmall(), "offer+" => Switched(OfferCard(true)), "clip" => JustNow(), "clips" => ClipSmall(), "clips+" => Switched(ClipsOpen()), "bell" => Waiting(), "bell+" => Switched(WaitingOpen()), "next" => Soon(), "next+" => Switched(SoonOpen()), "todo" => TodoSmall(), "todo+" => Switched(TodoOpen()), "shelf" => Files(), "shelf+" => Switched(ShelfOpen()), "drop" => Dropping(), "idle" => new View { Root = new Grid { Width = _low, Height = _low } }, _ => Note() };

    private View Song()
    {
        var pic = Picture(_low - 6, 5); var title = Line(12, 180); title.Margin = new Thickness(8, 0, 9, 1); var beat = _beat = new Beat { VerticalAlignment = VerticalAlignment.Center };
        var row = Row(_low, new Thickness(5, 0, 10, 0), pic, title, beat); return new View { Root = row, Fill = () => { Paint(pic); Set(title, _state.Title); beat.Playing = _state.Playing; beat.Ink = Looks.On ? _state.Tint : null; title.Visibility = beat.Visibility = _state.Rests ? Visibility.Collapsed : Visibility.Visible; double size = _low - (Free(_state.Rests) ? 7 : 6); pic.Width = pic.Height = size; row.Margin = _state.Rests ? new Thickness((_low - size) / 2, 0, (_low - size) / 2, 0) : new Thickness(5, 0, 10, 0); } };
    }
    private View Player()
    {
        var s = _app.Status; var pic = Picture(58, 11); var open = Ui.Button(pic, s.MediaOpen, new Thickness(0), 11); var more = new MusicKeys(_app, new Thickness(8, 8, 8, 8), 17); var title = Line(14, 236); title.FontWeight = FontWeights.SemiBold; var artist = Line(12.5, 236, "SubText"); artist.Margin = new Thickness(0, 2, 0, 0);
        var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { open, new StackPanel { Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, artist } } } };
        var bar = new Slider { IsMoveToPointEnabled = true, Focusable = false }; bar.PreviewMouseLeftButtonUp += (_, _) => s.MediaSeek(bar.Value); var at = Line(11, 50, "SubText"); var end = Line(11, 50, "SubText"); at.MinWidth = end.MinWidth = 34; end.TextAlignment = TextAlignment.Right;
        var time = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(end, Dock.Right); time.Children.Add(at); time.Children.Add(end); time.Children.Add(bar);
        bool violet = Looks.On; TextBlock play = Ui.Glyph("", violet ? 17 : 19); var toggle = Ui.Button(play, () => s.Media(0), violet ? new Thickness(12, 11, 12, 11) : new Thickness(13, 8, 13, 8), violet ? 20 : 17); var spot = new Border { Child = toggle, CornerRadius = new CornerRadius(20), Margin = new Thickness(violet ? 8 : 0, 0, violet ? 8 : 0, 0) }; if (violet) { spot.Background = Brushes.White; play.Foreground = Brushes.Black; } AutomationProperties.SetName(toggle, L.T("Play or pause"));
        var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), Children = { more.Shuffle, more.Back, Do("\uE892", 15, "Previous song", () => s.Media(-1)), spot, Do("\uE893", 15, "Next song", () => s.Media(1)), more.On, more.Repeat } };
        void Tell()
        {
            more.Look(); var p = s.MediaPosition(); time.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible; if (p is not { } x || bar.IsMouseCaptureWithin) return;
            static string Text(double t) => t >= 3600 ? $"{(int)t / 3600}:{(int)t / 60 % 60:00}:{(int)t % 60:00}" : $"{(int)t / 60}:{(int)t % 60:00}"; bar.Maximum = x.Length; bar.Value = x.At; Set(at, Text(x.At)); Set(end, Text(x.Length));
        }
        FrameworkElement card = new StackPanel { Width = 312, Margin = new Thickness(14, 14, 14, violet ? 14 : 8), Children = { head, time, keys } }; var glow = new Border { Margin = new Thickness(-24) }; // in the colour of the cover; larger than the island, which springs a little too far
        void Glow() { if (violet) glow.Background = _state.Tint is { } c ? new LinearGradientBrush(Color.FromArgb(0x8C, c.R, c.G, c.B), Color.FromArgb(0x14, c.R, c.G, c.B), new Point(0.06, 0.1), new Point(0.75, 0.95)) : null; }
        return new View { Root = card, Behind = glow, Second = Tell, Fill = () => { Paint(pic); Glow(); Set(title, _state.Title); Set(artist, _state.Artist); Set(play, _state.Playing ? "\uE769" : "\uE768"); AutomationProperties.SetName(bar, _state.Title); AutomationProperties.SetName(open, L.T("Open {0}", s.MediaName)); Tell(); } };
    }
    private View Resting()
    {
        var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Clock(12), text), Fill = () => { Set(text, _app.Focus.Text); text.Opacity = _app.Focus.Paused ? 0.5 : 1; } };
    }
    private View Timer()
    {
        var f = _app.Focus; var name = Ui.Label("Focus timer", 12, "SubText"); var left = Line(27, 130); left.Foreground = Orange; left.MinWidth = 84;
        var pause = Ui.Glyph("", 17); var toggle = Ui.Button(pause, f.Pause, new Thickness(11, 9, 11, 9), 19); var more = Ui.Label("+5", 14); more.FontWeight = FontWeights.SemiBold; var add = Ui.Button(more, () => f.Add(5), new Thickness(10, 8, 10, 8), 17); Full(toggle, true, pause); if (Looks.On) toggle.Margin = new Thickness(0, 0, 4, 0); AutomationProperties.SetName(add, L.T("5 more minutes"));
        void Tell() { var t = f.Left; Set(left, $"{(int)t.TotalMinutes}:{t.Seconds:00}"); }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 0, 0, 0), Children = { toggle, add, Do("\uE71A", 16, "Stop", f.Stop) } };
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 10, 10, 11), Children = { new StackPanel { Children = { name, left } }, buttons } }, Second = Tell, Fill = () => { Tell(); left.Opacity = f.Paused ? 0.5 : 1; Set(pause, f.Paused ? "\uE768" : "\uE769"); AutomationProperties.SetName(toggle, L.T(f.Paused ? "Continue" : "Pause")); } };
    }
    private View Calm()
    {
        var icon = Ui.Glyph("", 12); icon.Foreground = Orange; var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), icon, text), Fill = () => { if (_state.Calm is not { } c) return; Set(icon, c.Glyph); Set(text, c.Text); text.Visibility = c.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } };
    }
    private View CalmOpen()
    {
        var icon = Ui.Glyph("", 20); icon.Foreground = Orange; var title = Line(14, 220); title.FontWeight = FontWeights.SemiBold; var until = Line(12.5, 220, "SubText"); var end = Ui.Label("", 13); var stop = Ui.Button(end, () => _state.Calm?.Stop(), new Thickness(12, 8, 12, 8), 17); Full(stop, true, end); if (Looks.On) stop.VerticalAlignment = VerticalAlignment.Center;
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 11, Looks.On ? 18 : 10, 12), Children = { Chip(icon, 40), new StackPanel { Margin = new Thickness(13, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, until } }, stop } }, Fill = () => { if (_state.Calm is not { } c) return; Set(icon, c.Glyph); Set(title, L.T(c.Title)); Set(until, c.Text.Length == 0 ? "" : c.Title == "Break from focus" ? L.T("{0} left", c.Text) : L.T("Until {0}", c.Text)); until.Visibility = until.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; Set(end, L.T(c.End)); AutomationProperties.SetName(stop, L.T(c.End)); } };
    }
    private View Level()
    {
        const double Long = 150; var icon = Ui.Glyph("", 16); icon.Width = 20; double thick = Looks.On ? 12 : 6; var fill = new Border { CornerRadius = new CornerRadius(thick / 2), HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.White }; if (Looks.On) { fill.Themed(Border.BackgroundProperty, "Accent"); fill.MinWidth = thick; }
        var track = new Border { Width = Long, Height = thick, CornerRadius = fill.CornerRadius, Child = fill, Margin = new Thickness(11, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Track"); var text = Line(12.5, 60); text.Width = 36; text.TextAlignment = TextAlignment.Right;
        return new View { Root = Row(38, new Thickness(16, 0, 16, 0), icon, track, text), Fill = () => { if (_state.Now is not { Value: { } v } n) return; Set(icon, n.Glyph); Set(text, n.Text); fill.Width = Long * v; } };
    }
    private View Note()
    {
        var icon = Ui.Glyph("", 16); var text = Line(13, 340); text.Margin = new Thickness(11, 0, 0, 1); bool soft = Looks.On; var sign = Chip(icon, 28); if (soft) icon.FontSize = 15;
        return new View { Enter = new(sign, text), Root = Row(soft ? 46 : 38, new Thickness(soft ? 12 : 16, 0, 18, 0), sign, text), Fill = () => { if (_state.Now is not { } n) return; Set(icon, n.Glyph); Set(text, n.Text); if (n.Warn) icon.Foreground = n.Glyph == "\uE851" ? Red : Orange; else icon.SetResourceReference(TextBlock.ForegroundProperty, soft ? "Accent" : "Text"); } };
    }
    private View Reminder()
    {
        var icon = Ui.Glyph("", 18); icon.Foreground = Orange; var text = Line(13.5, 330); text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 200; text.Margin = new Thickness(13, 0, 15, 0); var shut = Ui.Glyph("\uE711", 10); shut.Opacity = 0.6; var sign = Chip(icon, 36);
        return new View { Enter = new(sign, text, shut), Root = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 24, Margin = new Thickness(Looks.On ? 14 : 18, 11, 18, 12), Children = { sign, text, shut } }, Fill = () => { if (_state.Stays.Count == 0) return; Set(icon, _state.Stays[0].Glyph); Set(text, string.Join("\n", _state.Stays.Select(x => x.Text))); } };
    }

    // ---- movement ------------------------------------------------------------------------------------------

    private void Later() { if ((_used || _moves >= 6) && _view?.Key.EndsWith('+') != true) { _tidy.Stop(); _tidy.Start(); } }
    /// <summary>Set by measurements only; otherwise the charger decides.</summary>
    internal bool? Sparing; internal int Frames;
    private void Wake() { if (_ticking || _closed) return; _ticking = true; _moves++; Lower(); var p = Power.Read(); _pacer.Limit = Motion.Rate(Sparing ?? (p.HasBattery && !p.Charging) ? 60 : 0); _last = Stopwatch.GetTimestamp(); _pacer.Start(); }
    private void Stop() { _ticking = false; _pacer.Stop(); }
    private void Tick()
    {
        Frames++; long now = Stopwatch.GetTimestamp(); double dt = Math.Min(0.05, (now - _last) / (double)Stopwatch.Frequency); _last = now; bool grows = _h.To >= _h.At && _h.To > 0;
        bool still = _w.Step(dt, grows ? 0.7 : 0.88, 0.25) & _h.Step(dt, _h.To == 0 ? 1 : grows ? 0.7 : 0.88, 0.25) & _side.Step(dt, 0.6, 0.2) & _lift.Step(dt, 1, 0.01) & _nap.Step(dt, 1, 0.01) & (_strip == null || _belt.Step(dt, 0.86, 0.25)); _mix = Math.Min(1, _mix + dt / 0.22); foreach (var s in _spots) still &= s.Size.Step(dt, 0.7, 0.01);
        if (_beatUntil != 0) { bool on = now < _beatUntil && _view?.Key == "music" && _state.Playing; if (!on) _beatUntil = 0; _beat?.Move(on ? now / (double)Stopwatch.Frequency : 0); }
        if (Rolls) { _roll!.Step(dt); _roll.Move(_mon.Scale); }
        if (Arrives) { _age += dt / Motion.Length; if (_flight == null) _view!.Enter!.Move(_age, Rings, _mon.Scale); }
        Draw(); if (!still || _mix < 1 || Arrives || _beatUntil != 0 || Rolls) return;
        Stop(); bool lands = Land(); if (_view?.Key != "prompt") Unseen(false); if (_h.To == 0) { Clear(); Hide(); } else if (!lands) Fit(true); Later(); if (!IsVisible) Arrive();
    }
    private void Clear() { _inside.Children.Clear(); foreach (var s in _spots) { s.Box.Child = null; s.Look = null; } _view = _old = null; _beat = null; _strip = null; _roll = null; Deaf(); Leave(); }
    /// <summary>A window that goes while the pointer is on it isn't told that the pointer left.</summary>
    private void Leave() { _was = default; _enter.Stop(); _leave.Stop(); _second.Stop(); Unask(false); Unpoint(); bool held = _over; _over = _open = false; _pick = null; Todo.Tidy(); if (held) _bar?.LetGo(); }
    private void Draw()
    {
        double w = Math.Max(0, _w.At), h = Math.Max(0, _h.At), mid = Wide / 2 + _side.At, free = Math.Clamp(_lift.At, 0, 1), fresh = Math.Clamp((_mix - 0.2) / 0.7, 0, 1); if (_flight != null) { Fly(_flight, w, h, mid, free, fresh); return; } Shape(_shape, mid, w, h, _low, free, _form == "flower" ? 1 : 0, _mon.Scale); if (_nap.At > 0) Nap(_shape, Mark(_idle, mid, _low), Math.Min(1, _nap.At), Math.Min(1, h / _low)); _brim.Rect = free > 0 && _nap.To == 0 ? new Rect(mid - w / 2, 0, w, h) : Rect.Empty; Bloom(mid, w, free);
        if (_view != null) Put(_view, _h.To == 0 ? Math.Clamp(h / _low - 0.2, 0, 1) : fresh);
        if (_old != null) { if (_mix >= 1) { _inside.Children.Remove(_old.Root); _old = null; } else Put(_old, Math.Max(0, 1 - _mix * 2.6)); }
        foreach (var s in _spots)
        {
            bool seen = s.Size.At > 0.01; s.Box.Visibility = seen ? Visibility.Visible : Visibility.Collapsed; if (!seen) continue; /* moving what isn't there costs as much */ s.Zoom.ScaleX = s.Zoom.ScaleY = s.Size.At; s.At.X = Place(s, mid, w);
        }
        _strip?.Move(_belt.At, _mon.Scale);
        void Put(View v, double seen) { v.Root.Opacity = seen; v.Zoom.ScaleX = v.Zoom.ScaleY = 0.92 + 0.08 * seen; Canvas.SetLeft(v.Root, mid - v.Size.Width / 2); Canvas.SetTop(v.Root, _lift.To * (Above - Below) / 2); /* in the middle of a free pill; where it is going, so that a frame needs no layout */ }
    }

    private double Place(Spot s, double mid, double w) { double from = w / 2 + 5 + (s.Dot ? _low + 4 : 0), k = _mon.Scale; return Math.Round((mid + (s.Side > 0 ? from : -from - s.Wide)) * k) / k; }

    /// <summary>For pictures and measurements: opens or closes it, and goes straight to the end of the movement.</summary>
    internal void Choose(string? item) => _pick = item;
    internal void Pose(bool open, bool settle) { _open = open; Decide(); if (!settle) return; Stop(); Land(); _w.Rest(); _h.Rest(); _lift.Rest(); _nap.Rest(); foreach (var s in _spots) s.Size.Rest(); _belt.Rest(); _mix = 1; _age = Arriving.Lasts; _view?.Enter?.Move(_age, false, _mon.Scale); _beatUntil = 0; Draw(); Fit(true); }
    protected override void OnClosed(EventArgs e) { Unask(false); Unpoint(); _closed = true; Stop(); _enter.Stop(); _leave.Stop(); _second.Stop(); _tidy.Stop(); _state.Changed -= Decide; _app.Status.Audio.Switched -= Deaf; Deaf(); Fold(); base.OnClosed(e); }

    // ---- the bars that follow the sound --------------------------------------------------------------------

    private Sound? _sound;
    /// <summary>Listens to what the PC plays, but only while the user wants it, a song is playing and its bars are in sight.</summary>
    private void Listen(bool can)
    {
        if (!can || !_app.Settings.IslandBeat || !_state.Playing || !IsVisible || _app.Posing || _app.Well.Locked) { Deaf(); return; } if (_sound != null) return;
        Sound? mine = null; mine = _sound = new Sound(v => Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { if (_sound != mine) return; _beatUntil = 0; Hear(v); mine!.Next(); }), Motion.Simple ? 10 : 20);
    }
    /// <summary>Also when other speakers are chosen: the next look at the state listens to those.</summary>
    private void Deaf() { if (_sound == null) return; _sound.Dispose(); _sound = null; Lower(); _bars?.Dispose(); _bars = null; _beat?.Hear(null); }

    // While the island rests, Windows draws the moving bars over it (see Paint): otherwise all of the island would be handed to Windows again 20 times a second. As soon as it moves, WPF has them back.
    private Beats? _bars; private Beat? _raised;
    private void Hear(double[] levels)
    {
        if (_beat is not { } b) return; if (!b.Hear(levels)) return; if (_ticking || !Glass.Works || App.Snapping || !b.IsVisible) { Lower(); return; }
        try { _bars ??= new Beats(Roof()); _bars.Draw(b.TransformToAncestor(this).Transform(default), b, _mon.Scale); } catch (Exception e) when (Refused(e)) { Lower(); return; }
        if (_raised != b) { Lower(false); _raised = b; b.Raised = true; }
    }
    private void Lower(bool all = true) { if (_raised is { } b) { _raised = null; b.Raised = false; } if (all) _bars?.Show(false); }
}

/// <summary>Four little bars beside a song. They move for a moment when it starts, then stand still. They follow the sound only if the user wants that (Sound.cs).</summary>
internal sealed class Beat : FrameworkElement
{
    private static readonly double[] Still = { 0.45, 0.9, 0.6, 0.35 }; private double _t, _drawn; private bool _playing;
    public Beat() { Width = 14; Height = 12; }
    public bool Playing { get => _playing; set { if (_playing != value) { _playing = value; InvalidateVisual(); } } }
    private Brush? _ink; private Color? _colour;
    /// <summary>The colour of the cover, or null for the highlight colour.</summary>
    public Color? Ink { set { if (_colour == value) return; _colour = value; _ink = null; if (value is { } c) { _ink = new SolidColorBrush(c); _ink.Freeze(); } InvalidateVisual(); } }
    private double[]? _heard;
    /// <summary>The four levels just now, or null to stand still again.</summary>
    /// <returns>Whether they look different now.</returns>
    public bool Hear(double[]? v) { if (v != null && _heard != null) { double most = 0; for (int i = 0; i < 4; i++) most = Math.Max(most, Math.Abs(v[i] - _heard[i])); if (most < 0.04) return false; } else if (v == _heard) return false; _heard = v; if (!_up) InvalidateVisual(); return true; }
    /// <summary>Windows draws them just now.</summary>
    public bool Raised { set { if (_up == value) return; _up = value; InvalidateVisual(); } }
    private bool _up; internal Brush Brush => _ink ?? (Brush)FindResource("Accent"); internal double High(int i) => Math.Max(2, 12 * (!_playing ? 0.2 : _heard is { } heard ? 0.15 + 0.85 * heard[i] : _t == 0 ? Still[i] : 0.55 + 0.4 * Math.Sin(_t * (6.5 + i * 1.7) + i * 2)));
    public void Move(double t) { if (t != 0 && t - _drawn < 0.03) return; _t = _drawn = t; InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        if (_up) return; for (int i = 0; i < 4; i++) { double h = High(i); dc.DrawRoundedRectangle(Brush, null, new Rect(i * 3.8, 6 - h / 2, 2.2, h), 1.1, 1.1); }
    }
}

/// <summary>The same bars, drawn by Windows over the window they are in.</summary>
internal sealed class Beats : IDisposable
{
    private readonly Windows.UI.Composition.ContainerVisual _root; private readonly Plate[] _all;
    public Beats(Windows.UI.Composition.ContainerVisual over) { _root = Glass.Compositor().CreateContainerVisual(); over.Children.InsertAtTop(_root); _all = Enumerable.Range(0, 4).Select(_ => new Plate(default, default, 0)).ToArray(); foreach (var b in _all) _root.Children.InsertAtTop(b.V); }
    public void Draw(Point at, Beat of, double k)
    {
        var c = (of.Brush as SolidColorBrush)?.Color ?? Colors.White; for (int i = 0; i < 4; i++) { double h = of.High(i); _all[i].Fill = Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B); _all[i].Put((at.X + i * 3.8) * k, (at.Y + 6 - h / 2) * k, 2.2 * k, h * k, 1.1 * k); } Show(true);
    }
    public void Show(bool on) => _root.IsVisible = on;
    public void Dispose() { foreach (var b in _all) b.Dispose(); _root.Dispose(); }
}
