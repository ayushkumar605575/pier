using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>Either form of Launchpad: the full screen, or the small search box.</summary>
internal interface ILaunchpad
{
    /// <summary>True from the moment it leaves the screen; the window itself may close a little later.</summary>
    bool Leaving { get; }
    void Finish();
}

/// <summary>How the results look: the colour of a text by its strength, and the background of the chosen row and of a suggested app.</summary>
internal sealed record Look(Action<TextBlock, double> Ink, Action<Border, bool> Mark, Action<Border> Chip);

/// <summary>The search of both forms of Launchpad: what was typed, the list of results, and what can be done with them.</summary>
internal sealed class Finder
{
    private readonly App _app; private readonly Native.MonitorInfo _mon; private readonly ILaunchpad _host; private readonly TextBox _box; private readonly Look _look;
    private readonly StackPanel _list = new(); private List<Found> _found = new(); private readonly List<Border> _rows = new(); private int _selected; private bool _moved, _ended, _walked; private Point? _pointer;
    private FileNames? _files; private readonly CancellationTokenSource _stop = new(); private bool _reading, _asking, _noIndex, _wanted; private List<string>? _inside;
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public ScrollViewer View { get; }
    public int Count => _rows.Count;
    public bool Searching => _box.Text.Trim().Length > 0;
    /// <summary>A menu of the results is open, so losing the keyboard doesn't mean that the user went away.</summary>
    public bool Busy { get; private set; }
    /// <summary>How high the list would like to be.</summary>
    public double Height { get { _list.Measure(new Size(_list.Width, double.PositiveInfinity)); return _list.DesiredSize.Height; } }
    /// <summary>The list is a new one, or empty because nothing is typed.</summary>
    public event Action? Changed;
    /// <summary>What a right-click on an app opens.</summary>
    public Action<AppEntry> Menu;

    public Finder(App app, Native.MonitorInfo mon, Window window, TextBox box, double width, Look look)
    {
        _app = app; _mon = mon; _host = (ILaunchpad)window; _box = box; _look = look; _list.Width = width; Menu = a => { var m = Open(); Fill(m, a); m.IsOpen = true; };
        View = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; AutomationProperties.SetName(_box, L.T("Search apps"));
        _pause.Tick += (_, _) => { _pause.Stop(); if (_wanted) ReadFiles(); if (_asking) ReadInside(); };
        _box.TextChanged += (_, _) => { _selected = 0; _walked = false; Peek.Shut(); _inside = null; _pause.Stop(); _asking = app.Settings.SearchInside && !_noIndex && Inside.Question(_box.Text, 1) != null; _wanted = app.Settings.SearchFiles && _files == null && _box.Text.Trim().Length > 1; if (_asking || _wanted) _pause.Start(); Again(); };
        window.PreviewMouseMove += (_, e) => { var p = e.GetPosition(window); _moved = _pointer is { } was && was != p; _pointer = p; }; // rows that appear under a resting pointer are reported as a move too, and mustn't take the selection
    }
    /// <summary>Launchpad leaves: answers that are still on their way are dropped.</summary>
    public void End() { _ended = true; Peek.Shut(); _pause.Stop(); _stop.Cancel(); }

