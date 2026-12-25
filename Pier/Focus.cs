using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Pier;

/// <summary>A countdown shown in the top bar. It wakes once a minute, and every second only in the last one.</summary>
public sealed class FocusTimer : IDisposable
{
    private readonly App _app; private readonly DispatcherTimer _tick = new(DispatcherPriority.Background); private DateTime _end; private TimeSpan _left; private List<Dim> _dims = new();
    public bool Running { get; private set; } public bool Paused { get; private set; }
    /// <summary>The timer keeps everything else dark, so the strip of Stage Manager stays away too. Not when it is dark all the time: then it is needed.</summary>
    public bool Dimming => _dims.Count > 0 && ByTimer;
    private bool ByTimer => Running && !Paused && _app.Settings.FocusDim; private bool _byTimer;
    public event Action? Changed;
    public FocusTimer(App app) { _app = app; _tick.Tick += (_, _) => Arm(); }

    public TimeSpan Left { get { if (!Running) return default; var t = Paused ? _left : _end - DateTime.UtcNow; return t > TimeSpan.Zero ? t : TimeSpan.Zero; } }
    public string Text => !Running ? "" : Left.TotalSeconds > 60 ? L.T("{0} min", (int)Math.Ceiling(Left.TotalSeconds / 60 - 0.01)) : $"0:{Math.Min(59, (int)Math.Ceiling(Left.TotalSeconds)):00}";

    public void Start(double minutes) { Running = true; Paused = false; _end = DateTime.UtcNow.AddMinutes(minutes); Arm(); Follow(); }
    public void Add(double minutes) { if (!Running) return; if (Paused) _left += TimeSpan.FromMinutes(minutes); else _end = _end.AddMinutes(minutes); Arm(); }
    public void Pause() { if (!Running) return; if (Paused) _end = DateTime.UtcNow + _left; else _left = Left; Paused = !Paused; Arm(); Follow(); }
    public void Stop() { Running = Paused = false; _tick.Stop(); Follow(); Changed?.Invoke(); }
    public void Toggle() { if (Running) Stop(); else Start(_app.Settings.FocusMinutes); }

    private void Arm()
    {
        _tick.Stop(); if (!Running) return;
        if (!Paused)
        {
            double s = Left.TotalSeconds; // the clock of the PC decides, so time asleep counts too
            if (s <= 0) { Stop(); Osd.Stay("\uE916", L.T("Focus time is over")); System.Media.SystemSounds.Asterisk.Play(); return; }
            _tick.Interval = TimeSpan.FromSeconds(s > 60 ? Math.Min(s - 60, s % 60) + 0.03 : s % 1 + 0.03); _tick.Start();
        }
        Changed?.Invoke();
    }

    /// <summary>Puts the shade just beneath the window in use. Called whenever another window comes to the front.</summary>
    public void Follow() => Follow(false);
    /// <param name="again">Also while one of Pier's own windows is in front, such as Settings.</param>
    private void Follow(bool again)
    {
        bool timer = ByTimer; if (!timer && !_app.Settings.Dim) { if (_dims.Count > 0) { _dims.ForEach(d => d.Leave()); _dims.Clear(); } Strip(); return; }
        bool fresh = _dims.Count == 0; if (fresh) { _dims = Native.Monitors().Select(m => Dim.TryCreate(m, (float)_app.Settings.DimStrength)).OfType<Dim>().ToList(); if (_dims.Count == 0) return; } fresh |= again; Strip();
        var h = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(h, out var pid); if (pid == Environment.ProcessId && !fresh) return;
        if (Native.Class(h) is "Progman" or "WorkerW") { _dims.ForEach(d => d.Show(false)); return; } // the desktop itself is in use
        for (var owner = h; owner != IntPtr.Zero; owner = Native.GetWindow(owner, 4)) h = owner; // a dialog keeps its main window bright
        if (_app.Tracker.Windows.All(w => w.Handle != h)) { if (!fresh || Native.IsIconic(_app.Tracker.Foreground) || !Native.IsWindow(_app.Tracker.Foreground)) return; h = _app.Tracker.Foreground; if (Native.Class(h) is "Progman" or "WorkerW") { _dims.ForEach(d => d.Show(false)); return; } } // Start, the taskbar and so on
        var at = Native.MonitorFromWindow(h, 2); foreach (var d in _dims) if (timer || (d.Monitor == at || _app.Settings.DimScreens) && !_app.Tracker.FilledOn(d.Monitor)) d.Under(h); else d.Show(false); // a film on the other screen stays as it is
    }
    private void Strip() { if (_byTimer == Dimming) return; _byTimer = Dimming; _app.UpdateStages(); }
    /// <summary>After settings changed.</summary>
    public void Apply() { _dims.ForEach(d => d.Fade((float)_app.Settings.DimStrength)); if (_dims.Count > 0 || _app.Settings.Dim) Follow(true); }
    /// <summary>Screens were added, removed or changed.</summary>
    public void Rebuild() { if (_dims.Count == 0) return; _dims.ForEach(d => d.Dispose()); _dims.Clear(); Follow(); }
    public void Dispose() { _tick.Stop(); Running = false; _dims.ForEach(d => d.Dispose()); _dims.Clear(); }
}

/// <summary>A dark, click-through shade over one screen. It is a single colour drawn by Windows' compositor, so it needs no picture in memory.</summary>
internal sealed class Dim : IDisposable
{
    private readonly HwndSource _src; private readonly DesktopWindowTarget _target; private readonly SpriteVisual _pane; private readonly Native.MonitorInfo _mon; private bool _gone;
    public static Dim? TryCreate(Native.MonitorInfo m, float strength)
    {
        if (!Glass.Works) return null;
        try { return new Dim(m, strength); } catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or TypeInitializationException or DllNotFoundException) { return null; }
    }
    private Dim(Native.MonitorInfo m, float strength)
    {
        _mon = m; _src = new HwndSource(new HwndSourceParameters("Pier Shade") { PositionX = m.Bounds.Left, PositionY = m.Bounds.Top, Width = m.Bounds.Width, Height = m.Bounds.Height - 1, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x200000) });
        Layer.ClickThrough(_src); var c = Glass.Compositor(); _target = Glass.Target(_src.Handle);
        _pane = c.CreateSpriteVisual(); _pane.Brush = c.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)); _pane.Size = new Vector2(m.Bounds.Width, m.Bounds.Height); _pane.Opacity = 0; _target.Root = _pane; Fade(strength);
    }
    internal IntPtr Monitor => _mon.Handle; private float _at;
    public void Fade(float to) { if (_gone || to == _at) return; _at = to; using var a = _pane.Compositor.CreateScalarKeyFrameAnimation(); a.InsertKeyFrame(1, to); a.Duration = TimeSpan.FromMilliseconds(350); _pane.StartAnimation("Opacity", a); }
    internal IntPtr Handle => _src.Handle;
    public void Under(IntPtr window) { if (!_gone) Native.SetWindowPos(_src.Handle, window, _mon.Bounds.Left, _mon.Bounds.Top, _mon.Bounds.Width, _mon.Bounds.Height - 1, Native.SWP_NOACTIVATE | 0x40); }
    public void Show(bool on) { if (!_gone) Native.ShowWindow(_src.Handle, on ? 8 : 0); }
    public void Leave() { if (_gone) return; Fade(0); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; t.Tick += (_, _) => { t.Stop(); Dispose(); }; t.Start(); }
    public void Dispose() { if (_gone) return; _gone = true; _pane.Dispose(); _target.Dispose(); _src.Dispose(); }
}
