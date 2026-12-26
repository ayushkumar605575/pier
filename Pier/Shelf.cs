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

/// <summary>Files put aside on the island. Only where they are is kept, in shelf.json; the files themselves stay where they were.</summary>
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
        _all!.AddRange(fresh.Take(room)); if (fresh.Count > 0 && room > 0) Save(); if (fresh.Count > room) Osd.Message("\uE783", L.T("The shelf can hold up to {0} files", Most), null);
    }
    public static void Remove(string file) { if (All.Contains(file)) { _all!.Remove(file); Save(); Drop(file); } }
    public static void Clear() { if (All.Count > 0) { var all = All.ToList(); _all!.Clear(); Save(); all.ForEach(Drop); } }
    /// <summary>Copied pictures that the user put here. In Pier's own folder, because Pictures is often sent to OneDrive.</summary>
    private static string Own => Path.Combine(Settings.Dir, "shelf");
    /// <summary>A copied picture becomes a file, since the shelf only knows places. It is deleted when it leaves the shelf. False if it couldn't be saved.</summary>
    public static async Task<bool> Keep(Func<byte[]?> picture)
    {
        string? made = await Task.Run(() =>
        {
            if (picture() is not { } png) return null; string file = Path.Combine(Own, $"{DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            try { Directory.CreateDirectory(Own); using var f = new FileStream(file, FileMode.CreateNew); f.Write(png); return file; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        });
        if (made == null) return false; Add(new[] { made }); if (!All.Contains(made)) Drop(made); return true;
    }
    private static void Drop(string file) { try { if (string.Equals(Path.GetDirectoryName(file), Own, StringComparison.OrdinalIgnoreCase)) File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>Forgets files that were deleted or moved. Looked at on another thread, because a drive may take a while to answer.</summary>
    public static async void Prune()
    {
        var now = All.ToList(); var gone = await Task.Run(() => now.Where(p => Path.GetPathRoot(p) is { } root && Directory.Exists(root) /* an unplugged disk may come back */ && !File.Exists(p) && !Directory.Exists(p)).ToList());
        if (gone.Count > 0 && _all!.RemoveAll(gone.Contains) > 0) Save();
    }
    internal static void Demo(List<string>? files) => _all = files;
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
        w.AllowDrop = true; bool Fits(DragEventArgs e) => app.Settings.Island && app.Settings.IslandShelf && app.IslandReady && !app.Island.Taking && e.Data.GetDataPresent(DataFormats.FileDrop);
        void Over(object _, DragEventArgs e) { bool fits = Fits(e); e.Effects = !fits ? DragDropEffects.None : e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy; e.Handled = true; if (fits) app.Island.Hover(true); }
        w.DragEnter += Over; w.DragOver += Over; w.DragLeave += (_, _) => app.Island.Hover(false);
        w.Drop += (_, e) => { bool fits = Fits(e); app.Island.DropDone(); e.Handled = true; if (fits && e.Data.GetData(DataFormats.FileDrop) is string[] files) Add(files); };
    }
}

internal sealed partial class IslandWindow
{
    private View Files()
    {
        var text = Line(12, 120); text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), Mark("shelf", 12), text), Fill = () => Set(text, Shelf.All.Count == 1 ? Path.GetFileName(Shelf.All[0].TrimEnd('\\')) : L.T("{0} files", Shelf.All.Count)) };
    }
    private View ShelfOpen()
    {
        Shelf.Prune(); var tiles = new WrapPanel { ItemWidth = 66, HorizontalAlignment = HorizontalAlignment.Center }; string had = "";
        var hint = Ui.Label("Drag a file out, or right-click to remove it", 11, "SubText"); hint.TextTrimming = TextTrimming.CharacterEllipsis; var clear = Ui.Button(Ui.Label("Clear", 11.5), Shelf.Clear, new Thickness(9, 4, 9, 4)); AutomationProperties.SetName(clear, L.T("Clear the shelf"));
        var foot = new DockPanel { Margin = new Thickness(6, 4, 0, 0) }; DockPanel.SetDock(clear, Dock.Right); foot.Children.Add(clear); foot.Children.Add(hint);
        void Fill()
        {
            string now = string.Join("|", Shelf.All); if (now == had) return; had = now; tiles.Children.Clear(); tiles.Width = 66 * Math.Clamp(Shelf.All.Count, 4, 6); foreach (var f in Shelf.All) tiles.Children.Add(Tile(f));
        }
        return new View { Root = new StackPanel { Margin = new Thickness(14, 12, 14, 8), Children = { tiles, foot } }, Fill = Fill };
    }
    private Border Tile(string path)
    {
        string name = Path.GetFileName(path.TrimEnd('\\')); if (name.Length == 0) name = path; var pic = new Image { Width = 40, Height = 40, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality); Load();
        var text = Line(10.5, 58); text.Text = name; text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(0, 5, 0, 0); Point? press = null;
        var b = Ui.Button(new StackPanel { Children = { pic, text } }, () => { if (_taking) return; Unpoint(); Shell.Open(path); }, new Thickness(2, 6, 2, 5), 8); b.ToolTip = _app.Settings.Peek ? path + "\n" + L.T("Space bar: preview") : path; AutomationProperties.SetName(b, name); b.MouseEnter += (_, _) => Point(path); b.MouseLeave += (_, _) => { if (!Peek.IsOpen) Unpoint(); };
        b.MouseLeftButtonDown += (_, e) => { press = e.GetPosition(this); e.Handled = true; b.CaptureMouse(); }; b.PreviewMouseLeftButtonUp += (_, _) => b.ReleaseMouseCapture(); b.MouseRightButtonUp += (_, e) => { e.Handled = true; Shelf.Remove(path); };
        b.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { press = null; return; } if (press is not { } from || _taking || (e.GetPosition(this) - from).Length < 8) return;
            press = null; Unpoint(); _taking = _state.Taking = true; try { DragDrop.DoDragDrop(b, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Link); } catch (System.Runtime.InteropServices.COMException) { } /* the other program failed */ finally { _taking = _state.Taking = false; if (!_closed && !Pointed) { _leave.Stop(); _leave.Start(); } } // never a move, so a slip can't lose a file
        };
        return b; async void Load() => pic.Source = await Icons.PictureAsync(path, (int)Math.Ceiling(40 * _mon.Scale));
    }
    private bool _taking;

    // The island doesn't have the keyboard, so the space bar is borrowed while the pointer rests on a file: for five seconds, or until the preview closes. Every way of leaving goes through Unpoint.
    private string? _on; private DispatcherTimer? _lends; private IntPtr _onOver;
    private void Point(string path)
    {
        if (!_app.Settings.Peek || _state.Asked || _state.Taking || _closed) return; bool had = _on != null; _on = path; if (Peek.IsOpen) { Preview(path); return; }
        if (_lends == null) { _lends = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) }; _lends.Tick += (_, _) => { _lends.Stop(); if (!Peek.IsOpen) Unpoint(); }; } _lends.Stop(); _lends.Start(); if (had) return;
        _onOver = _app.Tracker.Foreground; _app.Tracker.ForegroundChanged += Turned; _app.LendKeys(k => { if (_on is not { } file) return; if (Peek.IsOpen) Unpoint(); else if (k == 0x20) { Preview(file); _app.LendMore(0x1B); } }, 0x20);
    }
    private void Preview(string path) => Peek.Show(path, _mon, _mon.Bounds.Top + (int)((_h.To + 10) * _mon.Scale), Unpoint);
    private void Turned() { if (_app.Tracker.Foreground != _onOver) Unpoint(); }
    private void Unpoint() { if (_on == null) return; _on = null; _lends?.Stop(); _app.Tracker.ForegroundChanged -= Turned; _app.LendKeys(null); Peek.Shut(); }
    /// <summary>Asked of Windows: after a drag, WPF doesn't know yet where the pointer went.</summary>
    private bool Pointed => In(_shape.Rect); private bool In(Rect r) => r.Height > 0 && Native.GetCursorPos(out var p) && r.Contains(PointFromScreen(new Point(p.X, p.Y)));
    private View Dropping()
    {
        var text = Ui.Label("Drop files here", 13); text.Margin = new Thickness(11, 0, 0, 1);
        return new View { Root = Row(46, new Thickness(34, 0, 36, 0), Mark("shelf", 17), text), Fill = () => text.SetResourceReference(TextBlock.ForegroundProperty, _state.Hovered ? "Accent" : "Text") };
    }
}