    /// <summary>Searches once more for what is in the box.</summary>
    public void Again()
    {
        if (Searching) Results(_box.Text.Trim()); else { _found = new(); _list.Children.Clear(); _rows.Clear(); _drawn.Clear(); _heads.Clear(); }
        Changed?.Invoke();
    }
    /// <summary>File names are read once, on another thread, when typing first pauses. Someone who types a few letters of an app and presses Enter never needs them.</summary>
    private async void ReadFiles()
    {
        if (_reading) return; _reading = true; var stop = _stop.Token; if (Keeps(_app.Settings) && _last != null) { _files = _last; Again(); } // those of last time at once, and the new ones a moment later
        var files = await Task.Run(() => FileNames.Read(stop)); if (Keeps(_app.Settings) && !stop.IsCancellationRequested) _last = files; if (_ended) return;
        _files = files; if (Searching) Again();
    }
    private static FileNames? _last; private static CancellationTokenSource _early = new(); internal static bool Prepared => _last != null;
    /// <summary>Whether the names may stay in memory: only in "Performance", and only if the user lets Launchpad search them.</summary>
    internal static bool Keeps(Settings s) => Motion.Fine && s.SearchFiles;
    /// <summary>For "Performance": the names of files are there before anyone asks.</summary>
    internal static async Task Prepare() { if (_last != null) return; var stop = _early.Token; var files = await Task.Run(() => FileNames.Read(stop)); if (!stop.IsCancellationRequested) _last = files; }
    /// <summary>Drops the names, and ends a reading that is still going on.</summary>
    internal static void Forget() { _last = null; _early.Cancel(); _early = new(); }
    /// <summary>Asks Windows' index for the words, once typing pauses. An answer that comes after more was typed is dropped.</summary>
    private async void ReadInside()
    {
        string q = _box.Text; var found = await Task.Run(() => Inside.Find(q, 12)); if (_ended || q != _box.Text) return;
        _noIndex = found == null; _inside = found; _asking = false; if (Searching) Again();
    }

