using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The progress and small icons that programs give the Windows taskbar, for the dock. Programs ask the taskbar for the window that receives them; while
/// Pier hides the taskbar, it names its own there and passes every message on, so the taskbar stays right too. Programs keep the answer as long as that
/// window exists, so passing on must go on when the feature is turned off. Only what programs send is used; nothing is asked and nothing is read.
/// </summary>
internal sealed class Badges
{
    private sealed class Mark { public int State; public double Value; public BitmapSource? Icon; }
    private const string Name = "TaskbandHWND"; private const int Most = 64, Pause = 500;
    private readonly App _app; private readonly IntPtr _own; private IntPtr _real; private bool _on; private long _shown;
    private readonly Dictionary<IntPtr, Mark> _marks = new(); private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(Pause) };

    public Badges(App app, IntPtr own) { _app = app; _own = own; _wait.Tick += (_, _) => Show(); }

    private static IntPtr Tray => Taskbar.Real();
    private static IntPtr Real(IntPtr tray) { var bar = tray == IntPtr.Zero ? tray : Native.FindWindowExW(tray, IntPtr.Zero, "ReBarWindow32", null); return bar == IntPtr.Zero ? bar : Native.FindWindowExW(bar, IntPtr.Zero, "MSTaskSwWClass", null); }
    /// <summary>Another program that does the same is left alone.</summary>
    private static bool Foreign(IntPtr now, IntPtr real) { if (now == real || !Native.IsWindow(now)) return false; Native.GetWindowThreadProcessId(now, out var pid); return pid != Environment.ProcessId; }

    public void Take()
    {
        var tray = Tray; var real = Real(tray); if (real == IntPtr.Zero) return; /* a Windows that does this in another way */ var now = Native.GetPropW(tray, Name); if (Foreign(now, real)) return;
        _real = real; _on = true; if (now != _own) Native.SetPropW(tray, Name, _own);
    }
    public void Leave() { _on = false; _wait.Stop(); _marks.Clear(); Restore(); }
    /// <summary>Gives the taskbar its own window back, also after a forced kill.</summary>
    public static void Restore() { var tray = Tray; var real = Real(tray); if (real == IntPtr.Zero) return; var now = Native.GetPropW(tray, Name); if (now != real && !Foreign(now, real)) Native.SetPropW(tray, Name, real); }

    /// <summary>A message meant for the taskbar.</summary>
    public IntPtr Got(int m, IntPtr w, IntPtr l)
    {
        int what = m - 0x400; if (_on) switch (what)
        {
            case 64: double v = Math.Round(Math.Clamp((long)l, 0, 65535) / 65535.0, 2); Set(w, x => (x.State is 0 or 1 ? 2 : x.State, v, x.Icon)); break;
            case 65: int s = (int)((long)l & 15); s = (s & 4) != 0 ? 4 : (s & 8) != 0 ? 8 : (s & 2) != 0 ? 2 : s & 1; Set(w, x => (s, s == 0 ? 0 : x.Value, x.Icon)); break;
            case 79: var i = Picture(l); Set(w, x => (x.State, x.Value, i)); break; // read now: the program may delete it afterwards
        }
        if (!Native.IsWindow(_real) && (_real = Real(Tray)) == IntPtr.Zero) return IntPtr.Zero;
        if (what is 64 or 65) { Native.PostMessageW(_real, (uint)m, w, l); return IntPtr.Zero; } // these two are posted by programs too
        Native.SendMessageTimeoutW(_real, (uint)m, w, l, 2, 300, out var r); return r;
    }
    internal static BitmapSource? Picture(IntPtr icon, int most = 64)
    {
        if (icon == IntPtr.Zero) return null;
        try { var b = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); if (b.PixelWidth > most) return null; b.Freeze(); return b; }
        catch (Exception e) when (e is COMException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; } // not an icon
    }
    private void Set(IntPtr h, Func<Mark, (int State, double Value, BitmapSource? Icon)> to)
    {
        if (!_marks.TryGetValue(h, out var x)) { if (_marks.Count >= Most || !Native.IsWindow(h)) return; x = new Mark(); }
        var n = to(x); if (n.State == x.State && n.Value == x.Value && n.Icon == x.Icon) return; (x.State, x.Value, x.Icon) = n;
        if (x.State == 0 && x.Icon == null) _marks.Remove(h); else _marks[h] = x;
        _app.Island?.Work(h, x.State, x.Value); _app.Worked(h, x.State); if (!_wait.IsEnabled) { if (Environment.TickCount64 - _shown >= Pause) Show(); else _wait.Start(); } // however often a program reports, the dock is drawn at most twice a second
    }
    /// <summary>How far this one window is, as it told Windows.</summary>
    public int State(IntPtr h) => _marks.TryGetValue(h, out var x) ? x.State : 0;
    private void Show() { _wait.Stop(); _shown = Environment.TickCount64; _app.Marked(); }
    /// <summary>Forgets closed windows.</summary>
    public void Clean() { if (_marks.Count > 0) foreach (var h in _marks.Keys.Where(h => !Native.IsWindow(h)).ToList()) _marks.Remove(h); }

    /// <summary>What an app's icon shows: of several windows, the one most in need of attention.</summary>
    /// <param name="one">Only this window, for an icon that stands for one.</param>
    public (int State, double Value, BitmapSource? Icon) For(string app, IntPtr one = default)
    {
        if (_marks.Count == 0) return default; (int State, double Value, BitmapSource? Icon) r = default;
        foreach (var w in _app.Tracker.Windows) if (w.App.Id == app && (one == IntPtr.Zero || w.Handle == one) && _marks.TryGetValue(w.Handle, out var x)) { if (Rank(x.State) > Rank(r.State)) (r.State, r.Value) = (x.State, x.Value); r.Icon ??= x.Icon; }
        return r;
        static int Rank(int s) => s switch { 4 => 4, 8 => 3, 2 => 2, 1 => 1, _ => 0 };
    }
}

