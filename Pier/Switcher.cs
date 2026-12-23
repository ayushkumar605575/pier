using System;
using System.Collections.Generic;
using System.Diagnostics;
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
/// </summary>
internal abstract class KeySwitcher : Window
{
    private static KeySwitcher? _now; private readonly string _action; private readonly ModifierKeys _held; private readonly IntPtr _before; private bool _ready;
    protected readonly App Pier; protected readonly IntPtr Hwnd; protected readonly double K; protected readonly Native.MonitorInfo Mon; protected readonly List<Border> Tiles = new(); protected readonly List<IntPtr> Small = new(); protected int At = -1; protected bool Done;

    /// <summary>Moves on if one is open.</summary>
    protected static bool Again() { if (_now is not { } w) return false; w.Move(1); return true; }
    /// <param name="byKey">Opened by the action's shortcut: letting go of the held keys chooses.</param>
    protected KeySwitcher(App app, Native.MonitorInfo mon, string action, bool byKey, string name)
    {
        Pier = app; Mon = mon; K = mon.Scale; _action = action; _before = Native.GetForegroundWindow();
        _held = byKey && Actions.Parse(app.Settings.Hotkeys.GetValueOrDefault(action, ""), out var m, out _) ? (ModifierKeys)m : ModifierKeys.None; // the same numbers in Windows and WPF
        Title = "Pier Switcher"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; SetResourceReference(BackgroundProperty, "Panel"); AutomationProperties.SetName(this, L.T(name));
        Hwnd = Ui.Handle(this); Native.MakeOverlay(Hwnd, false); int round = 2; Native.DwmSetWindowAttribute(Hwnd, 33, ref round, 4);
        PreviewKeyDown += (_, e) => { e.Handled = true; Press(e.Key == Key.System ? e.SystemKey : e.Key); }; PreviewKeyUp += (_, _) => Released(); Deactivated += (_, _) => { if (_ready) Finish(false, false); };
        MouseWheel += (_, e) => Move(e.Delta > 0 ? -1 : 1);
    }
    protected abstract void Choose();
    protected virtual void Picked() { }
    protected virtual void Clean() { }
    /// <summary>One row up or down.</summary>
    protected virtual void Row(int by) => Move(by);

    protected void Centre(double w, double h) { int pw = (int)(w * K), ph = (int)(h * K); Native.SetWindowPos(Hwnd, Native.HWND_TOPMOST, Mon.Bounds.Left + (Mon.Bounds.Width - pw) / 2, Mon.Bounds.Top + (Mon.Bounds.Height - ph) / 2, pw, ph, Native.SWP_NOACTIVATE); }
    protected async void Load(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(im.Width * K));
    protected Border AddTile(Canvas c, UIElement content, string name, double x, double y, double w, double h)
    {
        int n = Tiles.Count; var tile = Ui.Button(content, () => { Pick(n); Finish(true); }, new Thickness(0), 9); tile.Width = w; tile.Height = h; tile.BorderThickness = new Thickness(2); tile.BorderBrush = Brushes.Transparent;
        AutomationProperties.SetName(tile, name); Canvas.SetLeft(tile, x); Canvas.SetTop(tile, y); c.Children.Add(tile); Tiles.Add(tile); return tile;
    }
    protected async void Start(int first)
    {
        _now = this; Pier.BindKeys(_action); // the arrow keys may belong to other shortcuts; those wait until this window is gone
        Pick(first); Show(); Native.SetForegroundWindow(Hwnd); Activate(); Focus(); _ready = true;
        await System.Threading.Tasks.Task.Delay(60); if (!Done && Native.GetForegroundWindow() != Hwnd) { Finish(false); return; } Released(); // a quick tap: the keys are up already
    }
    private void Released() { if (!Done && _ready && _held != ModifierKeys.None && (Keyboard.Modifiers & _held) != _held) Finish(true); }
    private void Press(Key k)
    {
        bool back = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (k)
        {
            case Key.Right: Move(1); break; case Key.Left: Move(-1); break; case Key.Down: Row(1); break; case Key.Up: Row(-1); break; case Key.Tab or Key.Space: Move(back ? -1 : 1); break;
            case Key.Home: Pick(0); break; case Key.End: Pick(Tiles.Count - 1); break; case Key.Enter: Finish(true); break; case Key.Escape: Finish(false); break;
            case >= Key.D1 and <= Key.D9 when k - Key.D1 < Tiles.Count: Pick(k - Key.D1); break;
        }
    }
    private void Move(int by) => Pick(((At + by) % Tiles.Count + Tiles.Count) % Tiles.Count);
    protected void Pick(int i) { if (i == At || Done) return; if (At >= 0) Tiles[At].BorderBrush = Brushes.Transparent; At = i; Tiles[i].SetResourceReference(Border.BorderBrushProperty, "Accent"); Picked(); }
    /// <summary>Pier is quitting with this open.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); End(); }
    private bool End() { if (Done) return false; Done = true; if (_now == this) _now = null; Clean(); foreach (var t in Small) Native.DwmUnregisterThumbnail(t); return true; }
    private void Finish(bool choose, bool back = true)
    {
        if (!End()) return;
        if (choose) Choose(); else if (back && Native.IsWindow(_before)) Native.SetForegroundWindow(_before); // while Pier still has the focus, and may hand it on
        Close(); Pier.BindKeys();
    }
}

