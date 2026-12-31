using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// After some minutes without mouse and keyboard, a soft picture of the wallpaper covers every screen, with a clock on the main one. Made only while Settings.CalmAfter is on. It is no lock.
/// One timer waits for the moment when it would be time: while the PC is used it finds that out only then, and waits for what is left. Once the picture is there, only the clock is drawn, once a minute.
/// </summary>
internal sealed class Calm : IDisposable
{
    private readonly App _app; private readonly DispatcherTimer _due = new(DispatcherPriority.Background); private readonly List<Window> _over = new(); private StackPanel? _clock; private IntPtr _before; private Native.POINT _at; private long _since; private bool _locked, _closed; private Pacer? _fade;
    public Calm(App app) { _app = app; _due.Tick += (_, _) => Look(); SystemEvents.SessionSwitch += OnSession; Arm(); }

    public bool On => _over.Count > 0;
    /// <summary>The dock, the bar and the island stay beneath this one (App.KeepUnderCorners).</summary>
    internal Window? Lowest => _over.FirstOrDefault();
    private double After => _app.Settings.CalmAfter * 60;
    /// <summary>The time was changed, or it begins anew.</summary>
    internal void Arm() { if (!On) Wait(After - Native.Idle()); }
    private void Wait(double seconds) { _due.Stop(); if (_closed || After <= 0) return; _due.Interval = TimeSpan.FromSeconds(Math.Max(1, seconds)); _due.Start(); }
    private void Look() { double left = After - Native.Idle(); if (left > 0.3) Wait(left); else if (_locked || Busy) Wait(60); else Show(); }
    /// <summary>Someone is watching or talking, although nobody touches the PC.</summary>
    private bool Busy => _app.Tracker.Filled || _app.Status.Playing || InUse.Read("microphone").Count > 0 || InUse.Read("webcam").Count > 0;
    private void OnSession(object s, SessionSwitchEventArgs e) => _app.Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return; if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) { _locked = true; Leave(); } else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) _locked = false;
    });

    /// <summary>Now, whether it is time or not.</summary>
    /// <param name="asked">The user clicked for it, so the hand is still on the mouse for a moment.</param>
    public void Show(bool asked = false)
    {
        if (On || _closed) return; _due.Stop(); Mouse.Capture(null); /* a pop-up that was left open would keep the mouse for itself */ _before = Native.GetForegroundWindow(); Native.GetCursorPos(out _at); _since = asked ? Environment.TickCount64 : 0; var wall = Soft(LaunchpadWindow.Wallpaper()); IntPtr main = default;
        foreach (var m in Native.Monitors().OrderBy(m => m.Primary)) // the main one last, because it gets the keyboard
        {
            var root = new Grid(); if (wall != null) root.Children.Add(new Image { Source = wall, Stretch = Stretch.UniformToFill }); if (m.Primary) root.Children.Add(_clock = Clock(m));
            var w = new Window { Title = "Pier Calm", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Cursor = Cursors.None, Background = new SolidColorBrush(Color.FromRgb(0x20, 0x24, 0x2C)), Content = root }; _over.Add(w);
            var h = Ui.Handle(w); Native.MakeOverlay(h, !m.Primary); Native.SetWindowLongPtrW(h, Native.GWL_EXSTYLE, new IntPtr((long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE) | 0x80000 /* layered */)); Native.SetLayeredWindowAttributes(h, 0, 0, 2); if (m.Primary) main = h;
            Ui.Put(h, m.Bounds.Left, m.Bounds.Top, m.Bounds.Width, m.Bounds.Height, 0);
            w.PreviewKeyDown += (_, e) => { e.Handled = true; Leave(); }; w.PreviewMouseDown += (_, e) => e.Handled = true; w.PreviewMouseUp += (_, e) => { e.Handled = true; Leave(); }; // not on the press: letting go would then reach what lies beneath
            w.PreviewMouseWheel += (_, _) => Leave(); w.PreviewTouchDown += (_, e) => e.Handled = true; w.PreviewTouchUp += (_, e) => { e.Handled = true; Leave(); }; w.MouseMove += (_, _) => Moved();
            w.Closing += (_, _) => { if (_over.Remove(w)) Leave(); }; w.Show();
        }
        _app.Status.Minute += Tell; Tell(); if (main == default) return; Native.TakeKeyboard(main); _over[^1].Activate(); _over[^1].Deactivated += (w, _) => Lost((Window)w!, main); Fade();
    }
    /// <summary>Another program that comes to the front wants the user: a call, for example. One of Pier's own windows doesn't, such as the bar that has just come to this screen.</summary>
    private async void Lost(Window w, IntPtr h)
    {
        await Task.Delay(150); var front = Native.GetForegroundWindow(); if (!_over.Contains(w) || front == h) return; Native.GetWindowThreadProcessId(front, out uint pid); if (front == IntPtr.Zero || pid == Environment.ProcessId) Native.TakeKeyboard(h); else Leave(false);
    }
    /// <summary>Windows also reports a movement when a window comes under a pointer that rests.</summary>
    private void Moved()
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed || !Native.GetCursorPos(out var p)) return; if (Environment.TickCount64 - _since < 900) { _at = p; return; } if (Math.Abs(p.X - _at.X) + Math.Abs(p.Y - _at.Y) > 4) Leave();
    }
    /// <summary>Windows itself fades the finished windows, so nothing is drawn for it.</summary>
    private void Fade()
    {
        long start = 0; int shown = 0; _fade = new Pacer(() =>
        {
            long now = Environment.TickCount64; if (start == 0) start = now; double t = Math.Min(1, (now - start) / (900 * Motion.Length)); int a = (int)Math.Round(255 * t * (2 - t)); if (a != shown) { shown = a; foreach (var w in _over) if (Ui.Live(w) is var h && h != IntPtr.Zero) Native.SetLayeredWindowAttributes(h, 0, (byte)a, 2); } if (t >= 1) { _fade?.Stop(); Moved(); } // a nudge just before the windows were there
        }) { Limit = 30 }; _fade.Start();
    }

    /// <summary>The small copy of the wallpaper, made eight times larger without edges (a cubic B-spline in each direction). Stretched to a whole screen as it is, it shows its pixels.</summary>
    private static ImageSource? Soft(ImageSource? small)
    {
        if (small is not BitmapSource b) return null; const int By = 8; int w = b.PixelWidth, h = b.PixelHeight; var from = new byte[w * h * 4]; b.CopyPixels(from, w * 4, 0); var wide = new float[w * By * h * 4]; var to = new byte[w * By * h * By * 4];
        static (int At, float A, float B, float C, float D) Spline(int i) { float x = (i + 0.5f) / By - 0.5f; int n = (int)MathF.Floor(x); float t = x - n, r = 1 - t; return (n, r * r * r / 6, (3 * t * t * t - 6 * t * t + 4) / 6, (3 * r * r * r - 6 * r * r + 4) / 6, t * t * t / 6); }
        for (int x = 0; x < w * By; x++) { var (n, p, q, r, s) = Spline(x); int X(int i) => Math.Clamp(n + i, 0, w - 1) * 4; int a = X(-1), c = X(0), d = X(1), e = X(2); for (int y = 0; y < h; y++) for (int k = 0; k < 3; k++) { int o = y * w * 4 + k; wide[(y * w * By + x) * 4 + k] = from[o + a] * p + from[o + c] * q + from[o + d] * r + from[o + e] * s; } }
        int line = w * By * 4; for (int y = 0; y < h * By; y++) { var (n, p, q, r, s) = Spline(y); int Y(int i) => Math.Clamp(n + i, 0, h - 1) * line; int a = Y(-1), c = Y(0), d = Y(1), e = Y(2); for (int x = 0; x < line; x++) to[y * line + x] = (byte)(wide[a + x] * p + wide[c + x] * q + wide[d + x] * r + wide[e + x] * s + 0.5f); }
        var all = BitmapSource.Create(w * By, h * By, 96, 96, PixelFormats.Bgr32, null, to, line); all.Freeze(); return all;
    }
    private static StackPanel Clock(Native.MonitorInfo m)
    {
        TextBlock Text(double size, FontWeight weight, double strength) => new() { FontSize = size, FontWeight = weight, FontFamily = new FontFamily("Segoe UI"), Foreground = new SolidColorBrush(Color.FromArgb((byte)(255 * strength), 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center }; double unit = Math.Min(m.Bounds.Width, m.Bounds.Height) / m.Scale;
        return new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = new TranslateTransform(), Children = { Text(Math.Max(48, unit * 0.15), FontWeights.Light, 0.92), Text(Math.Max(14, unit * 0.026), FontWeights.Normal, 0.75) }, Tag = unit };
    }
    /// <summary>The clock never stands in the same place for long, so that it leaves no trace on an OLED screen.</summary>
    private void Tell()
    {
        if (_clock == null) return; var now = DateTime.Now; ((TextBlock)_clock.Children[0]).Text = now.ToShortTimeString(); ((TextBlock)_clock.Children[1]).Text = now.ToString("dddd, d MMMM"); double unit = (double)_clock.Tag; int n = now.Hour * 60 + now.Minute;
        var at = (TranslateTransform)_clock.RenderTransform; at.X = Math.Round(unit * 0.16 * Math.Sin(n * 0.37)); at.Y = Math.Round(unit * 0.12 * Math.Cos(n * 0.23));
    }

    /// <param name="back">Give the keyboard back to the window that had it.</param>
    public async void Leave(bool back = true)
    {
        if (!On) return; var all = _over.ToList(); _over.Clear(); _fade?.Stop(); _fade = null; _clock = null; _app.Status.Minute -= Tell;
        foreach (var w in all) if (Ui.Live(w) is var h && h != IntPtr.Zero) { bool mine = Native.GetForegroundWindow() == h; w.Content = null; Native.SetLayeredWindowAttributes(h, 0, 0, 2); Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 1, 1, 0x16); if (back && mine && Native.IsWindowVisible(_before) && !Native.IsIconic(_before)) Native.SetForegroundWindow(_before); }
        Wait(After); await Task.WhenAll(all.Select(Ui.Drain)); foreach (var w in all) if (Ui.Live(w) != IntPtr.Zero) w.Close(); _app.Used(); // as for Launchpad: or the driver would keep the drawing surface of a whole screen
    }
    public void Dispose() { if (_closed) return; _closed = true; _due.Stop(); SystemEvents.SessionSwitch -= OnSession; Leave(); }
}
