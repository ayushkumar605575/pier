using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>What a program is for, as far as the island needs to know.</summary>
[Flags] internal enum AppKind { None = 0, Text = 1, Pictures = 2, Music = 4, Video = 8, Browser = 16 }

/// <summary>
/// Tells what a program is for from the file types Windows recommends it for, and from a short list of programs that open no files. Never from what is in
/// its windows: asking for the text field in use would make browsers prepare all their pages for screen readers, which costs them memory and time.
/// </summary>
internal static class AppKinds
{
    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IHandlers { [PreserveSig] int Next(uint n, [MarshalAs(UnmanagedType.Interface)] out IHandler? h, out uint got); }
    [ComImport, Guid("F04061AC-1659-4a3f-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IHandler { [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string? s); [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string? s); }
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int SHAssocEnumHandlers(string type, int filter, out IHandlers? all);

    private const AppKind Both = AppKind.Text | AppKind.Pictures;
    private static readonly (string Type, AppKind Kind)[] Types = { (".txt", AppKind.Text), (".md", AppKind.Text), (".rtf", Both), (".docx", Both), (".odt", Both), (".xlsx", Both), (".pptx", Both), (".mp3", AppKind.Music), (".flac", AppKind.Music), (".mkv", AppKind.Video), (".avi", AppKind.Video) };
    private static readonly Dictionary<string, AppKind> Fixed = new(StringComparer.OrdinalIgnoreCase);
    static AppKinds()
    {
        void All(AppKind k, params string[] names) { foreach (var n in names) Fixed[n] = k; }
        All(Both | AppKind.Browser, "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "librewolf", "waterfox", "iexplore");
        All(Both, "outlook", "olk", "onenote", "teams", "ms-teams", "slack", "whatsapp", "whatsapp.root", "telegram", "discord", "signal", "notion", "obsidian", "evernote", "thunderbird", "soffice.bin"); All(AppKind.Pictures, "mspaint");
        All(AppKind.Music, "spotify", "applemusic", "itunes", "tidal", "deezer", "amazon music", "youtube music", "foobar2000", "musicbee", "winamp", "aimp"); All(AppKind.Music | AppKind.Video, "microsoft.media.player");
        All(AppKind.None, "photos", "explorer", "7zfm", "windowsterminal", "openwith", "pickerhost"); // a click must never run something in a terminal
    }
    private static Task<Dictionary<string, AppKind>>? _read;
    /// <summary>The list is read once, on another thread, when the first app is asked for.</summary>
    public static async Task<AppKind> Of(string? exe, string name)
    {
        string file = Short(exe ?? ""); if (Fixed.TryGetValue(file, out var k)) return k;
        var all = await (_read ??= Task.Run(Read)); return all.TryGetValue(file, out k) || all.TryGetValue("name:" + name, out k) ? k : AppKind.None; // Store apps are listed by their name only
    }
    /// <summary>Is this app, by its ID, a web browser?</summary>
    public static bool Browses(string id) => Fixed.Any(f => (f.Value & AppKind.Browser) != 0 && (id.StartsWith(f.Key, StringComparison.OrdinalIgnoreCase) || Catalog.Match(id, null)?.Exe is { } exe && Short(exe).Equals(f.Key, StringComparison.OrdinalIgnoreCase)));
    private static string Short(string exe) { string f = Path.GetFileName(exe); return f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f; }
    private static Dictionary<string, AppKind> Read()
    {
        var found = new Dictionary<string, AppKind>(StringComparer.OrdinalIgnoreCase);
        foreach (var (type, kind) in Types)
            try
            {
                if (SHAssocEnumHandlers(type, 1 /* only those Windows recommends: nearly every program claims to open anything */, out var all) != 0 || all == null) continue;
                while (all.Next(1, out var h, out uint got) == 0 && got == 1 && h != null)
                {
                    if (h.GetName(out var exe) == 0 && !string.IsNullOrEmpty(exe)) Note(Short(exe), kind); if (h.GetUIName(out var name) == 0 && !string.IsNullOrEmpty(name)) Note("name:" + name, kind); Marshal.ReleaseComObject(h);
                }
                Marshal.ReleaseComObject(all);
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { }
        void Note(string key, AppKind kind) { found.TryGetValue(key, out var had); found[key] = had | kind; }
        return found;
    }
}

/// <summary>
/// What fits the app in front: pasting what was just copied, playing in a player that was just opened. Only if the user turned it on. It looks when an app
/// comes to the front, something was copied, or the music starts or stops, never repeatedly. What was copied stays in memory (Clips.cs), and only the last
/// thing if the clipboard history is off. Pier does nothing by itself: every step is a click.
/// </summary>
internal sealed class Offers : IDisposable
{
    /// <param name="Kind">"clip" or "play".</param>
    /// <param name="Yes">What can be chosen, the most likely first.</param>
    /// <param name="Clip">What was copied, if this is about it. It can be dragged out.</param>
    /// <param name="Pastes">The first choice is to paste.</param>
    internal sealed record Offer(string Kind, string Glyph, string Title, string Why, (string Name, Action Do)[] Yes, Clip? Clip, bool Pastes, string App);
    public static readonly (string Kind, string Name)[] Kinds = { ("paste", "Paste what I copied, in apps for writing"), ("play", "Play, when a music player comes to the front"), ("link", "Open a link that I copied"), ("shelf", "Put copied files and pictures on the shelf"), ("video", "Darken the rest and keep the PC awake, in a video player") };
    private static bool On(Settings s, string kind) => s.Offers && s.Island && !s.OffersOff.Contains(kind);
    /// <summary>Do they need to know what was copied?</summary>
    internal static bool Copies(Settings s) => On(s, "paste") || On(s, "link") || On(s, "shelf") && !s.Shelves;
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(10); private const string PlayGlyph = "\uE768", ClipGlyph = "\uE77F";

    private readonly App _app; private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(450) }, _brief = new() { Interval = TimeSpan.FromSeconds(5) }, _old = new(DispatcherPriority.Background);
    private readonly HashSet<string> _told = new(); private readonly HashSet<IntPtr> _players = new(); private Clip? _clip, _used, _mine; private bool _playing, _closed; private int _turn; private IntPtr _dimmed; private string _refused = "";

    public Offer? Now { get; private set; }
    /// <summary>It has just come up, so the island opens for a moment. Afterwards only a small symbol is left.</summary>
    public bool Fresh { get; private set; }
    public event Action? Changed;

    public Offers(App app)
    {
        _app = app; _playing = app.Status.Playing; _soon.Tick += (_, _) => { _soon.Stop(); Look(); }; _old.Tick += (_, _) => { _old.Stop(); Look(); };
        _brief.Tick += (_, _) => { if (_app.IslandReading) return; _brief.Stop(); Fresh = false; Tell(); };
        app.Tracker.ForegroundChanged += Soon; app.Status.Changed += Heard; Soon();
    }
    private void Soon() { _soon.Stop(); _soon.Start(); } // apps that are only passed on the way to another one don't count
    private void Heard() { if (_app.Status.Playing == _playing) return; _playing = _app.Status.Playing; Soon(); }
    /// <summary>Something else is on the clipboard now, or nothing that may be shown.</summary>
    public void Copied() { if (_closed || _app.Clips?.Current == _clip) return; _clip = _app.Clips?.Current; _used = _clip != null && _clip == _mine ? _clip : null; _refused = ""; _told.Clear(); Look(); }
    private void Tell() => Changed?.Invoke();
    /// <summary>The settings may have changed.</summary>
    public void Apply() { _clip = _app.Clips?.Current; Look(); }

    // ---- what fits now -------------------------------------------------------------------------------------

    private async void Look()
    {
        int turn = ++_turn; var s = _app.Settings; var h = _app.Tracker.Foreground; var app = _app.Tracker.ActiveApp;
        if (_dimmed != IntPtr.Zero && !Native.IsWindow(_dimmed)) Bright();
        string? exe = null; if (app != null) { Native.GetWindowThreadProcessId(h, out uint pid); exe = Native.ExePath(pid); }
        var kind = app == null ? AppKind.None : await AppKinds.Of(exe, app.Name); if (turn != _turn || _closed) return;
        bool player = (kind & (AppKind.Music | AppKind.Video)) != 0, first = player && !_players.Contains(h); if (first) { _refused = ""; await Task.Delay(1100); if (turn != _turn || _closed) return; } // a player that was opened with a file starts by itself
        var play = player ? await Player(app!, h, kind) : null; if (turn != _turn || _closed) return; if (first && play != null) { _players.RemoveWhere(x => !Native.IsWindow(x)); _players.Add(h); }
        var (clip, pops, key) = Copy(app, kind); var next = first && play != null ? play : clip ?? play; if (next == play && play != null) { pops = first; key = "play"; } else if (next == null) pops = false;
        if (next != null && _refused == next.Kind + next.App) next = null;
        if (Fresh && next != null && Now != null && next.Kind == Now.Kind && next.App == Now.App && next.Clip == Now.Clip) { if (!Alike(next, Now)) { Now = next; Tell(); } return; } // it is being read
        pops = pops && next != null && !Hints.Busy(_app) && (key == "play" || _told.Add(key)); bool same = Alike(next, Now); if (same && !pops) return; Now = next; _brief.Stop(); Fresh = pops; if (pops) _brief.Start(); Tell();
    }
    private static bool Alike(Offer? a, Offer? b) => a == b || a != null && b != null && a.Kind == b.Kind && a.App == b.App && a.Clip == b.Clip && a.Title == b.Title && a.Why == b.Why && a.Yes.Select(y => y.Name).SequenceEqual(b.Yes.Select(y => y.Name));

    private (Offer? Offer, bool Pops, string Key) Copy(AppEntry? app, AppKind kind)
    {
        _old.Stop(); var s = _app.Settings; var c = _clip; if (c == null) return default; var left = Long - (DateTime.Now - c.At); if (left <= TimeSpan.Zero) { _clip = _used = _mine = null; _app.Clips?.Expire(); return default; } _old.Interval = left + TimeSpan.FromSeconds(1); _old.Start(); if (c == _used) return default;
        bool browser = (kind & AppKind.Browser) != 0, pastes = On(s, "paste") && app != null && (c.Text != null && (kind & AppKind.Text) != 0 || c.Picture != null && (kind & AppKind.Pictures) != 0) && app.Id != c.App && !s.OfferSkip.Contains(app.Id);
        bool link = On(s, "link") && c.IsLink && !c.Read, files = On(s, "shelf") && s.IslandShelf && !s.Shelves /* there already */ && (c.Picture != null || c.Files?.Any(f => !Shelf.All.Contains(f, StringComparer.OrdinalIgnoreCase)) == true); if (!pastes && !link && !files) return default;
        var yes = new List<(string, Action)>(); if (pastes) yes.Add((L.T("Paste"), () => Paste(c))); if (link) yes.Add((L.T("Open"), () => { Done(); Shell.Open(c.Text!); })); if (files) yes.Add((L.T("Put it on the shelf"), () => Keep(c)));
        string title = pastes ? L.T("Paste into {0}?", app!.Name) : L.T(link ? "Open this link?" : c.Picture != null ? "Put the copied picture on the shelf?" : "Put the copied files on the shelf?");
        return (new Offer("clip", pastes ? ClipGlyph : link ? "\uE71B" : "\uE8B7", title, Show(c), yes.ToArray(), c, pastes, app?.Id ?? ""), pastes && !browser || link && !AppKinds.Browses(c.App), pastes ? app!.Id : "link"); // in a browser Pier can't know whether there is a text field, so there it only leaves the symbol
    }
    /// <summary>One line of what was copied, or only what it is.</summary>
    internal string Show(Clip c) => c.Picture != null ? L.T("Picture") : !_app.Settings.OfferText ? L.T(c.Files != null ? "Files" : c.IsLink ? "Link" : "Text") : ClipWindow.Called(c);

    private async Task<Offer?> Player(AppEntry app, IntPtr h, AppKind kind)
    {
        var s = _app.Settings; var yes = new List<(string, Action)>(); string why = ""; bool plays = false;
        if (On(s, "play") && (kind & AppKind.Music) != 0)
        {
            var (known, playing, title) = await _app.Status.PlayerOf(app); plays = playing || !known && _app.Status.Audio.Apps().Any(a => a.Playing && a.App?.Id == app.Id); // some players tell Windows nothing, but they can be heard
            if (!plays && !_app.Status.Playing) { why = title; yes.Add((L.T("Play"), () => { Done(); _app.Status.PlayIn(app, h); })); }
        }
        bool music = yes.Count > 0;
        if (On(s, "video") && (kind & AppKind.Video) != 0)
        {
            if (Glass.Works && !s.Dim) yes.Add((L.T("Darken the rest"), () => { _dimmed = h; Done(); if (!_app.Settings.Dim) Actions.Run("dim"); })); if (!_app.Awake.On) yes.Add((L.T("Keep the PC awake"), () => { Done(); _app.Awake.Start(120); }));
        }
        return yes.Count == 0 ? null : new Offer("play", music ? PlayGlyph : "\uE714", music ? L.T("Play in {0}?", app.Name) : app.Name, why, yes.ToArray(), null, false, app.Id);
    }

    // ---- what the user chose -------------------------------------------------------------------------------

    /// <summary>It has served its purpose: also the symbol goes.</summary>
    private void Done() { _brief.Stop(); Fresh = false; if (Now?.Clip != null) _used = Now.Clip; else if (Now != null) _refused = Now.Kind + Now.App; Now = null; Tell(); }
    public void Refuse() => Done();
    public void Skip() { if (Now is { Pastes: true } n && !_app.Settings.OfferSkip.Contains(n.App)) { _app.Settings.OfferSkip.Add(n.App); _app.Settings.Save(); } _brief.Stop(); Fresh = false; Now = null; Tell(); Look(); }
    /// <summary>Dragged out of the island and dropped somewhere.</summary>
    public void Dropped(Clip c) { if (Now?.Clip == c) Done(); }
    /// <summary>Earlier copies, if the clipboard history is on.</summary>
    public List<Clip> Earlier => Now is { Pastes: true, Clip: { } c } && _app.Clips is { Whole: true } all ? all.Items.Where(x => x != c && x.Text != null).Take(3).ToList() : new();

    /// <summary>The user clicked "Paste".</summary>
    public async void Paste(Clip c) { Mine(c); if (_app.Clips is { } clips) await clips.Paste(c); }
    /// <summary>The user takes this one now, so it needs no offer any more.</summary>
    public void Mine(Clip c) { _mine = c; if (Now?.Clip != null) Done(); }
    private void Keep(Clip c)
    {
        Done(); Shelve(c);
    }
    /// <summary>Copied files, or a copied picture, onto the shelf.</summary>
    public static async void Shelve(Clip c)
    {
        if (c.Files is { } files) { Shelf.Add(await Task.Run(() => files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList())); return; } // on another thread: a drive may take a while to answer
        bool kept = await Shelf.Keep(() => c.Picture is { Length: > 0 } p ? p : Board.Read(true)?.Picture); App.Tidy(); if (!kept) Osd.Message("\uE783", L.T("The picture couldn't be saved"), null);
    }
    /// <summary>The player for which the rest was darkened is gone.</summary>
    private void Bright() { _dimmed = IntPtr.Zero; if (_app.Settings.Dim) Actions.Run("dim"); }
    public void Dispose()
    {
        _closed = true; _soon.Stop(); _brief.Stop(); _old.Stop(); _app.Tracker.ForegroundChanged -= Soon; _app.Status.Changed -= Heard; if (_dimmed != IntPtr.Zero && _app.Settings.Dim) { _app.Settings.Dim = false; _app.Settings.Save(); }
    }
}

internal sealed partial class IslandWindow
{
    private View OfferSmall()
    {
        var mark = Mark("offer", 13); return new View { Root = new Grid { Width = _low, Height = _low, Children = { mark } }, /* a text block that is given a width puts its symbol at the left */ Fill = () => { if (mark is TextBlock t && _state.Fitting is { } o) Set(t, o.Glyph); } };
    }
    /// <summary>The offer with its buttons. Open, it also has the copies before it.</summary>
    private View OfferCard(bool open)
    {
        var icon = Ui.Glyph("", 18); icon.Foreground = Blue; var title = Line(14, 300); title.FontWeight = FontWeights.SemiBold; var why = Line(12, 300, "SubText"); why.Margin = new Thickness(0, 2, 0, 0); Offers.Offer? had = null;
        var head = new Border { Background = Brushes.Transparent, Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { Chip(icon, 38), new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, why } } } } };
        var rows = new StackPanel { Margin = new Thickness(0, 5, 0, 0) }; var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) }; Drags(head, () => _state.Fitting?.Clip); var strip = open && _state.HasClips && _state.ClipOffered ? Cards(() => _state.Fitting?.Clip) : null; if (strip != null) { rows.Children.Add(strip.Root); rows.Margin = new Thickness(0, 9, 0, 0); }
        void Add(string name, Action act, bool main)
        {
            var text = Line(12.5, 200, main ? "Text" : "SubText"); text.Text = name; if (main) text.FontWeight = FontWeights.SemiBold; var b = Ui.Button(text, act, new Thickness(12, 6, 12, 7), 14); AutomationProperties.SetName(b, name); if (Looks.On) b.Margin = new Thickness(3, 1, 3, 4); buttons.Children.Add(Full(b, main, text));
        }
        return new View { Root = new StackPanel { Margin = new Thickness(strip != null ? 14 : 18, 11, strip != null ? 14 : 18, 8), Children = { head, rows, buttons } }, Fill = () =>
        {
            strip?.Fill(); if (_state.Fitting is not { } o || o == had) return; had = o; Set(icon, o.Glyph); Set(title, o.Title); Set(why, o.Why); why.Visibility = o.Why.Length > 0 ? Visibility.Visible : Visibility.Collapsed; head.Cursor = o.Clip is { Picture: null } ? Cursors.Hand : null;
            buttons.Children.Clear(); foreach (var (name, act) in o.Yes) Add(name, act, true); if (o.Pastes) Add(L.T("Not in this app"), () => _app.Offers?.Skip(), false); else Add(L.T("Not now"), () => _app.Offers?.Refuse(), false);
            if (strip != null) return; rows.Children.Clear(); if (open && _app.Offers is { } all) foreach (var c in all.Earlier) { var text = Line(12.5, 300); text.Text = all.Show(c); var b = Ui.Button(text, () => { if (!_taking) all.Paste(c); }, new Thickness(12, 5, 12, 6), 12); AutomationProperties.SetName(b, L.T("Paste") + ": " + text.Text); Drags(b, () => c); rows.Children.Add(b); }
        } };
    }
    /// <summary>Lets the user drag something that was copied into any window. It is a copy, unless the files were cut; Pier needs no keys for it.</summary>
    private void Drags(Border b, Func<Clip?> what)
    {
        Point? press = null; b.PreviewMouseLeftButtonDown += (_, e) => press = e.GetPosition(this); b.MouseLeftButtonDown += (_, e) => e.Handled = true; b.PreviewMouseLeftButtonUp += (_, _) => press = null;
        b.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { press = null; return; } if (press is not { } from || _taking || (e.GetPosition(this) - from).Length < 8 || what() is not { Picture: null } c) return;
            press = null; _taking = _state.Taking = true; try { var how = c.Files != null ? Drag.Out(c) : Drag.Out(DataFormats.UnicodeText, c.Text!, DragDropEffects.Copy); if (how != DragDropEffects.None) _app.Offers?.Dropped(c); if (how == DragDropEffects.Move) System.Threading.Tasks.Task.Run(() => Board.Moved(c)); } finally { _taking = _state.Taking = false; if (!_closed && !Pointed) { _leave.Stop(); _leave.Start(); } }
        };
    }
}
