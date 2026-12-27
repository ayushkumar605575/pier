using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Calls back once per frame the screen really shows. WPF's own frame event runs at about 60 a second on any screen;
/// this one waits for Windows' compositor, so it follows a 90 or 144 Hz screen. The thread exists only during movement.
/// </summary>
internal sealed class Pacer
{
    private readonly Action _frame; private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; private volatile Run? _run;
    private sealed class Run { }
    public Pacer(Action frame) => _frame = frame;
    /// <summary>The most frames a second, or 0 for as many as the screen shows. A screen slower than this is simply followed.</summary>
    public int Limit { get => _limit; set => _limit = value; }
    private volatile int _limit;

    public void Start()
    {
        if (_run != null) return; var run = _run = new Run();
        new Thread(() =>
        {
            long due = 0; var watch = new Motion.Watch();
            while (_run == run && !_ui.HasShutdownStarted)
            {
                if (Native.DwmFlush() != 0) Thread.Sleep(8); // the compositor is restarting
                int own = _limit, all = Motion.Most, most = own == 0 ? all : all == 0 ? own : Math.Min(own, all); if (most > 0)
                {
                    long now = Stopwatch.GetTimestamp(), step = Stopwatch.Frequency / most; if (now < due - step / 8) continue; // skipped before the interface thread is woken
                    due = Math.Max(due, now - step / 2) + step;
                }
                try { _ui.InvokeAsync(() => { if (_run == run) _frame(); }, DispatcherPriority.Render).Wait(); } // never more than one frame waiting
                catch (OperationCanceledException) { return; }
                watch.Frame();
            }
            _ui.BeginInvoke(DispatcherPriority.Background, () => (System.Windows.Application.Current as App)?.Used());
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Pier frames" }.Start();
    }
    public void Stop() => _run = null;
}