/// <summary>A bar and a small icon on top of a dock icon. It shares the icon's transforms, so it needs nothing of its own while the dock moves.</summary>
internal sealed class MarkView : FrameworkElement
{
    private static readonly Brush Track = Fixed(0xB0, 0, 0, 0), Failed = Fixed(0xFF, 0xFF, 0x45, 0x3A), Paused = Fixed(0xFF, 0xFF, 0xCC, 0); private static readonly Pen Edge = Line();
    private static readonly DependencyProperty Ink = DependencyProperty.Register("Ink", typeof(Brush), typeof(MarkView), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
    private (int State, double Value, BitmapSource? Icon) _now; private bool _asks, _waits; private static readonly Brush Waiting = Fixed(0xFF, 0x3A, 0x86, 0xF0); private static readonly Pen Hand = Hands(); private static Pen Hands() { var p = new Pen(Brushes.White, 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; } private static readonly Brush Asks = Fixed(0xFF, 0xFF, 0x9F, 0x0A); private static readonly Pen Around = White(); private static Pen White() { var p = new Pen(Brushes.White, 1.2); p.Freeze(); return p; }
    public MarkView(double size, Transform moves) { Width = Height = size; IsHitTestVisible = false; RenderTransform = moves; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); this.Themed(Ink, "Accent"); }
    private static Brush Fixed(byte a, byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromArgb(a, r, g, b)); x.Freeze(); return x; }
    private static Pen Line() { var p = new Pen(Fixed(0x90, 0xFF, 0xFF, 0xFF), 0.8); p.Freeze(); return p; }
    /// <param name="asks">One of its dialogs waits behind other windows.</param>
    /// <param name="waits">Pier tells the user when it is done (Waits.cs).</param>
    /// <returns>Whether it looks different now.</returns>
    public bool Set((int State, double Value, BitmapSource? Icon) to, bool asks, bool waits) { if (_now == to && _asks == asks && _waits == waits) return false; _now = to; _asks = asks; _waits = waits; InvalidateVisual(); return true; }
    protected override void OnRender(DrawingContext d)
    {
        double s = Width; if (_now.State != 0)
        {
            double h = Math.Max(4, s * 0.1), w = s * (_now.Icon != null ? 0.48 : 0.76), x = s * 0.12, y = s * 0.78, r = h / 2; d.DrawRoundedRectangle(Track, Edge, new Rect(x, y, w, h), r, r);
            var fill = _now.State switch { 4 => Failed, 8 => Paused, _ => (Brush)GetValue(Ink) };
            if (_now.State == 1) { d.PushOpacity(0.55); d.DrawRoundedRectangle(fill, null, new Rect(x, y, w, h), r, r); d.Pop(); } // busy, without saying how far
            else if (_now.Value > 0) d.DrawRoundedRectangle(fill, null, new Rect(x, y, Math.Max(h, w * _now.Value), h), r, r);
        }
        if (_now.Icon != null) d.DrawImage(_now.Icon, new Rect(s * 0.62, s * 0.6, s * 0.4, s * 0.4));
        if (!_asks && !_waits) return; double q = Math.Max(7, s * 0.17), at = q * 0.8; if (!_asks) { d.DrawEllipse(Waiting, Around, new Point(at, at), q, q); d.DrawLine(Hand, new Point(at, at), new Point(at, at - q * 0.58)); d.DrawLine(Hand, new Point(at, at), new Point(at + q * 0.42, at + q * 0.2)); return; } /* a small clock */ d.DrawEllipse(Asks, Around, new Point(at, at), q, q); // on the left: the red dot is on the right
        var mark = new FormattedText("?", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), q * 1.5, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip); d.DrawText(mark, new Point(at - mark.Width / 2, at - mark.Height / 2));
    }
}
