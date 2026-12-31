using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// Switching from the keyboard: hold the shortcut, move with the arrow keys, let go to switch. The window has the keyboard
/// only while it is open, like any other window, so no keyboard hook is needed. Windows draws the pictures.
/// Typing finds a window; from then on it stays open without the held keys. W closes the chosen window, M minimizes it.
/// </summary>
internal abstract class KeySwitcher : Window
{
    private static KeySwitcher? _now; private readonly string _action; private readonly ModifierKeys _held; private readonly IntPtr _before; private bool _ready;
    protected readonly App Pier; protected readonly IntPtr Hwnd; protected readonly double K; protected readonly Native.MonitorInfo Mon; protected readonly List<Border> Tiles = new(); protected int At = -1; protected bool Done;
    protected readonly List<Win> All; protected readonly List<IntPtr> Small = new(); protected readonly Canvas Room = new(); protected int Cols = 1, Most = int.MaxValue; // a tile and a picture for each window; how many tiles stand in a row, and how many fit in all
    private readonly List<TextBlock> _names = new(); private readonly List<string> _words = new(); private readonly HashSet<int> _gone = new(); private List<int> _seen = new(); private readonly TextBlock _line = Ui.Label("", 12.5, "SubText"); private string _text = ""; private bool _finding, _free;
    private bool Finds => Pier.Settings.SwitchFind; private bool Acts => Pier.Settings.SwitchActs;
    // In the look "Soft" it is glass, and each picture has a round frame. A window that Windows blends can't hold live pictures reliably, so they are in one of their own just above.
    protected readonly bool Soft = Looks.On; protected Rims? Frames; protected IntPtr Shots => Frames is { } f && f.Pictures != IntPtr.Zero ? f.Pictures : Hwnd; private readonly Dictionary<int, Native.RECT> _spots = new(); private readonly Halo? _glow; private Color _ink, _high;

    /// <summary>Moves on if one is open.</summary>
    protected static bool Again() { if (_now is not { } w) return false; w.Move(1); return true; }
    /// <param name="byKey">Opened by the action's shortcut: letting go of the held keys chooses.</param>
    protected KeySwitcher(App app, Native.MonitorInfo mon, string action, bool byKey, string name, List<Win> all)
    {
        Pier = app; Mon = mon; K = mon.Scale; _action = action; _before = Native.GetForegroundWindow();
        _held = byKey && Actions.Parse(app.Settings.Hotkeys.GetValueOrDefault(action, ""), out var m, out _) ? (ModifierKeys)m : ModifierKeys.None; Content = Room; All = all; // the same numbers in Windows and WPF
        Title = "Pier Switcher"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; AutomationProperties.SetName(this, L.T(name));
        if (Soft)
        {
            Content = null; AllowsTransparency = true; Background = Brushes.Transparent; Content = new Grid { Children = { new Border { BorderThickness = new Thickness(1) }.Glassy().Themed(Border.CornerRadiusProperty, "R18").Themed(Border.BorderBrushProperty, "DockEdge"), Room } }; 
            _high = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.White; Room.Children.Add(_glow = new Halo(_high, Looks.R(16).TopLeft, !Motion.Simple)); _ink = (TryFindResource("Panel") as SolidColorBrush)?.Color ?? Colors.Black;
        }
        else SetResourceReference(BackgroundProperty, "Panel");
        Hwnd = Ui.Handle(this); Native.MakeOverlay(Hwnd, false); int round = Soft ? 1 : 2; Native.DwmSetWindowAttribute(Hwnd, 33, ref round, 4); if (Soft) Frames = Rims.Over(Hwnd, new Native.RECT { Left = mon.Bounds.Left, Top = mon.Bounds.Top, Right = mon.Bounds.Left + 1, Bottom = mon.Bounds.Top + 1 }, K, true);
        PreviewKeyDown += (_, e) => { e.Handled = true; Press(e, e.Key == Key.System ? e.SystemKey : e.Key); }; PreviewKeyUp += (_, _) => Released(); Deactivated += (_, _) => { if (_ready) Finish(false, false); };
        MouseWheel += (_, e) => Move(e.Delta > 0 ? -1 : 1); app.Tracker.Changed += Look;
    }
    protected abstract void Choose();
    protected virtual void Picked() { }
    protected virtual void Clean() { }
    /// <summary>Nothing is chosen, because nothing was found.</summary>
    protected virtual void None() { }
    /// <summary>Puts a window's tile and picture in a place, of so many that are shown.</summary>
    protected abstract void Put(int i, int place, int of);
    /// <summary>One row up or down.</summary>
    private void Row(int by) { int at = _seen.IndexOf(At), to = at + by * Cols; if (at < 0) return; if (to >= 0 && to < _seen.Count) Pick(_seen[to]); else if (by > 0 && at / Cols < (_seen.Count - 1) / Cols) Pick(_seen[^1]); }