/// <summary>All open windows side by side, the one used last first. Works with and without Stage Manager.</summary>
internal sealed class WindowSwitcher : KeySwitcher
{
    private const double Gap = 14, Edge = 20, Head = 28; private readonly List<Win> _all; private readonly int _cols;

    public static void Open(App app, bool byKey, string action = "switch")
    {
        if (Again()) return; var all = app.Tracker.ByUse(); if (all.Count == 0) { Osd.Message("\uE737", L.T("No windows are open"), null); return; }
        var at = Native.MonitorFromWindow(app.Tracker.Foreground, 2); var mons = Native.Monitors(); new WindowSwitcher(app, mons.Find(m => m.Handle == at) ?? mons.First(m => m.Primary), all, action, byKey).Start(all.Count > 1 && app.Tracker.Main(app.Tracker.Foreground) == all[0].Handle && !all[0].Minimized ? 1 : 0);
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

    private WindowSwitcher(App app, Native.MonitorInfo mon, List<Win> all, string action, bool byKey) : base(app, mon, action, byKey, "Switch windows")
    {
        double shape = (double)mon.Bounds.Width / mon.Bounds.Height; var (cols, rows, pic, shown) = Fit(all.Count, mon.Bounds.Width / K * 0.9 - 2 * Edge, mon.Bounds.Height / K * 0.86 - 2 * Edge, shape); _cols = cols; _all = all.Take(shown).ToList(); double high = pic / shape; var c = new Canvas(); Content = c;
        for (int i = 0; i < _all.Count; i++)
        {
            var win = _all[i]; double x = Edge + i % cols * (pic + Gap), y = Edge + i / cols * (high + Head + Gap); string text = win.Title;
            var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(6, 0, 7, 0) }; Load(icon, win.App); var name = Ui.Label("", 12); name.Text = text; name.Width = pic - 34; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var large = new Image { Width = 40, Height = 40 }; Load(large, win.App); // behind the picture, for windows without one
            var top = new StackPanel { Orientation = Orientation.Horizontal, Height = Head - 2, Children = { icon, name } }; DockPanel.SetDock(top, Dock.Top); name.VerticalAlignment = icon.VerticalAlignment = VerticalAlignment.Center;
            AddTile(c, new DockPanel { Children = { top, large } }, text + ", " + win.App.Name, x - 5, y - 5, pic + 10, high + Head + 10);
            if (Native.DwmRegisterThumbnail(Hwnd, win.Handle, out var t) == 0) { Small.Add(t); PreviewWindow.Fit(t, x * K, (y + Head) * K, pic * K, high * K); }
        }
        Centre(cols * (pic + Gap) - Gap + 2 * Edge, rows * (high + Head + Gap) - Gap + 2 * Edge);
    }
    protected override void Row(int by) { int to = At + by * _cols; if (to >= 0 && to < Tiles.Count) Pick(to); else if (by > 0 && At / _cols < (Tiles.Count - 1) / _cols) Pick(Tiles.Count - 1); }
    protected override void Choose() { var w = _all[At]; if (Native.IsWindow(w.Handle)) Pier.Restore(w); }
}

/// <summary>The apps of Stage Manager, with a large picture of the chosen one.</summary>
internal sealed class Switcher : KeySwitcher
{
    private const double Tile = 128, High = 80, Gap = 10, Edge = 22;
    internal sealed record Choice(string Key, List<AppEntry> Apps, List<Win> Wins);
    private readonly StageManager _stage; private readonly List<Choice> _all; private List<(IntPtr Thumb, Rect Place)> _big = new();
    private readonly TextBlock _title = Ui.Label("", 14); private readonly Rect _view; private readonly Pacer _pacer; private readonly Stopwatch _clock = new();

