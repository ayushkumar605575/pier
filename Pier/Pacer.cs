using System;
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

    public void Start()
    {
        if (_run != null) return; var run = _run = new Run();
        new Thread(() =>
        {
            while (_run == run && !_ui.HasShutdownStarted)
            {
                if (Native.DwmFlush() != 0) Thread.Sleep(8); // the compositor is restarting
                try { _ui.InvokeAsync(() => { if (_run == run) _frame(); }, DispatcherPriority.Render).Wait(); } // never more than one frame waiting
                catch (OperationCanceledException) { return; }
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Pier frames" }.Start();
    }
    public void Stop() => _run = null;
}