    protected void Centre(double w, double h)
    {
        if ((Finds || Acts) && Soft)
        {
            var pill = new Border { Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "\uE721", FontFamily = Ui.Glyphs, FontSize = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "SubText"), _line } }, Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(14, 0, 16, 0), HorizontalAlignment = HorizontalAlignment.Center }.Themed(Border.BackgroundProperty, "Hover");
            _line.VerticalAlignment = VerticalAlignment.Center; _line.MaxWidth = Math.Max(40, w - 90); _line.TextTrimming = TextTrimming.CharacterEllipsis; AutomationProperties.SetLiveSetting(_line, AutomationLiveSetting.Polite); var row = new Grid { Width = w, Children = { pill } }; Canvas.SetTop(row, h - 6); Room.Children.Add(row); h += 40; Tell();
        }
        else if (Finds || Acts) { _line.Width = w - 40; _line.TextAlignment = TextAlignment.Center; _line.TextTrimming = TextTrimming.CharacterEllipsis; Canvas.SetLeft(_line, 20); Canvas.SetTop(_line, h - 8); Room.Children.Add(_line); AutomationProperties.SetLiveSetting(_line, AutomationLiveSetting.Polite); h += 22; Tell(); }
        Seek(); int pw = (int)(w * K), ph = (int)(h * K); Ui.Put(Hwnd, Mon.Bounds.Left + (Mon.Bounds.Width - pw) / 2, Mon.Bounds.Top + (Mon.Bounds.Height - ph) / 2, pw, ph); Frames?.Place(Mon.Bounds.Left + (Mon.Bounds.Width - pw) / 2, Mon.Bounds.Top + (Mon.Bounds.Height - ph) / 2, pw, ph);
    }
    /// <summary>Shows the picture of a window in a box, with its frame.</summary>
    protected void Fit(int i, double x, double y, double w, double h) { if (Small[i] == IntPtr.Zero) return; _spots[i] = PreviewWindow.Fit(Small[i], x, y, w, h); Frame(i); }
    private void Frame(int i) { if (Frames != null && _spots.TryGetValue(i, out var r)) Frames.Put(i, r.Left, r.Top, r.Width, r.Height, i == At ? _high : _ink); }
    protected async void Load(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(im.Width * K));
    protected void AddTile(UIElement content, TextBlock label, Win win, string title, double w, double h)
    {
        int n = Tiles.Count; string name = title + ", " + win.App.Name; var tile = Ui.Button(content, () => { Pick(n); _clicked = true; Finish(true); }, new Thickness(0), Soft ? 16 : 9); tile.Width = w; tile.Height = h; tile.BorderThickness = new Thickness(2); tile.BorderBrush = Brushes.Transparent;
        AutomationProperties.SetName(tile, name); Room.Children.Add(tile); Tiles.Add(tile); _names.Add(label); if (Soft) Mark(n, false); _words.Add(name); Small.Add(Native.DwmRegisterThumbnail(Shots, win.Handle, out var t) == 0 ? t : IntPtr.Zero);
        if (win.Minimized && !Pier.PutAside(win.Handle)) Faint(n);
    }
    private void Mark(int i, bool chosen) { _names[i].SetResourceReference(TextBlock.ForegroundProperty, chosen ? "Text" : "SubText"); _names[i].FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal; }
    /// <summary>A minimized window: its name is paler. Those that Stage Manager put aside aren't meant.</summary>
    private void Faint(int i) { _names[i].Opacity = 0.5; AutomationProperties.SetName(Tiles[i], _words[i] + ", " + L.T("minimized")); }
    protected async void Start(int first)
    {
        _now = this; Pier.BindKeys(_action); // the arrow keys may belong to other shortcuts; those wait until this window is gone
        Pick(first); Show(); Frames?.Show(); Native.TakeKeyboard(Hwnd); Activate(); Focus(); _ready = true;
        await System.Threading.Tasks.Task.Delay(60); if (!Done && Native.GetForegroundWindow() != Hwnd) { Finish(false); return; } Released(); // a quick tap: the keys are up already
    }
    private void Released() { if (Done || !_ready || _free || _held == ModifierKeys.None || (Ui.Held & _held) == _held) return; if (_finding) { _free = true; Tell(); } else Finish(true); }
    private void Press(KeyEventArgs e, Key k)
    {
        var mods = Ui.Held; bool back = mods.HasFlag(ModifierKeys.Shift), held = !_free && _held != ModifierKeys.None && (mods & _held) == _held, letter = k is >= Key.A and <= Key.Z, digit = k is >= Key.D0 and <= Key.D9;
        if (letter && (held && !_finding || !held && mods == ModifierKeys.Control)) // once a search has begun with the keys still held, W and M are letters like any other
        {
            if (Acts && k == Key.W) { Shut(); return; } if (Acts && k == Key.M) { Shrink(); return; } if (Finds && k == Key.F) { Find(_text); return; }
        }
        if (Finds && held && (letter || _finding && (digit || k == Key.Space))) { Find(_text + (letter ? char.ToLowerInvariant((char)('A' + (k - Key.A))) : digit ? (char)('0' + (k - Key.D0)) : ' ')); return; }
        if (_finding && !held && (digit || k == Key.Space)) { e.Handled = false; return; } // comes as text
        switch (k)
        {
            case Key.Right: Move(1); break; case Key.Left: Move(-1); break; case Key.Down: Row(1); break; case Key.Up: Row(-1); break; case Key.Tab or Key.Space: Move(back ? -1 : 1); break;
            case Key.Home: if (_seen.Count > 0) Pick(_seen[0]); break; case Key.End: if (_seen.Count > 0) Pick(_seen[^1]); break; case Key.Enter: Finish(true); break; case Key.Escape: if (_text.Length > 0) Find(""); else Finish(false); break;
            case Key.Back: if (_text.Length > 0) Find(_text[..^1]); break; case >= Key.D1 and <= Key.D9: if (k - Key.D1 < _seen.Count) Pick(_seen[k - Key.D1]); break;
            default: e.Handled = held || !Finds || e.Key == Key.System; break; // the rest comes as text
        }
    }
    protected override void OnTextInput(TextCompositionEventArgs e) { base.OnTextInput(e); if (Done || !Finds || e.Text.Length == 0 || char.IsControl(e.Text[0])) return; e.Handled = true; Find(_text + e.Text); }

    // ---- finding, closing and minimizing ---------------------------------------------------------------------

    /// <summary>Shows only the windows whose title or app contains all the words.</summary>
    private void Find(string text) { if (text.Length > 60) return; _finding = true; _text = text; Seek(); Tell(); }
    internal static bool Matches(string name, string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    private void Seek()
    {
        int at = Math.Max(0, _seen.IndexOf(At)); _seen = Enumerable.Range(0, Tiles.Count).Where(i => !_gone.Contains(i) && Matches(_words[i], _text)).Take(Most).ToList();
        for (int i = 0; i < Tiles.Count; i++) { int place = _seen.IndexOf(i); Tiles[i].Visibility = place < 0 ? Visibility.Collapsed : Visibility.Visible; if (place >= 0) Put(i, place, _seen.Count); else if (Small[i] != IntPtr.Zero) { PreviewWindow.Hide(Small[i]); Frames?.Hide(i); } }
        if (At >= 0 && _seen.Contains(At)) _glow?.Under(Tiles[At]);
        if (At >= 0 && !_seen.Contains(At)) Pick(_seen.Count == 0 ? -1 : _text.Length > 0 ? _seen[0] : _seen[Math.Min(at, _seen.Count - 1)]); else if (At < 0 && _finding && _seen.Count > 0) Pick(_seen[0]);
    }
    private void Tell()
    {
        bool ctrl = _free || _held == ModifierKeys.None; string acts = Acts ? L.T(ctrl ? "Ctrl+W closes it, Ctrl+M minimizes it" : "W closes it, M minimizes it") : "", find = Finds ? L.T("Type to find a window") : "";
        _line.Text = _text.Length == 0 ? find + (find.Length > 0 && acts.Length > 0 ? "   ·   " : "") + acts : _text + (_seen.Count == 0 ? "   ·   " + L.T("No window found") : ""); _line.SetResourceReference(TextBlock.ForegroundProperty, _text.Length > 0 ? "Text" : "SubText"); _line.FontSize = _text.Length > 0 ? 15 : 12.5;
    }
    /// <summary>A window with a question for the user comes to the front, and this one closes then.</summary>
    private void Shut() { if (At < 0) return; var w = All[At]; if (Pier.StageOn(Pier.ScreenOf(w.Handle)) is { } stage && stage.HasCard(w.Handle)) stage.Shut(w); else Pier.Close(new[] { w }); }
    private void Shrink() { if (At < 0 || All[At] is not { Minimized: false } w) return; Pier.Going(w.Handle); w.PutAside(); Faint(At); }
    /// <summary>Takes away the windows that were closed.</summary>
    private void Look()
    {
        if (Done) return; bool any = false; for (int i = 0; i < All.Count; i++) if (!Native.IsWindow(All[i].Handle) || !Native.IsWindowVisible(All[i].Handle)) any |= _gone.Add(i);
        if (!any) return; if (_gone.Count == All.Count) { Finish(false); return; } Seek(); Tell();
    }

    private void Move(int by) { int n = _seen.Count; if (n > 0) Pick(_seen[((_seen.IndexOf(At) + by) % n + n) % n]); }
    protected void Pick(int i) { if (i == At || Done) return; int was = At; if (Soft) { if (was >= 0) Mark(was, false); if (i >= 0) Mark(i, true); } if (At >= 0) Tiles[At].BorderBrush = Brushes.Transparent; At = i; if (was >= 0) Frame(was); _glow?.Under(i < 0 ? null : Tiles[i], _ready ? Frames : null); if (i < 0) { None(); return; } if (Soft) Frame(i); else Tiles[i].SetResourceReference(Border.BorderBrushProperty, "Accent"); Picked(); }
    /// <summary>Pier is quitting with this open.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); End(); }
    private bool End() { if (Done) return false; Done = true; if (_now == this) _now = null; Pier.Tracker.Changed -= Look; Clean(); foreach (var t in Small) if (t != IntPtr.Zero) Native.DwmUnregisterThumbnail(t); Frames?.Dispose(); return true; }
    private bool _clicked; // then the pointer is where the user wants it
    private void Finish(bool choose, bool back = true)
    {
        if (!End()) return; if (choose && At >= 0 && !_clicked) Pier.Along.ByKey();
        if (choose && At >= 0) Choose(); else if (back && Native.IsWindow(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before); // while Pier still has the focus, and may hand it on
        Close(); Pier.BindKeys();
    }
}

/// <summary>All open windows side by side, the one used last first. Works with and without Stage Manager.</summary>
internal sealed class WindowSwitcher : KeySwitcher
{
    private const double Gap = 14, Edge = 20, Head = 28; private readonly double _pic, _high, _in = Looks.On ? 4 : 0 /* the ring around a picture needs room */;

    /// <param name="screen">Only the windows of this screen, or all if there is none.</param>
    public static void Open(App app, bool byKey, string action = "switch", IntPtr screen = default)
    {
        if (Again()) return; var all = app.Tracker.ByUse(); if (screen != IntPtr.Zero) all.RemoveAll(w => app.ScreenOf(w.Handle) != screen); if (all.Count == 0) { Osd.Message("\uE737", L.T(screen == IntPtr.Zero ? "No windows are open" : "No windows are open on this screen"), null); return; }
        var at = screen != IntPtr.Zero ? screen : Native.MonitorFromWindow(app.Tracker.Foreground, 2); var mons = Native.Monitors(); new WindowSwitcher(app, mons.Find(m => m.Handle == at) ?? mons.First(m => m.Primary), all, action, byKey).Start(all.Count > 1 && app.Tracker.Main(app.Tracker.Foreground) == all[0].Handle && !all[0].Minimized ? 1 : 0);
    }

    /// <summary>For --snapshot, which can't show the live pictures: only Windows draws those.</summary>
    internal static WindowSwitcher Demo(App app) { var w = new WindowSwitcher(app, Native.Monitors().First(m => m.Primary), app.Tracker.ByUse(), "switch", false); w.Pick(0); w.ShowActivated = false; w.Show(); return w; }
    /// <summary>The widest pictures with which all n windows fit into the space; with very many windows, only as many as fit.</summary>
    internal static (int Cols, int Rows, double Width, int Shown) Fit(int n, double w, double h, double shape)
    {
        for (double pic = 300; ; pic -= 5)
        {
            double high = pic / shape + Head + Gap; int cols = Math.Max(1, (int)((w + Gap) / (pic + Gap))), most = Math.Max(1, (int)((h + Gap) / high)), rows = (n + cols - 1) / cols;
            if (rows <= most) return ((n + rows - 1) / rows, rows, pic, n); if (pic <= 110) return (cols, most, pic, cols * most);
        }
    }

    private WindowSwitcher(App app, Native.MonitorInfo mon, List<Win> all, string action, bool byKey) : base(app, mon, action, byKey, action == "switchhere" ? "Switch windows on this screen" : "Switch windows", all)
    {
        double shape = (double)mon.Bounds.Width / mon.Bounds.Height; var (cols, rows, pic, shown) = Fit(all.Count, mon.Bounds.Width / K * 0.9 - 2 * Edge, mon.Bounds.Height / K * 0.86 - 2 * Edge, shape); Cols = cols; Most = shown; double high = pic / shape; (_pic, _high) = (pic, high);
        foreach (var win in all)
        {
            string text = win.Title;
            var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(6, 0, 7, 0) }; Load(icon, win.App); var name = Ui.Label("", 12); name.Text = text; name.Width = pic - 34; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var large = new Image { Width = 40, Height = 40 }; Load(large, win.App); // behind the picture, for windows without one
            var top = new StackPanel { Orientation = Orientation.Horizontal, Height = Head - 2, Children = { icon, name } }; DockPanel.SetDock(top, Soft ? Dock.Bottom : Dock.Top); if (Soft) { name.Width = double.NaN; name.MaxWidth = pic - 34; top.HorizontalAlignment = HorizontalAlignment.Center; } name.VerticalAlignment = icon.VerticalAlignment = VerticalAlignment.Center;
            AddTile(new DockPanel { Children = { top, large } }, name, win, text, pic + 10, high + Head + 10);
        }
        Centre(cols * (pic + Gap) - Gap + 2 * Edge, rows * (high + Head + Gap) - Gap + 2 * Edge);
    }
    protected override void Put(int i, int place, int of)
    {
        double x = Edge + (place % Cols + Math.Max(0, Cols - of) / 2.0) * (_pic + Gap), y = Edge + place / Cols * (_high + Head + Gap); Canvas.SetLeft(Tiles[i], x - 5); Canvas.SetTop(Tiles[i], y - 5);
        Fit(i, (x + _in) * K, (y + (Soft ? _in : Head)) * K, (_pic - 2 * _in) * K, (_high - 2 * _in) * K);
    }
    protected override void Choose() { var w = All[At]; if (Native.IsWindow(w.Handle)) Pier.Restore(w); }
}

