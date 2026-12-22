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
/// Stage Manager from the keyboard: hold the shortcut, move with the arrow keys, let go to switch. The window has the keyboard
/// only while it is open, like any other window, so no keyboard hook is needed. Windows draws the pictures.
/// </summary>
internal sealed class Switcher : Window
{
    private const double Tile = 128, High = 80, Gap = 10, Edge = 22; private static Switcher? _now;
    internal sealed record Choice(string Key, List<AppEntry> Apps, List<Win> Wins);
    private readonly App _app; private readonly StageManager _stage; private readonly List<Choice> _all; private readonly List<Border> _tiles = new(); private readonly List<IntPtr> _small = new(); private List<(IntPtr Thumb, Rect Place)> _big = new();
    private readonly TextBlock _title = Ui.Label("", 14); private readonly IntPtr _hwnd, _before; private readonly double _k; private readonly Rect _view; private readonly ModifierKeys _held; private readonly Pacer _pacer; private readonly Stopwatch _clock = new(); private int _at = -1; private bool _done, _ready;
    public static bool IsOpen => _now != null;

    /// <summary>Opens it, or moves on if it is open. With held keys, letting go of them chooses.</summary>
    public static void Open(App app, StageManager? stage, bool byKey)
    {
        if (_now is { } w) { w.Move(1); return; }
        if (stage == null) { Osd.Message("\uE7C4", L.T("Turn on Stage Manager first"), null); return; }
        var all = stage.Choices(); if (all.Count == 0) return;
        ModifierKeys held = byKey && Actions.Parse(app.Settings.Hotkeys.GetValueOrDefault("stageswitch", ""), out var m, out _) ? (ModifierKeys)m : ModifierKeys.None; // the same numbers in Windows and WPF
        _now = new Switcher(app, stage, all, held); _now.Start();
    }