    public static void Open(App app, StageManager stage, bool byKey)
    {
        if (Again()) return; var all = stage.Choices(); if (all.Count == 0) return;
        new Switcher(app, stage, all, byKey).Start(all.Count > 1 && stage.HasFront ? 1 : 0);
    }

    private Switcher(App app, StageManager stage, List<Choice> all, bool byKey) : base(app, Native.Monitors().First(m => m.Handle == stage.Monitor), "stageswitch", byKey, "Switch apps in Stage Manager")
    {
        _stage = stage; _all = all; _pacer = new Pacer(Grow);
        double row = all.Count * (Tile + Gap) - Gap, bw = Math.Max(Math.Min(Mon.Bounds.Width / K * 0.5, 900), row), bh = Math.Min(bw * 0.6, Mon.Bounds.Height / K - 330), w = bw + 2 * Edge, top = Edge + bh + 44, h = top + High + 46 + Edge; _view = new Rect(Edge * K, Edge * K, bw * K, bh * K);
        var c = new Canvas(); Content = c; _title.Width = bw; _title.TextAlignment = TextAlignment.Center; _title.FontWeight = FontWeights.SemiBold; Canvas.SetLeft(_title, Edge); Canvas.SetTop(_title, Edge + bh + 12); c.Children.Add(_title);
        double x = (w - row) / 2;
        for (int i = 0; i < all.Count; i++, x += Tile + Gap)
        {
            var a = all[i]; var pics = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; foreach (var app1 in a.Apps) { var im = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 5, 0) }; Load(im, app1); pics.Children.Add(im); }
            var name = Ui.Label(string.Join(" + ", a.Apps.Select(p => p.Name)), 11.5); name.MaxWidth = Tile - 30 * a.Apps.Count + 6; pics.Children.Add(name); pics.VerticalAlignment = VerticalAlignment.Bottom; pics.Margin = new Thickness(0, 0, 0, 5);
            AddTile(c, pics, name.Text, x - 4, top - 4, Tile + 8, High + 36);
            if (a.Wins.Count > 0 && Native.DwmRegisterThumbnail(Hwnd, a.Wins[0].Handle, out var t) == 0) { Small.Add(t); PreviewWindow.Fit(t, (x + 3) * K, (top + 3) * K, (Tile - 6) * K, (High - 4) * K); }
        }
        Centre(w, h);
    }

    protected override void Picked()
    {
        var wins = _all[At].Wins.Take(4).ToList(); _title.Text = wins.Count == 1 ? wins[0].Title : string.Join(" + ", _all[At].Apps.Select(a => a.Name)); var old = _big; _big = new();
        int cols = wins.Count > 1 ? 2 : 1, rows = wins.Count > 2 ? 2 : 1; double gap = 12 * K, w = (_view.Width - (cols - 1) * gap) / cols, h = (_view.Height - (rows - 1) * gap) / rows;
        for (int n = 0; n < wins.Count; n++) if (Native.DwmRegisterThumbnail(Hwnd, wins[n].Handle, out var t) == 0) _big.Add((t, new Rect(_view.X + n % cols * (w + gap), _view.Y + n / cols * (h + gap), w, h)));
        _clock.Restart(); if (Power.Read().Saver) Draw(1); else { Draw(0); _pacer.Start(); } foreach (var (t, _) in old) Native.DwmUnregisterThumbnail(t);
    }
    /// <summary>The large picture comes a little towards the viewer.</summary>
    private void Grow() { double t = Math.Min(1, _clock.Elapsed.TotalSeconds * Pier.Settings.AnimationSpeed / 0.16); if (Done || t >= 1) _pacer.Stop(); if (!Done) Draw(t); }
    private void Draw(double t) { double f = 0.93 + 0.07 * (1 - Math.Pow(1 - t, 3)); foreach (var (thumb, r) in _big) { double w = r.Width * f, h = r.Height * f; PreviewWindow.Fit(thumb, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h); } }

    protected override void Clean() { _pacer.Stop(); foreach (var (t, _) in _big) Native.DwmUnregisterThumbnail(t); }
    protected override void Choose() => _stage.Choose(_all[At].Key);
}
