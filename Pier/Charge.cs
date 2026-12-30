using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Panel = System.Windows.Controls.Panel;

namespace Pier;

/// <summary>A Bluetooth device that is connected. Level: in percent, if it tells Windows.</summary>
internal readonly record struct Device(string Id, string Name, int? Level)
{
    private static readonly Dictionary<string, string> _glyphs = new();
    /// <summary>The symbol for what it is. Windows is asked once for each device.</summary>
    public async Task<string> Glyph()
    {
        if (_glyphs.TryGetValue(Id, out var known)) return known; string kind = "";
        try { if (!Guid.TryParse(Id, out _)) kind = Id; else kind = string.Join(" ", (await DeviceInformation.CreateFromIdAsync(Id, new[] { Kinds }, DeviceInformationKind.DeviceContainer)).Properties.GetValueOrDefault(Kinds) as string[] ?? Array.Empty<string>()); } catch (Exception e) when (Player.Odd(e)) { }
        return _glyphs[Id] = Of(kind);
    }
    private const string Kinds = "System.Devices.CategoryIds";
    internal static string Of(string kind)
    {
        bool Is(string s) => kind.Contains(s, StringComparison.OrdinalIgnoreCase);
        return Is("Headphone") || Is("Headset") ? "\uE7F6" : Is("Mouse") ? "\uE962" : Is("Keyboard") ? "\uE765" : Is("Gam") ? "\uE7FC" : Is("Pen") ? "\uEDC6" : Is("Phone") ? "\uE8EA" : Is("Audio") || Is("Speaker") ? "\uE7F5" : "\uE702";
    }
}

/// <summary>
/// Knows how full headphones, a mouse or another Bluetooth device are, and says when one runs low. Windows raises an event when a level changes; Pier never asks for it again and again. Levels of devices that aren't connected are old, so they don't count.
/// </summary>
internal sealed class Charge : IDisposable
{
    private sealed class Part { public string Name = "", Device = ""; public bool Main, On; public int? Level; }
    private readonly Dictionary<string, Part> _parts = new(); private readonly Dictionary<string, int> _told = new(); private readonly Dispatcher _ui; private readonly DispatcherTimer _soon; private DeviceWatcher? _watch; private bool _closed;

    /// <summary>Also says it when one runs low.</summary>
    public bool Tells { get; set; }
    /// <summary>A level has changed, or a device came or went.</summary>
    public event Action? Changed;
    /// <summary>One connected, but not those that were there when Pier started.</summary>
    public event Action<Device>? Came;
    private readonly DispatcherTimer _show; private readonly HashSet<string> _here = new(); private bool _listed; private List<Device> _now = new();
    /// <summary>What is connected now.</summary>
    public IReadOnlyList<Device> Now => _now;
    private void Show()
    {
        var now = _parts.Values.GroupBy(p => p.Device).Where(g => g.Any(p => p.On) && !Bluetooth.Here(g.Key)).Select(g => new Device(g.Key, (g.FirstOrDefault(p => p.Main) ?? g.First()).Name, g.FirstOrDefault(p => p.Level != null)?.Level)).Where(d => d.Name.Length > 0).OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var came = now.Where(d => !_here.Contains(d.Id)).ToList(); _here.Clear(); _here.UnionWith(now.Select(d => d.Id)); if (!now.SequenceEqual(_now)) { _now = now; Changed?.Invoke(); } if (_listed) foreach (var d in came) Came?.Invoke(d); else _listed = _done;
    }
    private bool _done;

