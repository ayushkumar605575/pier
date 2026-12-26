using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.Devices.Enumeration;

namespace Pier;

/// <summary>
/// Says when headphones, a mouse or another Bluetooth device run low. Windows raises an event when a level changes; Pier never asks for it again and again. Levels of devices that aren't connected are old, so they don't count.
/// </summary>
internal sealed class Charge : IDisposable
{
    private sealed class Part { public string Name = "", Device = ""; public bool Main, On; public int? Level; }
    private readonly Dictionary<string, Part> _parts = new(); private readonly Dictionary<string, int> _told = new(); private readonly Dispatcher _ui; private readonly DispatcherTimer _soon; private DeviceWatcher? _watch; private bool _closed;

    public Charge(Dispatcher ui)
    {
        _ui = ui; _soon = new(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(20) }; _soon.Tick += (_, _) => { _soon.Stop(); Look(); }; // a device that has just connected still has its old level for a moment
        try
        {
            var w = DeviceInformation.CreateWatcher(Bluetooth.Devices, Bluetooth.Asked, DeviceInformationKind.Device);
            w.Added += (_, d) => Post(() => { var p = new Part { Name = d.Name, Main = d.Id.Contains("DEV_", StringComparison.OrdinalIgnoreCase), Device = d.Id }; _parts[d.Id] = p; Read(p, d.Properties); });
            w.Updated += (_, d) => Post(() => { if (_parts.TryGetValue(d.Id, out var p)) Read(p, d.Properties); });
            w.Removed += (_, d) => Post(() => _parts.Remove(d.Id)); w.EnumerationCompleted += (_, _) => { }; w.Start(); _watch = w;
        }
        catch (Exception e) when (Player.Odd(e)) { }
    }
    private void Post(Action a) => _ui.BeginInvoke(() => { if (!_closed) a(); });
    private void Read(Part p, IReadOnlyDictionary<string, object> now)
    {
        if (now.TryGetValue(Bluetooth.Container, out var c) && c?.ToString() is { Length: > 0 } device) p.Device = device;
        if (now.TryGetValue(Bluetooth.Connected, out var on)) p.On = on is true; if (now.TryGetValue(Bluetooth.Battery, out var level)) p.Level = level is byte b && b <= 100 ? b : null;
        if (p.On || p.Level != null) if (!_soon.IsEnabled) _soon.Start();
    }
    private void Look()
    {
        foreach (var g in _parts.Values.GroupBy(p => p.Device))
        {
            if (!g.Any(p => p.On) || g.FirstOrDefault(p => p.Level != null)?.Level is not { } level) continue;
            int told = _told.GetValueOrDefault(g.Key, 100); bool tell = Falls(ref told, level); _told[g.Key] = told; string name = (g.FirstOrDefault(p => p.Main) ?? g.First()).Name;
            if (tell && name.Length > 0) Osd.Message("\uE851", $"{L.T("{0} is running low", name)}  ·  {level}%", null, true);
        }
    }
    /// <summary>At 20, 10 and 5 percent, each once, until it has been charged.</summary>
    internal static bool Falls(ref int told, int level)
    {
        if (level > 25) { told = 100; return false; } int step = level <= 5 ? 5 : level <= 10 ? 10 : level <= 20 ? 20 : 100; if (step >= told) return false; told = step; return true;
    }
    public void Dispose()
    {
        _closed = true; _soon.Stop(); try { if (_watch?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watch.Stop(); } catch (Exception e) when (Player.Odd(e)) { } _watch = null;
    }
}
