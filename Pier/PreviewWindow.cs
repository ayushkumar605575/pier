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

    private readonly App _app;
    public PreviewWindow(App app)
    { _app = app;
        Title = "Pier Preview"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        SetResourceReference(BackgroundProperty, "Panel"); Content = _canvas;
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd);
        int round = 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4); // rounded corners on Windows 11
        _timer.Tick += (_, _) => { _timer.Stop(); if (!IsMouseOver) Dismiss(); };
    }

    internal void ShowFor(List<Win> wins, int ax, int ay, Native.MonitorInfo mon, string edge, double TileW)
    {
        double TileH = TileW * 0.625;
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

    /// <summary>Shows a thumbnail centred in a box, keeping its shape.</summary>
    /// <returns>Where it is, in the same pixels.</returns>
    internal static Native.RECT Fit(IntPtr t, double x, double y, double w, double h)
    {
        Native.DwmQueryThumbnailSourceSize(t, out var src);
        double f = src.W > 0 && src.H > 0 ? Math.Min(w / src.W, h / src.H) : 1, tw = src.W * f, th = src.H * f; int l = (int)(x + (w - tw) / 2), top = (int)(y + (h - th) / 2);
        var p = new Native.THUMBPROPS { Flags = 1 | 4 | 8, Opacity = 255, Visible = true, Dest = new Native.RECT { Left = l, Top = top, Right = l + (int)tw, Bottom = top + (int)th } };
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
    public void Dismiss() { _timer.Stop(); if (!IsShown) return; IsShown = false; Clear(); Hide(); Dismissed?.Invoke(); }
    public event Action? Dismissed;
    private void Clear() { foreach (var t in _thumbs) Native.DwmUnregisterThumbnail(t); _thumbs.Clear(); _canvas.Children.Clear(); }
}