    public Charge(Dispatcher ui)
    {
        _show = new(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromMilliseconds(400) }; _show.Tick += (_, _) => { _show.Stop(); Show(); }; // a device is a dozen services, which come one after another
        _ui = ui; _soon = new(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(20) }; _soon.Tick += (_, _) => { _soon.Stop(); Look(); }; // a device that has just connected still has its old level for a moment
        try
        {
            var w = DeviceInformation.CreateWatcher(Bluetooth.Devices, Bluetooth.Asked, DeviceInformationKind.Device);
            w.Added += (_, d) => Post(() => { var p = new Part { Name = d.Name, Main = d.Id.Contains("DEV_", StringComparison.OrdinalIgnoreCase), Device = d.Id }; _parts[d.Id] = p; Read(p, d.Properties); });
            w.Updated += (_, d) => Post(() => { if (_parts.TryGetValue(d.Id, out var p)) Read(p, d.Properties); });
            w.Removed += (_, d) => Post(() => { _parts.Remove(d.Id); _show.Start(); }); w.EnumerationCompleted += (_, _) => Post(() => { _done = true; _show.Start(); }); w.Start(); _watch = w;
        }
        catch (Exception e) when (Player.Odd(e)) { }
    }
    private void Post(Action a) => _ui.BeginInvoke(() => { if (!_closed) a(); });
    private void Read(Part p, IReadOnlyDictionary<string, object> now)
    {
        if (now.TryGetValue(Bluetooth.Container, out var c) && c?.ToString() is { Length: > 0 } device) p.Device = device;
        if (now.TryGetValue(Bluetooth.Connected, out var on)) p.On = on is true; if (now.TryGetValue(Bluetooth.Battery, out var level)) p.Level = level is byte b && b <= 100 ? b : null;
        _show.Stop(); _show.Start(); if (p.On || p.Level != null) if (!_soon.IsEnabled) _soon.Start();
    }
    private void Look()
    {
        if (!Tells) return;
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
        _closed = true; _soon.Stop(); _show.Stop(); try { if (_watch?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watch.Stop(); } catch (Exception e) when (Player.Odd(e)) { } _watch = null;
    }
}

public sealed partial class TopBarWindow
{
    private readonly StackPanel _devices = new() { Orientation = Orientation.Horizontal }; private Border _devBox = null!; private string _devSeen = "";
    /// <summary>The batteries of Bluetooth devices in the bar: a symbol and a number for each that tells its level.</summary>
    internal async void ShowDevices()
    {
        var opt = _app.Settings; var all = opt.ShowDevices ? _app.Devices.Where(d => d.Level != null).ToList() : new(); Symbol(_devBox, all.Count > 0, "devices", all.Any(d => d.Level <= opt.LowBattery));
        string seen = string.Join("|", all.Select(d => d.Id + d.Level)); if (seen == _devSeen) return; _devSeen = seen; var kinds = new List<string>(); foreach (var d in all.Take(4)) kinds.Add(await d.Glyph()); if (seen != _devSeen) return;
        _devices.Children.Clear(); for (int i = 0; i < kinds.Count; i++)
        {
            var g = Ui.Glyph(kinds[i], 13); if (i > 0) g.Margin = new Thickness(9, 0, 0, 0); _devices.Children.Add(g); var t = Ui.Label("", 12); t.Text = all[i].Level + "%"; t.Margin = new Thickness(4, 0, 0, 0); if (all[i].Level <= Weak20) g.Foreground = t.Foreground = Low; _devices.Children.Add(t);
        }
        string says = string.Join("\n", all.Select(d => d.Name + ": " + d.Level + "%")); _devBox.ToolTip = says; AutomationProperties.SetName(_devBox, says.Replace("\n", ", "));
    }
    private const int Weak20 = 20; private static readonly Brush Low = new SolidColorBrush(Color.FromRgb(0xF0, 0x55, 0x4A));

    /// <summary>A line for each connected device: what it is, its name and its battery. Kept right while the pop-up is open.</summary>
    /// <returns>Ends that.</returns>
    private Action Devices(Panel at, Func<int, UIElement?>? head = null)
    {
        bool shut = false; int turn = 0; Fill(); _app.DevicesChanged += Fill; return () => { shut = true; _app.DevicesChanged -= Fill; };
        async void Fill()
        {
            int mine = ++turn; IReadOnlyList<Device> all = _app.Watches ? _app.Devices : await Bluetooth.ReadAsync(); var kinds = new List<string>(); foreach (var d in all) kinds.Add(await d.Glyph()); if (shut || mine != turn) return; at.Children.Clear(); if (head?.Invoke(all.Count) is { } top) at.Children.Add(top);
            for (int i = 0; i < all.Count; i++)
            {
                var d = all[i]; var g = Ui.Glyph(kinds[i], 13); g.Width = 26; var name = Text(d.Name, 12); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; var row = new DockPanel { Margin = new Thickness(7, 3, 7, 3), Height = 20 };
                if (d.Level is int level)
                {
                    var b = Ui.Glyph(((char)(level >= 95 ? 0xE83F : 0xE850 + Math.Clamp((int)Math.Round(level / 10.0), 0, 9))).ToString(), 14); b.Margin = new Thickness(6, 0, 0, 0); var n = Text(level + "%", 12, "SubText"); n.VerticalAlignment = VerticalAlignment.Center; if (level <= Weak20) b.Foreground = n.Foreground = Low; DockPanel.SetDock(b, Dock.Right); DockPanel.SetDock(n, Dock.Right); row.Children.Add(b); row.Children.Add(n);
                }
                DockPanel.SetDock(g, Dock.Left); row.Children.Add(g); row.Children.Add(name); at.Children.Add(row);
            }
        }
    }
    private void DevicesPopup()
    {
        var p = new StackPanel { Width = 260 }; var list = new StackPanel(); p.Children.Add(list); var end = Devices(list, n => { if (n > 0) return null; var none = Ui.Label("No Bluetooth device is connected", 12, "SubText"); none.Margin = new Thickness(7, 4, 7, 6); return none; });
        p.Children.Add(new Border { Height = 1, Margin = new Thickness(7, 8, 7, 4) }.Themed(Border.BackgroundProperty, "Hover")); var g = Ui.Glyph("\uE702"); g.Width = 26; p.Children.Add(Named(Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { g, Ui.Label("Bluetooth settings") } }, () => Shell.Open("ms-settings:bluetooth"), new Thickness(7, 6, 7, 6)), L.T("Bluetooth settings"))); Popup(_devBox, p, end);
    }
}