    private TextBlock Line(string t, double size, double strength) { var l = new TextBlock { Text = t, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis }; _look.Ink(l, strength); return l; }
    private readonly Dictionary<Found, Border> _drawn = new(); private readonly Dictionary<(string, bool), TextBlock> _heads = new();
    /// <summary>What a row looks like. Two answers that look the same can share it, whatever they do.</summary>
    private static Found Face(Found f) => f with { Run = null };
    private void Results(string q)
    {
        _found = Search.Run(_app, q, _files, _inside); _selected = Math.Clamp(_selected, 0, Math.Max(0, _found.Count - 1)); _rows.Clear(); string section = ""; var want = new List<UIElement>(); var seen = new HashSet<Found>();
        foreach (var f in _found)
        {
            if (f.Section != section)
            {
                section = f.Section; bool first = _rows.Count == 0; if (!_heads.TryGetValue((section, first), out var head)) { head = Line(L.T(section), 12, 0.65); head.Margin = new Thickness(12, first ? 0 : 12, 0, 4); _heads[(section, first)] = head; }
                want.Add(want.Contains(head) ? Head(section) : head);
            }
            var face = Face(f); if (!seen.Add(face) || !_drawn.TryGetValue(face, out var box)) { box = Row(f); _drawn.TryAdd(face, box); }
            _rows.Add(box); want.Add(box);
        }
        if (_found.Count == 0) { var none = Line(L.T(_wanted && _files == null || _asking ? "Searching…" : "Nothing found"), 14, 0.7); none.TextAlignment = TextAlignment.Center; none.Margin = new Thickness(0, 30, 0, 30); want.Add(none); }
        // Only what is different is touched: what stays isn't measured, drawn or given its icon again.
        var now = _list.Children; var keep = want.ToHashSet(); for (int i = now.Count - 1; i >= 0; i--) if (!keep.Contains(now[i])) now.RemoveAt(i);
        for (int i = 0; i < want.Count; i++) { if (i < now.Count && now[i] == want[i]) continue; if (now.Contains(want[i])) now.Remove(want[i]); now.Insert(i, want[i]); }
        foreach (var gone in _drawn.Where(x => !keep.Contains(x.Value)).Select(x => x.Key).ToList()) _drawn.Remove(gone);
        Mark(true);
        TextBlock Head(string name) { var h = Line(L.T(name), 12, 0.65); h.Margin = new Thickness(12, 12, 0, 4); return h; }
    }
    private Border Row(Found f)
    {
        bool sum = f.Section == "Calculator"; FrameworkElement pic;
        if (f.App != null || f.Path != null) { var im = new Image { Width = 32, Height = 32 }; if (f.App != null) Load(im, f.App.ShellPath, f.App.Name, 32); else Load(im, f.Path!, "", 32); pic = im; } else { var glyph = Line(f.Glyph, 20, 1); glyph.FontFamily = Ui.Glyphs; glyph.Width = 32; glyph.TextAlignment = TextAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center; pic = glyph; }
        pic.Margin = new Thickness(0, 0, 14, 0); var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Line((sum ? "= " : "") + f.Title, sum ? 24 : 14.5, 1) } }; if (f.Detail.Length > 0 && !sum) text.Children.Add(Line(f.Detail, 11.5, 0.6));
        var row = new DockPanel(); DockPanel.SetDock(pic, Dock.Left); row.Children.Add(pic); row.Children.Add(text);
        var box = new Border { Child = row, Padding = new Thickness(12, 7, 12, 7), CornerRadius = Looks.R(10), Background = Brushes.Transparent }; AutomationProperties.SetName(box, f.Title); int At() => _rows.IndexOf(box); // its place changes while the row stays
        box.MouseMove += (_, _) => { int i = At(); if (_moved && i >= 0 && _selected != i) { _selected = i; Mark(false); } }; box.MouseLeftButtonUp += (_, e) => { e.Handled = true; if (At() is >= 0 and var i) Choose(i, false); };
        if (f.App != null && f.Key != null) box.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(f.App); };
        else if (f.Path is { } file) box.MouseRightButtonUp += (_, e) => { e.Handled = true; var m = Open(); m.Items.Add(Ui.Item("Open", () => { if (At() is >= 0 and var i) Choose(i, false); })); m.Items.Add(Ui.Item("Show in Explorer", () => { _host.Finish(); Downloads.Show(file); })); if (_app.Settings.WhoUses) m.Items.Add(Ui.Item("What is using it?", () => { _host.Finish(); Who.Tell(_app, file); })); m.IsOpen = true; };
        else if (f.Key != null) box.MouseRightButtonUp += (_, e) => { e.Handled = true; var m = Open(); m.Items.Add(Ui.Item("Open", () => { if (At() is >= 0 and var i) Choose(i, false); })); m.Items.Add(ShortName(f.Key, f.Title)); m.IsOpen = true; };
        return box;
    }
    private void Mark(bool scroll) { for (int i = 0; i < _rows.Count; i++) _look.Mark(_rows[i], i == _selected); if (scroll && _selected < _rows.Count) { if (_selected == 0) View.ScrollToTop(); else _rows[_selected].BringIntoView(); } }
    private async void Load(Image im, string path, string name, double dip) { var s = await Icons.GetAsync(path, name, (int)Math.Ceiling(dip * _mon.Scale)); if (!_ended) im.Source = s; }

    /// <summary>The keys for the list. False if there is nothing to choose from.</summary>
    public bool Press(Key k)
    {
        if (k == Key.Escape && Peek.Shut()) return true; if (_rows.Count == 0) return false;
        if (k == Key.Space && _app.Settings.Peek && Keyboard.Modifiers == ModifierKeys.None && _walked && _selected < _found.Count && _found[_selected].Path is { } file) { if (!Peek.Shut()) Peek.Show(file, _mon); return true; } // only once the arrow keys chose a file: before that a space belongs to the words
        if (k is not (Key.Enter or Key.Down or Key.Up)) return false;
        if (k == Key.Enter) { _app.Along.ByKey(); Choose(_selected, Keyboard.Modifiers == ModifierKeys.Control); } // Ctrl+Enter shows a file in its folder
        else { _selected = Math.Clamp(_selected + (k == Key.Down ? 1 : -1), 0, _rows.Count - 1); _walked = true; Mark(true); if (Peek.IsOpen) if (_found[_selected].Path is { } next) Peek.Show(next, _mon); else Peek.Shut(); }
        return true;
    }
    private void Choose(int i, bool folder)
    {
        if (i >= _found.Count) return; var f = _found[i];
        if (f.Run == null) { _box.Text = f.Title.Split(' ')[0]; _box.SelectAll(); return; } // a result goes into the box, ready to continue with or copy
        if (f.Key != null && Catalog.Find(f.Key) is { } app) { Run(app); return; }
        Learn.Used(_app.Settings, f.Key); _host.Finish(); if (folder && f.Path != null) Shell.Open("explorer.exe", $"/select,\"{f.Path}\""); else f.Run();
    }
    /// <summary>Opens an app. With Ctrl, Stage Manager leaves the current one where it is.</summary>
    public void Run(AppEntry a)
    {
        bool beside = Keyboard.Modifiers == ModifierKeys.Control && _app.Settings.Stage && a.IsProgram; Learn.Used(_app.Settings, a.Id); _host.Finish();
        void Start() { _app.Starting(a, _mon.Handle); a.Launch(); }
        if (beside) _app.Beside(a, Start); else Start();
    }

    /// <summary>A line of apps that often come next, and one of what was closed last. Worked out once Launchpad can be seen. It returns how many lines there are.</summary>
    /// <param name="room">How wide a line may be: what doesn't fit is left out.</param>
    public int Suggest(Panel into, double room)
    {
        if (_ended) return 0; var next = _app.Settings.Suggested ? _app.Well.Suggested(5) : new(); var gone = _app.Closed?.Items.Where(i => i.Folder != null || next.All(a => a.Id != i.App.Id)).Take(5).ToList() ?? new();
        return Chips(into, room, "Suggested", next.Select(a => (a.Name, a.ShellPath, (Action)(() => Run(a)), (AppEntry?)a, a.Name))) + Chips(into, room, "Recently closed", gone.Select(i => (i.Name, i.Folder ?? i.App.ShellPath, (Action)(() => { if (i.Folder != null) Reopen(i); else Run(i.App); }), i.Folder == null ? i.App : null, i.Folder ?? i.Name)));
    }
    private void Reopen(RecentlyClosed.Item i) { _host.Finish(); _app.Starting(i.App, _mon.Handle); Shell.Open(i.Folder!); }
    private int Chips(Panel lines, double room, string title, IEnumerable<(string Name, string Path, Action Do, AppEntry? App, string Tip)> from)
    {
        var all = from.ToList(); if (all.Count == 0) return 0; var into = new StackPanel { Orientation = Orientation.Horizontal, Height = 44, HorizontalAlignment = lines.HorizontalAlignment }; lines.Children.Add(into);
        var head = Line(L.T(title), 12.5, 0.65); head.VerticalAlignment = VerticalAlignment.Center; head.Margin = new Thickness(0, 0, 12, 0); into.Children.Add(head);
        foreach (var (called, path, act, app, tip) in all)
        {
            var im = new Image { Width = 26, Height = 26, Margin = new Thickness(0, 0, 9, 0) }; Load(im, path, called, 26); var name = Line(called, 13, 1); name.MaxWidth = 130; name.VerticalAlignment = VerticalAlignment.Center;
            var b = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { im, name } }, act, new Thickness(11, 7, 13, 7), 12); _look.Chip(b); b.Margin = new Thickness(0, 0, 8, 0); b.VerticalAlignment = VerticalAlignment.Center; if (tip != called) b.ToolTip = tip; b.MouseRightButtonUp += (_, e) => { e.Handled = true; if (app != null) Menu(app); };
            AutomationProperties.SetName(b, L.T(title) + ": " + called); into.Children.Add(b); into.Measure(new Size(double.PositiveInfinity, 44)); if (into.DesiredSize.Width - 8 /* the last margin */ <= room) continue; into.Children.Remove(b); break;
        }
        return 1;
    }

    // ---- menus ---------------------------------------------------------------------------------------------

    /// <summary>A menu that keeps Launchpad open.</summary>
    public ContextMenu Open() { var m = new ContextMenu(); Ui.AtPointer(m, (Window)_host); Busy = true; m.Closed += (_, _) => Busy = false; return m; }
    /// <summary>What can be done with an app in either form.</summary>
    public void Fill(ContextMenu m, AppEntry a)
    {
        m.Items.Add(Ui.Item("Open", () => Run(a))); m.Items.Add(Ui.Item("Keep in dock", () => _app.TogglePin(a.Id), true, _app.Settings.Pins.Contains(a.Id))); m.Items.Add(ShortName(a.Id, a.Name));
        if (a.Exe != null) m.Items.Add(Ui.Item("Run as administrator", () => { _host.Finish(); Shell.Open(a.Exe, "", true); }));
        if (Removal.Offers(a)) { m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Uninstall…", () => { _host.Finish(); Removal.Ask(_app, a); })); }
    }
    private MenuItem ShortName(string key, string name) => Ui.Item("Short name…", () => { _host.Finish(); LaunchpadWindow.AskShortName(_app, key, name, null); });
}