    private Switcher(App app, StageManager stage, List<Choice> all, ModifierKeys held)
    {
        _app = app; _stage = stage; _all = all; _held = held; _before = Native.GetForegroundWindow(); var mon = Native.Monitors().First(m => m.Handle == stage.Monitor); _k = mon.Scale; _pacer = new Pacer(Grow);
        Title = "Pier Switcher"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; SetResourceReference(BackgroundProperty, "Panel"); AutomationProperties.SetName(this, L.T("Switch apps in Stage Manager"));
        double row = all.Count * (Tile + Gap) - Gap, bw = Math.Max(Math.Min(mon.Bounds.Width / _k * 0.5, 900), row), bh = Math.Min(bw * 0.6, mon.Bounds.Height / _k - 330), w = bw + 2 * Edge, top = Edge + bh + 44, h = top + High + 46 + Edge; _view = new Rect(Edge * _k, Edge * _k, bw * _k, bh * _k);
        var c = new Canvas(); Content = c; _title.Width = bw; _title.TextAlignment = TextAlignment.Center; _title.FontWeight = FontWeights.SemiBold; Canvas.SetLeft(_title, Edge); Canvas.SetTop(_title, Edge + bh + 12); c.Children.Add(_title);
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd, false); int round = 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4); double x = (w - row) / 2;
        for (int i = 0; i < all.Count; i++, x += Tile + Gap)
        {
            int n = i; var a = all[i]; var pics = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center }; foreach (var app1 in a.Apps) { var im = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 5, 0) }; Load(im, app1); pics.Children.Add(im); }
            var name = Ui.Label(string.Join(" + ", a.Apps.Select(p => p.Name)), 11.5); name.MaxWidth = Tile - 30 * a.Apps.Count + 6; pics.Children.Add(name); pics.VerticalAlignment = VerticalAlignment.Bottom; pics.Margin = new Thickness(0, 0, 0, 5);
            var tile = Ui.Button(pics, () => { Pick(n); Finish(true); }, new Thickness(0), 9); tile.Width = Tile + 8; tile.Height = High + 36; tile.BorderThickness = new Thickness(2); tile.BorderBrush = Brushes.Transparent; AutomationProperties.SetName(tile, name.Text); Canvas.SetLeft(tile, x - 4); Canvas.SetTop(tile, top - 4); c.Children.Add(tile); _tiles.Add(tile);
            if (a.Wins.Count > 0 && Native.DwmRegisterThumbnail(_hwnd, a.Wins[0].Handle, out var t) == 0) { _small.Add(t); PreviewWindow.Fit(t, (x + 3) * _k, (top + 3) * _k, (Tile - 6) * _k, (High - 4) * _k); }
        }
        int pw = (int)(w * _k), ph = (int)(h * _k); Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, mon.Bounds.Left + (mon.Bounds.Width - pw) / 2, mon.Bounds.Top + (mon.Bounds.Height - ph) / 2, pw, ph, Native.SWP_NOACTIVATE);
        PreviewKeyDown += (_, e) => { e.Handled = true; Press(e.Key == Key.System ? e.SystemKey : e.Key); }; PreviewKeyUp += (_, _) => Released(); Deactivated += (_, _) => { if (_ready) Finish(false, false); };
        MouseWheel += (_, e) => Move(e.Delta > 0 ? -1 : 1);
    }
    private async void Load(Image im, AppEntry a) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(18 * _k));

    private async void Start()
    {
        _app.BindKeys("stageswitch"); // the arrow keys may belong to other shortcuts; those wait until this window is gone
        Pick(_all.Count > 1 && _stage.HasFront ? 1 : 0); Show(); Native.SetForegroundWindow(_hwnd); Activate(); Focus(); _ready = true;
        await System.Threading.Tasks.Task.Delay(60); if (!_done && Native.GetForegroundWindow() != _hwnd) { Finish(false); return; } Released(); // a quick tap: the keys are up already
    }
    private void Released() { if (!_done && _ready && _held != ModifierKeys.None && (Keyboard.Modifiers & _held) != _held) Finish(true); }
    private void Press(Key k)
    {
        bool back = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (k)
        {
            case Key.Right or Key.Down: Move(1); break; case Key.Left or Key.Up: Move(-1); break; case Key.Tab or Key.Space: Move(back ? -1 : 1); break;
            case Key.Home: Pick(0); break; case Key.End: Pick(_all.Count - 1); break; case Key.Enter: Finish(true); break; case Key.Escape: Finish(false); break;
            case >= Key.D1 and <= Key.D9 when k - Key.D1 < _all.Count: Pick(k - Key.D1); break;
        }
    }
    private void Move(int by) => Pick(((_at + by) % _all.Count + _all.Count) % _all.Count);

    private void Pick(int i)
    {
        if (i == _at || _done) return; if (_at >= 0) _tiles[_at].BorderBrush = Brushes.Transparent; _at = i; _tiles[i].SetResourceReference(Border.BorderBrushProperty, "Accent");
        var wins = _all[i].Wins.Take(4).ToList(); _title.Text = wins.Count == 1 ? wins[0].Title : string.Join(" + ", _all[i].Apps.Select(a => a.Name)); var old = _big; _big = new();
        int cols = wins.Count > 1 ? 2 : 1, rows = wins.Count > 2 ? 2 : 1; double gap = 12 * _k, w = (_view.Width - (cols - 1) * gap) / cols, h = (_view.Height - (rows - 1) * gap) / rows;
        for (int n = 0; n < wins.Count; n++) if (Native.DwmRegisterThumbnail(_hwnd, wins[n].Handle, out var t) == 0) _big.Add((t, new Rect(_view.X + n % cols * (w + gap), _view.Y + n / cols * (h + gap), w, h)));
        _clock.Restart(); if (Power.Read().Saver) Draw(1); else { Draw(0); _pacer.Start(); } foreach (var (t, _) in old) Native.DwmUnregisterThumbnail(t);
    }
    /// <summary>The large picture comes a little towards the viewer.</summary>
    private void Grow() { double t = Math.Min(1, _clock.Elapsed.TotalSeconds * _app.Settings.AnimationSpeed / 0.16); if (_done || t >= 1) _pacer.Stop(); if (!_done) Draw(t); }
    private void Draw(double t) { double f = 0.93 + 0.07 * (1 - Math.Pow(1 - t, 3)); foreach (var (thumb, r) in _big) { double w = r.Width * f, h = r.Height * f; PreviewWindow.Fit(thumb, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h); } }

    private void Finish(bool choose, bool back = true)
    {
        if (_done) return; _done = true; _now = null; _pacer.Stop(); var c = _all[_at]; foreach (var (t, _) in _big) Native.DwmUnregisterThumbnail(t); foreach (var t in _small) Native.DwmUnregisterThumbnail(t);
        if (choose) _stage.Choose(c.Key); else if (back && Native.IsWindow(_before)) Native.SetForegroundWindow(_before); // while Pier still has the focus, and may hand it on
        Close(); _app.BindKeys();
    }
}
