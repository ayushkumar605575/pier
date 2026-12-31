using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>Live window previews. Windows' compositor draws them; the app never reads the pixels.</summary>
public sealed class PreviewWindow : Window
{
    private const double Head = 26, Space = 10;
    private readonly IntPtr _hwnd; private readonly Canvas _canvas = new(); private readonly List<IntPtr> _thumbs = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    public bool IsShown { get; private set; }

    // In the look "Soft" (Settings.Look) the box is a sheet of glass that grows out of the icon and goes on to the next one, and the live pictures have round frames. They are in a window of their own, because a
    // window that Windows blends can't hold them reliably. The sheet moves first; what is in it comes when there is room for it.
    internal readonly bool Soft = Looks.On; private readonly Border? _box; private readonly Glider _sheet = new(); private Rims? _rings; private Native.RECT _icon; private readonly List<Native.RECT> _spots = new(); private readonly DispatcherTimer _come = new(DispatcherPriority.Render); private Action? _fill; private int _step5;
    private const double Rim = 12, Foot = 26, Under = 9, Steps = 5;

    private readonly App _app;
    public PreviewWindow(App app)
    { _app = app; if (Soft) AllowsTransparency = true;
        Title = "Pier Preview"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        if (Soft) { Background = Brushes.Transparent; Content = _box = new Border { Child = _canvas, BorderThickness = new Thickness(1) }.Themed(Border.CornerRadiusProperty, "R18"); _come.Tick += (_, _) => Come(); } else { SetResourceReference(BackgroundProperty, "Panel"); Content = _canvas; }
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd);
        int round = Soft ? 1 : 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4); // rounded corners on Windows 11
        _timer.Tick += (_, _) => { _timer.Stop(); if (!IsMouseOver) Dismiss(); };
    }

    /// <param name="icon">The icon it belongs to, in pixels of the screen.</param>
    internal void ShowFor(List<Win> wins, int ax, int ay, Native.MonitorInfo mon, string edge, double TileW, Native.RECT icon)
    {
        double TileH = TileW * 0.625; if (Soft) { ShowSoft(wins, ax, ay, mon, edge, TileW, TileH, icon); return; }
        _timer.Stop(); Clear();
        double k = mon.Scale; int max = Math.Max(1, (int)((mon.Bounds.Width / k - 40) / (TileW + Space)));
        wins = wins.Take(max).ToList(); _wins = wins; _step = TileW + Space;
        double w = wins.Count * (TileW + Space) + Space, h = Head + TileH + Space;
        int pw = (int)(w * k), ph = (int)(h * k), x = edge switch { "left" => ax, "right" => ax - pw, _ => ax - pw / 2 }, y = edge == "bottom" ? ay - ph : ay - ph / 2;
        x = Math.Clamp(x, mon.Bounds.Left + 8, Math.Max(mon.Bounds.Left + 8, mon.Bounds.Right - pw - 8)); y = Math.Clamp(y, mon.Bounds.Top + 8, Math.Max(mon.Bounds.Top + 8, mon.Bounds.Bottom - ph - 8));
        if (!IsVisible) Show();
        Ui.Put(_hwnd, x, y, pw, ph);
        for (int i = 0; i < wins.Count; i++)
        {
            var win = wins[i]; double left = Space + i * (TileW + Space);
            var title = Ui.Label(win.Title, 12); title.Width = TileW - 26;
            Canvas.SetLeft(title, left); Canvas.SetTop(title, 5); _canvas.Children.Add(title);
            var close = Ui.Button(Ui.Glyph("\uE711", 10), () => { _app.Close(new[] { win }); Dismiss(); }, new Thickness(5));
            Canvas.SetLeft(close, left + TileW - 21); Canvas.SetTop(close, 3); _canvas.Children.Add(close);
            var body = Ui.Button(new Border { Width = TileW, Height = TileH }, () => { Dismiss(); ((App)Application.Current).Restore(win); }, new Thickness(0));
            Canvas.SetLeft(body, left); Canvas.SetTop(body, Head); _canvas.Children.Add(body);
            if (Native.DwmRegisterThumbnail(_hwnd, win.Handle, out var t) != 0) continue;
            _thumbs.Add(t);
            Fit(t, left * k, Head * k, TileW * k, TileH * k);
        }
        IsShown = true;
    }

    private void ShowSoft(List<Win> wins, int ax, int ay, Native.MonitorInfo mon, string edge, double wide, double high, Native.RECT icon)
    {
        double k = mon.Scale; var b = mon.Bounds; wins = wins.Take(Math.Max(1, (int)((b.Width / k - 40) / (wide + Space)))).ToList(); int pw = (int)((wins.Count * (wide + Space) - Space + 2 * Rim) * k), ph = (int)((Rim + high + Under + Foot + Under) * k), x = edge switch { "left" => ax, "right" => ax - pw, _ => ax - pw / 2 }, y = edge == "bottom" ? ay - ph : ay - ph / 2;
        x = Math.Clamp(x, b.Left + 8, Math.Max(b.Left + 8, b.Right - pw - 8)); y = Math.Clamp(y, b.Top + 8, Math.Max(b.Top + 8, b.Bottom - ph - 8)); if (IsShown && _wins.SequenceEqual(wins) && _icon.Equals(icon)) { _timer.Stop(); return; }
        _timer.Stop(); _come.Stop(); Clear(); _canvas.Opacity = 0; _wins = wins; _step = wide + Space; _icon = icon; bool lively = Looks.Lively(_app.Settings); IsShown = true;
        var at = new Native.RECT { Left = x, Top = y, Right = x + pw, Bottom = y + ph }; Color Of(string key) => (TryFindResource(key) as SolidColorBrush)?.Color ?? Colors.Black;
        bool glass = _sheet.Go(_app.Settings, mon, icon, at, Looks.R(18).TopLeft * k, _hwnd, Of("Sheet"), Of("DockEdge"), k); if (glass) { _box!.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); /* not quite see-through, or clicks would go through it */ _box.BorderBrush = Brushes.Transparent; } else _box!.Themed(Border.BackgroundProperty, "Sheet").Themed(Border.BorderBrushProperty, "DockEdge");
        _fill = () => Fill(at, k, wide, high); if (!glass || !lively) { Come(); while (_step5 < Steps) Come(); return; } _step5 = 0; _come.Interval = TimeSpan.FromSeconds(0.11 * Motion.Length); _come.Start();
    }
    /// <summary>The first time what is in it is made, unseen; then it appears in a few steps, because each one is drawn anew.</summary>
    private void Come()
    {
        if (_fill is { } make) { _fill = null; _step5 = 0; make(); _come.Interval = TimeSpan.FromMilliseconds(24); return; } _step5++; double much = _step5 / Steps; _canvas.Opacity = much; if (_step5 == 1) _rings?.Fade(true); for (int i = 0; i < _thumbs.Count; i++) { var p = new Native.THUMBPROPS { Flags = 4 | 8, Opacity = (byte)(255 * much), Visible = true }; Native.DwmUpdateThumbnailProperties(_thumbs[i], ref p); }
        if (_step5 >= Steps) _come.Stop();
    }
    private void Fill(Native.RECT at, double k, double wide, double high)
    {
        Ui.Put(_hwnd, at.Left, at.Top, at.Width, at.Height); if (!IsVisible) Show(); if (_rings == null) _rings = Rims.Over(_hwnd, at, k, true); else _rings.Place(at.Left, at.Top, at.Width, at.Height); _rings?.Fade(false); _rings?.Show(); var shots = _rings?.Pictures is { } own && own != IntPtr.Zero ? own : _hwnd; Color ink = (TryFindResource("Panel") as SolidColorBrush)?.Color ?? Colors.Black, lit = (TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.White;
        for (int i = 0; i < _wins.Count; i++)
        {
            int n = i; var win = _wins[i]; double left = Rim + i * (wide + Space) - 1; /* the edge of the box is one wide */ var body = Ui.Button(new Border { Width = wide, Height = high }, () => { Dismiss(); _app.Restore(win); }, new Thickness(0)); body.Background = Brushes.Transparent; Canvas.SetLeft(body, left); Canvas.SetTop(body, Rim - 1); _canvas.Children.Add(body); System.Windows.Automation.AutomationProperties.SetName(body, win.Title);
            var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 7, 0) }; Load(icon, win.App, k); var title = Ui.Label(win.Title, 12); title.VerticalAlignment = VerticalAlignment.Center; title.TextTrimming = TextTrimming.CharacterEllipsis; title.MaxWidth = Math.Max(20, wide - 72);
            var close = Ui.Button(Ui.Glyph("\uE711", 9), () => { _app.Close(new[] { win }); Dismiss(); }, new Thickness(5), 9); close.VerticalAlignment = VerticalAlignment.Center; close.Margin = new Thickness(5, 0, 0, 0); System.Windows.Automation.AutomationProperties.SetName(close, L.T("Close"));
            var pill = new Border { Height = Foot, CornerRadius = new CornerRadius(Foot / 2), Padding = new Thickness(10, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, title, close } } }.Themed(Border.BackgroundProperty, "Hover"); var row = new Grid { Width = wide, Children = { pill } }; Canvas.SetLeft(row, left); Canvas.SetTop(row, Rim + high + Under - 1); _canvas.Children.Add(row);
            _spots.Add(default); if (Native.DwmRegisterThumbnail(shots, win.Handle, out var t) != 0) continue; _thumbs.Add(t); var r = _spots[n] = Fit(t, (left + 1) * k, Rim * k, wide * k, high * k, 0); void Ring(bool on) => _rings?.Put(n, r.Left, r.Top, r.Width, r.Height, on ? lit : ink); Ring(false); body.MouseEnter += (_, _) => Ring(true); body.MouseLeave += (_, _) => Ring(false);
        }
    }
    private static async void Load(Image im, AppEntry a, double k) => im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)(16 * k));

    /// <summary>Shows a thumbnail centred in a box, keeping its shape.</summary>
    /// <returns>Where it is, in the same pixels.</returns>
    internal static Native.RECT Fit(IntPtr t, double x, double y, double w, double h, byte strong = 255)
    {
        Native.DwmQueryThumbnailSourceSize(t, out var src);
        double f = src.W > 0 && src.H > 0 ? Math.Min(w / src.W, h / src.H) : 1, tw = src.W * f, th = src.H * f; int l = (int)(x + (w - tw) / 2), top = (int)(y + (h - th) / 2);
        var p = new Native.THUMBPROPS { Flags = 1 | 4 | 8, Opacity = strong, Visible = true, Dest = new Native.RECT { Left = l, Top = top, Right = l + (int)tw, Bottom = top + (int)th } };
        Native.DwmUpdateThumbnailProperties(t, ref p); return p.Dest;
    }

    internal static void Hide(IntPtr t) { var p = new Native.THUMBPROPS { Flags = 8, Visible = false }; Native.DwmUpdateThumbnailProperties(t, ref p); }

    private List<Win> _wins = new(); private double _step;
    /// <summary>A click with the middle button closes the window under the pointer.</summary>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !IsShown) return; double x = e.GetPosition(_canvas).X - Space; int i = (int)(x / _step);
        if (x >= 0 && i < _wins.Count && x - i * _step < _step - Space) { e.Handled = true; _app.Close(new[] { _wins[i] }); Dismiss(); }
    }
    protected override void OnMouseEnter(MouseEventArgs e) => _timer.Stop();
    protected override void OnMouseLeave(MouseEventArgs e) => DismissSoon();
    public void DismissSoon() { if (IsShown) { _timer.Stop(); _timer.Start(); } }
    public void Dismiss() { _timer.Stop(); if (!IsShown) return; IsShown = false; Clear(); Hide(); if (Soft) { _come.Stop(); _fill = null; _canvas.Opacity = 0; _rings?.Dispose(); _rings = null; _sheet.Leave(_icon); } Dismissed?.Invoke(); }
    protected override void OnClosed(EventArgs e) { _timer.Stop(); _come.Stop(); Clear(); _rings?.Dispose(); _rings = null; _sheet.End(); base.OnClosed(e); }
    public event Action? Dismissed;
    private void Clear() { foreach (var t in _thumbs) Native.DwmUnregisterThumbnail(t); _thumbs.Clear(); _canvas.Children.Clear(); if (_rings != null) for (int i = 0; i < _spots.Count; i++) _rings.Hide(i); _spots.Clear(); }
}
