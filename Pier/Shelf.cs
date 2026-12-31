using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Files put aside on the island. Only where they are is kept, in shelf.json; the files themselves stay where they were. With Settings.Shelves it also has the
/// newest files and pictures that were copied. Those are in memory only, until the user pins one.
/// </summary>
internal static class Shelf
{
    public const int Most = 12; private static List<string>? _all; private static string FilePath => Path.Combine(Settings.Dir, "shelf.json");
    public static event Action? Changed;

    public static IReadOnlyList<string> All
    {
        get
        {
            if (_all != null) return _all;
            try { _all = File.Exists(FilePath) ? (JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? new()).Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p)).Take(Most).ToList() : new(); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { _all = new(); }
            return _all;
        }
    }
    public static void Add(IEnumerable<string> files)
    {
        var fresh = files.Where(f => !All.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList(); int room = Most - All.Count;
        _all!.AddRange(fresh.Take(room)); if (fresh.Count > 0 && room > 0) Save(); Leave(c => c.Files?.All(Has) == true); if (fresh.Count > room) Osd.Message("\uE783", L.T("The shelf can hold up to {0} files", Most), null);
    }
    public static void Remove(string file) { if (All.Contains(file)) { _all!.Remove(file); Save(); Drop(file); } }
    public static void Clear() { Forget(); if (All.Count > 0) { var all = All.ToList(); _all!.Clear(); Save(); all.ForEach(Drop); } }
    private static bool Has(string file) => All.Contains(file, StringComparer.OrdinalIgnoreCase);
    public static bool Any => All.Count + _copied.Count > 0;
    /// <summary>Copied pictures that the user put here. In Pier's own folder, because Pictures is often sent to OneDrive.</summary>
    private static string Own => Path.Combine(Settings.Dir, "shelf");
    /// <summary>A copied picture becomes a file, since the shelf only knows places. It is deleted when it leaves the shelf. False if it couldn't be saved.</summary>
    public static async Task<bool> Keep(Func<byte[]?> picture)
    {
        string? made = await Task.Run(() =>
        {
            if (picture() is not { } png) return null; string name = Path.Combine(Own, $"{DateTime.Now:yyyy-MM-dd HH.mm.ss}"), file = name + ".png";
            try { Directory.CreateDirectory(Own); for (int i = 2; File.Exists(file); i++) file = $"{name} ({i}).png"; /* two within a second */ using var f = new FileStream(file, FileMode.CreateNew); f.Write(png); return file; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        });
        if (made == null) return false; Add(new[] { made }); if (!All.Contains(made)) Drop(made); return true;
    }
    /// <summary>One that was a copied picture, in Pier's own folder.</summary>
    public static bool Saved(string file) => string.Equals(Path.GetDirectoryName(file), Own, StringComparison.OrdinalIgnoreCase);
    private static void Drop(string file) { try { if (Saved(file)) File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>Forgets files that were deleted or moved. Looked at on another thread, because a drive may take a while to answer.</summary>
    public static async void Prune()
    {
        var now = All.Concat(_copied.SelectMany(c => c.Files ?? new())).ToList(); var gone = await Task.Run(() => now.Where(p => Path.GetPathRoot(p) is { } root && Directory.Exists(root) /* an unplugged disk may come back */ && !File.Exists(p) && !Directory.Exists(p)).ToList());
        if (gone.Count == 0) return; if (_all!.RemoveAll(gone.Contains) > 0) Save(); Leave(c => c.Files?.All(gone.Contains) == true);
    }
    internal static void Demo(List<string>? files, IEnumerable<Clip>? copied = null) { _all = files; _copied.Clear(); if (copied != null) _copied.AddRange(copied); }

    // ---- what was copied -----------------------------------------------------------------------------------

    public const int MostCopied = 6; private const long MostBytes = 24 << 20; private static readonly List<Clip> _copied = new(); private static readonly Dictionary<Clip, Task<string?>> _lent = new();
    /// <summary>The newest first. In memory only, and gone when Pier closes.</summary>
    public static IReadOnlyList<Clip> Copied => _copied;
    public static void Put(Clip c)
    {
        if (c.Files?.All(Has) == true) return; /* kept already */ if (c.Picture != null && _given.FindIndex(g => g.Of.TryGetTarget(out var o) && c.Same(o)) is >= 0 and var i) { _lent[c] = _given[i].File; _given.RemoveAt(i); } /* copied again: it still has its file */ foreach (var o in _copied.Where(c.Same).ToList()) Release(o); _copied.Insert(0, c);
        while (_copied.Count > MostCopied || _copied.Count > 1 && _copied.Sum(x => x.Picture?.LongLength ?? 0) > MostBytes) Release(_copied[^1]); Changed?.Invoke();
    }
    /// <summary>It was dragged out, so it isn't needed here any more. The file of a picture stays for now, because the program that got it may read it only later.</summary>
    public static void Taken(Clip c)
    {
        if (!_copied.Remove(c)) return; if (_lent.Remove(c, out var made)) { _given.Add((new(c), made)); if (_given.Count > MostCopied) { Delete(_given[0].File); _given.RemoveAt(0); } } Changed?.Invoke();
    }
    /// <summary>The files of the last pictures that were dragged out. Weak, so that they don't keep the pictures themselves in memory.</summary>
    private static readonly List<(WeakReference<Clip> Of, Task<string?> File)> _given = new();
    private static void Ungive(Func<WeakReference<Clip>, bool> which) { foreach (var g in _given.Where(g => which(g.Of)).ToList()) { _given.Remove(g); Delete(g.File); } }
    public static void Leave(Func<Clip, bool> which) { Ungive(w => w.TryGetTarget(out var c) && which(c)); var go = _copied.Where(which).ToList(); if (go.Count == 0) return; go.ForEach(Release); Changed?.Invoke(); }
    public static void Forget() { Ungive(_ => true); Leave(_ => true); }
    /// <summary>The user wants to keep it: from then on it is like a file that was dropped here.</summary>
    public static async void Pin(Clip c)
    {
        if (!_copied.Contains(c) || !_pinning.Add(c)) return; /* clicked twice */ try { await Keep(c); } finally { _pinning.Remove(c); }
    }
    private static readonly HashSet<Clip> _pinning = new();
    private static async Task Keep(Clip c)
    {
        if (All.Count + (c.Files?.Count(f => !Has(f)) ?? 1) > Most) { Osd.Message("\uE783", L.T("The shelf can hold up to {0} files", Most), null); return; }
        if (c.Files is { } files) Add(await Task.Run(() => files.Where(f => File.Exists(f) || Directory.Exists(f)).ToList())); else if (!await Keep(() => c.Picture)) { Osd.Message("\uE783", L.T("The picture couldn't be saved"), null); return; }
        Leave(x => x == c);
    }
    /// <summary>Back to what was just copied. A saved picture is only in memory again.</summary>
    public static async void Unpin(string file)
    {
        var c = new Clip { At = DateTime.Now }; if (!Saved(file)) c.Files = new() { file };
        else if ((c.Picture = await Task.Run(() => { try { return File.ReadAllBytes(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } })) == null) return;
        if (!All.Contains(file)) return; Remove(file); Put(c);
    }
    /// <summary>A copied picture as a file, made only when it is dragged out, opened or looked at. It goes when the picture leaves the shelf (later if it was dragged out, see Taken), and at the latest when Pier closes.</summary>
    public static Task<string?> FileOf(Clip c)
    {
        if (_lent.TryGetValue(c, out var known) && !(known.IsCompleted && known.Result == null)) return known;
        return _lent[c] = Task.Run(() =>
        {
            string file = Path.Combine(Lent, $"{c.At:yyyy-MM-dd HH.mm.ss}"); try { Directory.CreateDirectory(Lent); for (int i = 2; File.Exists(file + ".png"); i++) file = Path.Combine(Lent, $"{c.At:yyyy-MM-dd HH.mm.ss} ({i})"); File.WriteAllBytes(file + ".png", c.Picture!); return (string?)(file + ".png"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        });
    }
    private static string Lent => Path.Combine(Own, "copied");
    private static void Release(Clip c)
    {
        _copied.Remove(c); if (_lent.Remove(c, out var made)) Delete(made);
    }
    private static void Delete(Task<string?> made) => made.ContinueWith(m => { if (m.Result is { } f) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } /* in use: Sweep has it later */ }, TaskScheduler.Default);
    /// <summary>At the start and at the end: nothing that was only copied stays on the disk.</summary>
    public static void Sweep() { try { if (Directory.Exists(Lent)) Directory.Delete(Lent, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    private static void Save()
    {
        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_all, new JsonSerializerOptions { WriteIndented = true })); File.Move(FilePath + ".tmp", FilePath, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it still works until Pier closes
        Changed?.Invoke();
    }

    // ---- dropping, on the island and on the top bar --------------------------------------------------------

    /// <summary>Lets a window take files for the shelf. Always as a link, never a move, so that nothing happens to the file itself.</summary>
    public static void Accept(Window w, App app)
    {
        w.AllowDrop = true; bool Asks(DragEventArgs e) => w is IslandWindow i && i.OverAsk(e); bool Fits(DragEventArgs e) => app.Settings.Island && app.Settings.IslandShelf && app.IslandReady && !app.Island.Taking && e.Data.GetDataPresent(DataFormats.FileDrop);
        void Over(object _, DragEventArgs e) { bool fits = Fits(e); e.Effects = !fits ? DragDropEffects.None : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy; e.Handled = true; if (fits) { app.Island.Aim(Asks(e)); app.Island.Hover(true); } }
        w.DragEnter += Over; w.DragOver += Over; w.DragLeave += (_, _) => app.Island.Hover(false);
        w.Drop += (_, e) => { bool fits = Fits(e), asks = fits && Asks(e); app.Island.DropDone(asks); e.Handled = true; if (fits && e.Data.GetData(DataFormats.FileDrop) is string[] files) if (asks) { if (files.Length > 0) Who.Tell(app, files[0]); } else Add(files); };
    }
}

internal sealed partial class IslandWindow
{
    private View Files()
    {
        var text = Line(12, 120); text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("shelf", 12), text), Fill = () => { int n = Shelf.All.Count + Shelf.Copied.Count; Set(text, n != 1 ? L.T("{0} files", n) : Shelf.All.Count == 1 ? ClipWindow.Named(Shelf.All[0]) : Shelf.Copied[0].Picture != null ? L.T("Picture") : ClipWindow.Called(Shelf.Copied[0])); } };
    }
    private const double TileWide = 65, TileGap = 4;
    /// <summary>With copies: those in a row of their own, above what is kept. Without them it is as it always was.</summary>
    private View ShelfBoth()
    {
        Shelf.Prune(); string had = ""; int wide = 0; var name = Line(13.5, 200); name.FontWeight = FontWeights.SemiBold; name.Text = L.T("Shelf"); var many = Line(12, 60, "SubText"); many.Margin = new Thickness(8, 1, 0, 0); many.HorizontalAlignment = HorizontalAlignment.Left;
        var clear = Ui.Button(Ui.Label("Clear all", 12), () => { Unpoint(); Shelf.Forget(); }, new Thickness(9, 5, 9, 6), 13); string told = L.T(_state.Splits ? "Take what I copied off the shelf. What is kept stays." : "Take the screenshots off the shelf. The files stay where they are."); clear.ToolTip = told; AutomationProperties.SetName(clear, told);
        var top = new DockPanel { Margin = new Thickness(5, 0, TileGap, 1), MinHeight = 28 }; DockPanel.SetDock(clear, Dock.Right); top.Children.Add(clear); top.Children.Add(name); top.Children.Add(many);
        (TextBlock Head, WrapPanel Row) Part(string t) { var h = Line(11, 300, "SubText"); h.Text = L.T(t); h.Margin = new Thickness(5, 2, 0, 3); h.HorizontalAlignment = HorizontalAlignment.Left; return (h, new WrapPanel { ItemWidth = TileWide + TileGap, HorizontalAlignment = HorizontalAlignment.Left }); }
        var copied = Part(_state.Splits ? "Just copied" : "New screenshots"); var kept = Part("Kept");
        void Fill()
        {
            string now = string.Join("|", Shelf.Copied.Select(c => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c) + (c.Cut ? "x" : ""))) + "||" + string.Join("|", Shelf.All); if (now == had) return; had = now; Set(many, (Shelf.Copied.Count + Shelf.All.Count).ToString()); clear.Visibility = Shelf.Copied.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            wide = Math.Max(wide, Math.Clamp(Math.Max(Shelf.Copied.Count, Shelf.All.Count), 4, 6)); /* never narrower while it is open, or "Clear all" would leave the pointer outside */ copied.Row.Width = kept.Row.Width = top.Width = wide * (TileWide + TileGap); top.Width -= 5 + TileGap; Show(copied, Shelf.Copied.Select(c => Tile(null, c))); Show(kept, Shelf.All.Select(f => Tile(f, null)));
        }
        void Show((TextBlock Head, WrapPanel Row) part, IEnumerable<Border> tiles) { part.Row.Children.Clear(); foreach (var t in tiles) part.Row.Children.Add(t); part.Head.Visibility = part.Row.Visibility = part.Row.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
        return new View { Root = new StackPanel { Margin = new Thickness(14, 9, 14 - TileGap, 9), Children = { top, copied.Head, copied.Row, kept.Head, kept.Row } }, Fill = Fill };
    }
    private View ShelfOpen()
    {
        if (_state.Both) return ShelfBoth();
        Shelf.Prune(); var tiles = new WrapPanel { ItemWidth = 66, HorizontalAlignment = HorizontalAlignment.Center }; string had = "";
        var hint = Ui.Label(_app.Settings.ShelfJobs ? "Drag a file out, or right-click for more" : "Drag a file out, or right-click to remove it", 11, "SubText"); hint.TextTrimming = TextTrimming.CharacterEllipsis; var clear = Ui.Button(Ui.Label("Clear", 11.5), Shelf.Clear, new Thickness(9, 4, 9, 4)); AutomationProperties.SetName(clear, L.T("Clear the shelf"));
        var foot = new DockPanel { Margin = new Thickness(6, 4, 0, 0) }; DockPanel.SetDock(clear, Dock.Right); foot.Children.Add(clear); foot.Children.Add(hint);
        void Fill()
        {
            string now = string.Join("|", Shelf.All); if (now == had) return; had = now; tiles.Children.Clear(); tiles.Width = 66 * Math.Clamp(Shelf.All.Count, 4, 6); foreach (var f in Shelf.All) tiles.Children.Add(Tile(f, null));
        }
        return new View { Root = new StackPanel { Margin = new Thickness(14, 12, 14, 8), Children = { tiles, foot } }, Fill = Fill };
    }
    /// <summary>A kept file, or one copy: a picture, or one or more files.</summary>
    private Border Tile(string? kept, Clip? copy)
    {
        var files = kept != null ? new List<string> { kept } : copy!.Files; string path = files?[0] ?? $"?{copy!.At.Ticks}", name = files == null || kept != null && Shelf.Saved(kept) ? L.T("Picture") : files.Count > 1 ? L.T("{0} files", files.Count) : Path.GetFileName(path.TrimEnd('\\')); if (name.Length == 0) name = path; bool both = _state.Both; Task<string?>? made = null; if (both) return Both();
        var text = Name(5); var b = Ui.Button(new StackPanel { Children = { Face(40), text } }, Open, new Thickness(2, 6, 2, 5), 8); Handle(b); return b;

        FrameworkElement Face(double size)
        {
            if (copy?.Picture is { } png) { var p = new Border { Width = 50, Height = size, CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Center }; Paint(); return p; async void Paint() { if (await ClipWindow.Small(png, (int)Math.Ceiling(size * _mon.Scale)) is { } img) p.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; } }
            var i = new Image { Width = both ? 50 : size, Height = size, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality); Load(); return i; async void Load() => i.Source = await Icons.PictureAsync(path, (int)Math.Ceiling(size * _mon.Scale));
        }
        TextBlock Name(double above) { var t = Line(10.5, 58); t.Text = name; t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, above, 0, 0); return t; }
        Border Both()
        {
            var pin = Ui.Button(new Border { Background = Shade, CornerRadius = new CornerRadius(5), Padding = new Thickness(3, 2, 3, 2), Child = Ui.Glyph(kept != null ? "\uE841" : "\uE718", 10) }, () => { Unpoint(); if (kept != null) Shelf.Unpin(kept); else Shelf.Pin(copy!); }, new Thickness(1), 6); string what = L.T(kept != null ? "Unpin" : "Keep it on the shelf"); pin.ToolTip = what; AutomationProperties.SetName(pin, what + ": " + name);
            pin.HorizontalAlignment = HorizontalAlignment.Right; pin.VerticalAlignment = VerticalAlignment.Top; pin.Margin = new Thickness(0, 1, 1, 0); pin.MouseLeftButtonDown += (_, e) => e.Handled = true; /* or the tile takes the mouse */ double rest = kept != null ? 0.6 : 0; pin.Opacity = rest; // never gone, so that Narrator finds it
            var t = new Knob(Open) { Width = TileWide, Margin = new Thickness(0, 0, TileGap, TileGap), CornerRadius = Looks.R(10), Background = Card, HorizontalAlignment = HorizontalAlignment.Left, Child = new Grid { Children = { new StackPanel { Margin = new Thickness(2, 6, 2, 5), Children = { Face(34), Name(3) } }, pin } } }; if (copy?.Cut == true) ((Grid)t.Child).Children.Add(new Border { Background = Shade, CornerRadius = new CornerRadius(5), Padding = new Thickness(3, 2, 3, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 2, 0, 0), IsHitTestVisible = false, Child = Ui.Glyph("\uE8C6", 10) }); // it will be moved
            t.MouseEnter += (_, _) => { t.Background = CardOver; pin.Opacity = 1; }; t.MouseLeave += (_, _) => { t.Background = Card; pin.Opacity = rest; }; t.MouseLeftButtonUp += (_, e) => { e.Handled = true; Open(); }; Handle(t); return t;
        }
        async void Open()
        {
            if (_taking) return; Unpoint(); if (files is { Count: > 1 }) Downloads.Show(path); else if (files != null) Shell.Open(path); else if (await Shelf.FileOf(copy!) is { } f) Shell.Open(f); else Osd.Message("\uE783", L.T("The picture couldn't be saved"), null);
        }
        void Off() { if (kept != null) Shelf.Remove(kept); else Shelf.Leave(c => c == copy); }
        async void Jobs()
        {
            bool folder = false, gone = false; if (files != null) (folder, gone) = await Task.Run(() => (files.Any(Directory.Exists), !files.All(f => File.Exists(f) || Directory.Exists(f)))); if (_closed) return; // the drive may be asleep
            var m = _menu = new ContextMenu(); if (!gone) { foreach (var i in FileJobs.For(_app, (IReadOnlyList<string>?)files ?? new[] { "?.png" }, folder, async () => files?.ToArray() ?? (await Shelf.FileOf(copy!) is { } f ? new[] { f } : null))) m.Items.Add(i); m.Items.Add(new Separator()); }
            m.Items.Add(Ui.Item("Take it off the shelf", Off)); Ui.Open(this, m);
        }
        void Handle(Border b)
        {
            Point? press = null; string tip = files == null ? copy!.At.ToString("t") : string.Join("\n", files.Take(8)); if (_app.Settings.Peek) tip += "\n" + L.T("Space bar: preview"); if (both) tip += "\n" + L.T(_app.Settings.ShelfJobs ? "Drag a file out, or right-click for more" : "Drag a file out, or right-click to remove it"); if (copy?.Cut == true) { string cut = L.T("Cut: dragging it out moves it"); tip += "\n" + cut; AutomationProperties.SetHelpText(b, cut); } b.ToolTip = tip; AutomationProperties.SetName(b, name);
            b.MouseEnter += (_, _) => Point(path, files == null ? copy : null); b.MouseLeave += (_, _) => { if (!Peek.IsOpen) Unpoint(); };
            b.MouseLeftButtonDown += (_, e) => { press = e.GetPosition(this); e.Handled = true; b.CaptureMouse(); if (files == null) made = Shelf.FileOf(copy!); }; b.PreviewMouseLeftButtonUp += (_, _) => b.ReleaseMouseCapture(); b.MouseRightButtonUp += (_, e) => { e.Handled = true; Unpoint(); if (_app.Settings.ShelfJobs) Jobs(); else Off(); };
            b.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) { press = null; return; } if (press is not { } from || _taking || (e.GetPosition(this) - from).Length < 8) return;
                string[]? give = files?.ToArray() ?? (made is { IsCompletedSuccessfully: true, Result: { } f } ? new[] { f } : null); if (give == null) return; // the picture is still being written; the next movement asks again
                press = null; Unpoint(); _taking = _state.Taking = true; var how = DragDropEffects.None; try { how = copy?.Cut == true ? Drag.Out(copy) : Drag.Out(DataFormats.FileDrop, give, files == null ? DragDropEffects.Copy : DragDropEffects.Copy | DragDropEffects.Link); } finally { _taking = _state.Taking = false; if (!_closed && !Pointed) { _leave.Stop(); _leave.Start(); } } // a move only for what the user cut, so a slip can't lose a file
                if (copy == null || how == DragDropEffects.None) return; /* what is kept stays */ if (how == DragDropEffects.Move) _ = Task.Run(() => Board.Moved(copy)); if (_app.Settings.ShelfOnce || how == DragDropEffects.Move /* it isn't there any more */) Shelf.Taken(copy);
            };
        }
    }
    private bool _taking; private Border? _ask;
    /// <summary>The file is over the half that asks who uses it.</summary>
    internal bool OverAsk(DragEventArgs e) => _view?.Key == "drop" && _ask is { IsVisible: true } a && new Rect(a.RenderSize).Contains(e.GetPosition(a));

    // The island doesn't have the keyboard, so the space bar is borrowed while the pointer rests on a file: for five seconds, or until the preview closes. Every way of leaving goes through Unpoint.
    private string? _on; private Clip? _onCopy; private DispatcherTimer? _lends; private IntPtr _onOver;
    private void Point(string path, Clip? copy)
    {
        if (!_app.Settings.Peek || _state.Asked || _state.Taking || _closed) return; bool had = _on != null; _on = path; _onCopy = copy; if (Peek.IsOpen) { Preview(path); return; }
        if (_lends == null) { _lends = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; _lends.Tick += (_, _) => { _lends.Stop(); if (!Peek.IsOpen) Unpoint(); }; } _lends.Stop(); _lends.Start(); if (had) return;
        _onOver = _app.Tracker.Foreground; _app.Tracker.ForegroundChanged += Turned; _app.LendKeys(k => { if (_on is not { } file) return; if (Peek.IsOpen) Unpoint(); else if (k == 0x20) { Preview(file); _app.LendMore(0x1B); } }, 0x20);
    }
    private async void Preview(string path)
    {
        if (_onCopy is { } c) { string on = path; if (await Shelf.FileOf(c) is not { } f || _on != on || _closed) return; path = f; }
        Peek.Show(path, _mon, _mon.Bounds.Top + (int)((_h.To + 10) * _mon.Scale), Unpoint);
    }
    private void Turned() { if (_app.Tracker.Foreground != _onOver) Unpoint(); }
    private void Unpoint() { if (_on == null) return; _on = null; _onCopy = null; _lends?.Stop(); _app.Tracker.ForegroundChanged -= Turned; _app.LendKeys(null); Peek.Shut(); }
    /// <summary>Asked of Windows: after a drag, WPF doesn't know yet where the pointer went.</summary>
    private bool Pointed => In(_shape.Rect); private bool In(Rect r) => r.Height > 0 && Native.GetCursorPos(out var p) && r.Contains(PointFromScreen(new Point(p.X, p.Y)));
    private View Dropping()
    {
        var text = Ui.Label("Drop files here", 13); text.Margin = new Thickness(11, 0, 0, 1); _ask = null;
        if (!_app.Settings.WhoUses) return new View { Root = Row(46, new Thickness(34, 0, 36, 0), Mark("shelf", 17), text), Fill = () => text.SetResourceReference(TextBlock.ForegroundProperty, _state.Hovered ? "Accent" : "Text") };
        var ask = Line(13, 170); ask.Text = L.T("What is using it?"); ask.Margin = new Thickness(11, 0, 0, 1); var sign = Ui.Glyph(Who.Glyph, 16); sign.Foreground = Orange; Border Half(StackPanel p) => new() { Child = p, CornerRadius = new CornerRadius(17), Margin = new Thickness(5, 0, 5, 5), Background = Faint };
        var left = Half(Row(41, new Thickness(18, 0, 18, 0), Mark("shelf", 17), text)); _ask = Half(Row(41, new Thickness(18, 0, 18, 0), sign, ask)); var right = _ask; right.Margin = new Thickness(0, 0, 5, 5);
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } }, Fill = () => { left.Background = _state.Hovered && !_state.Asks ? CardOver : Faint; right.Background = _state.Hovered && _state.Asks ? CardOver : Faint; } };
    }
}