/// <summary>The windows of Stage Manager, with a large picture of the chosen one.</summary>
internal sealed class Switcher : KeySwitcher
{
    private const double Tile = 128, High = 80, Gap = 10, Edge = 22, Line = High + 36 + Gap;
    private readonly StageManager _stage; private readonly double _wide, _top; private IntPtr _big;
    private readonly TextBlock _title = Ui.Label("", 14); private readonly Rect _view; private readonly Pacer _pacer; private readonly Stopwatch _clock = new();

    public static void Open(App app, StageManager stage, bool byKey)
    {
        if (Again()) return; var all = stage.Choices(); if (all.Count == 0) return;
        new Switcher(app, stage, all, byKey).Start(all.Count > 1 && stage.HasFront ? 1 : 0);
    }

    private Switcher(App app, StageManager stage, List<Win> all, bool byKey) : base(app, Native.Monitors().First(m => m.Handle == stage.Monitor), "stageswitch", byKey, "Switch apps in Stage Manager", all)
    {
        _stage = stage; _pacer = new Pacer(Grow); double room = Mon.Bounds.Height / K - 330; Cols = Math.Max(1, (int)((Mon.Bounds.Width / K * 0.9 - 2 * Edge + Gap) / (Tile + Gap)));
        int most = Math.Max(1, 1 + (int)((room - 160) / Line)), rows = Math.Min(most, (all.Count + Cols - 1) / Cols); Most = rows * Cols; // the large picture shrinks for further rows
        double row = Math.Min(all.Count, Cols) * (Tile + Gap) - Gap, bw = Math.Max(Math.Min(Mon.Bounds.Width / K * 0.5, 900), row), bh = Math.Min(bw * 0.6, room - (rows - 1) * Line), w = bw + 2 * Edge, top = Edge + bh + 44, h = top + rows * Line - Gap + 10 + Edge; _view = new Rect(Edge * K, Edge * K, bw * K, bh * K);
        (_wide, _top) = (w, top); _title.Width = bw; _title.TextAlignment = TextAlignment.Center; _title.FontWeight = FontWeights.SemiBold; Canvas.SetLeft(_title, Edge); Canvas.SetTop(_title, Edge + bh + 12); Room.Children.Add(_title);
        foreach (var a in all)
        {
            string title = a.Title;
            var im = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 5, 0) }; Load(im, a.App); var name = Ui.Label("", 11.5); name.Text = title; name.MaxWidth = Tile - 24;
            var pics = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5), Children = { im, name } };
            AddTile(pics, name, a, title, Tile + 8, High + 36);
        }
        Centre(w, h);
    }

    protected override void Put(int i, int place, int of)
    {
        int line = place / Cols, inLine = Math.Min(Cols, of - line * Cols); double x = (_wide - (inLine * (Tile + Gap) - Gap)) / 2 + place % Cols * (Tile + Gap), y = _top + line * Line; Canvas.SetLeft(Tiles[i], x - 4); Canvas.SetTop(Tiles[i], y - 4);
        double own = Soft ? 4 : 0; Fit(i, (x + 3 + own) * K, (y + 3 + own) * K, (Tile - 6 - 2 * own) * K, (High - 4 - own) * K);
    }
    protected override void None() { _title.Text = ""; Clean(); }
    protected override void Picked()
    {
        var win = All[At]; _title.Text = win.Title; var old = _big; if (Native.DwmRegisterThumbnail(Shots, win.Handle, out _big) != 0) _big = IntPtr.Zero;
        _clock.Restart(); if (Power.Read().Saver) Draw(1); else { Draw(0); _pacer.Limit = Motion.Rate(); _pacer.Start(); } if (old != IntPtr.Zero) Native.DwmUnregisterThumbnail(old);
    }
    /// <summary>The large picture comes a little towards the viewer.</summary>
    private void Grow() { double t = Math.Min(1, _clock.Elapsed.TotalSeconds * Pier.Settings.AnimationSpeed / (0.16 * Motion.Length)); if (Done || t >= 1) _pacer.Stop(); if (!Done) Draw(t); }
    private void Draw(double t) { double f = 0.93 + 0.07 * (1 - Math.Pow(1 - t, 3)), w = _view.Width * f, h = _view.Height * f; if (_big == IntPtr.Zero) return; var r = PreviewWindow.Fit(_big, _view.X + (_view.Width - w) / 2, _view.Y + (_view.Height - h) / 2, w, h); if (Soft) Frames?.Put(-1, r.Left, r.Top, r.Width, r.Height, ((SolidColorBrush)FindResource("Track")).Color); }

    protected override void Clean() { _pacer.Stop(); if (_big != IntPtr.Zero) Native.DwmUnregisterThumbnail(_big); _big = IntPtr.Zero; Frames?.Hide(-1); }
    protected override void Choose() => _stage.Choose(All[At]);
}
