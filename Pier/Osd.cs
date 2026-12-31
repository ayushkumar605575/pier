using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Windows.Devices.Enumeration;

namespace Pier;

/// <summary>Small pop-up for volume, brightness and connected disks. Created when needed, gone afterwards.</summary>
internal sealed class Osd : Window
{
    private static Osd? _now, _note;
    private readonly TextBlock _icon = Ui.Glyph("", 20), _text = Ui.Label("", 13); private readonly Border _fill, _track, _box; private readonly DispatcherTimer _timer = new(); private Action? _click; private IntPtr _screen;

    private Osd()
    {
        Title = "Pier Popup"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
        _fill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left }.Themed(Border.BackgroundProperty, "Accent");
        if (Looks.On) _fill.CornerRadius = new CornerRadius(5); _track = new Border { Width = 190, Height = Looks.On ? 10 : 6, CornerRadius = _fill.CornerRadius, Child = _fill, Margin = new Thickness(14, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Hover");
        _text.MinWidth = 38; var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _icon, _track, _text } };
        var box = new Border { Child = row, Padding = new Thickness(18, 13, 16, 13), BorderThickness = new Thickness(1) }.Glassy().Themed(Border.CornerRadiusProperty, "R16").Themed(Border.BorderBrushProperty, "Hover"); _box = box;
        box.MouseLeftButtonUp += (_, _) => { _click?.Invoke(); Finish(); };
        Content = box; Native.MakeOverlay(Ui.Handle(this)); _timer.Tick += (_, _) => { if (!IsMouseOver) Finish(); };
        Closed += (_, _) => { _timer.Stop(); if (_now == this) _now = null; };
    }
    private void Finish() { _timer.Stop(); if (_now == this) _now = null; if (_note == this) _note = null; Frost.Leave(_box); var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160)); a.Completed += (_, _) => Close(); BeginAnimation(OpacityProperty, a.Paced()); }

    public static string Speaker(Audio a) => a.Muted || a.Level == 0 ? "\uE74F" : a.Level < 0.34 ? "\uE993" : a.Level < 0.67 ? "\uE994" : "\uE995";
    /// <summary>Where the user is looking (App.PopupOn). The island shows these instead if it is there, too, and has room; over a full-screen app it never is.</summary>
    private static (Native.MonitorInfo? At, IslandState? Island) Where(bool sound) { if (Application.Current is not App app) return default; var at = app.PopupOn(sound); return (at, app.IslandOn == at.Handle ? app.Island : null); }
    public static void Level(string glyph, double value, bool sound = false) { var (at, island) = Where(sound); if (island?.Level(glyph, value) == true) return; var o = Open(glyph, $"{Math.Round(value * 100)}%", 1400, null, at); o._track.Visibility = Visibility.Visible; o._fill.Width = 190 * Math.Clamp(value, 0, 1); }
    public static void Message(string glyph, string text, Action? click, bool warn = false, int ms = 4500) { var (at, island) = Where(false); if (island?.Message(glyph, text, click, warn, ms) == true) return; var o = Open(glyph, text, ms, click, at); o._track.Visibility = Visibility.Collapsed; o._text.Margin = new Thickness(12, 0, 0, 0); }

    /// <summary>A reminder. It waits at the top of the screen until it is clicked; another one is added below it.</summary>
    public static void Stay(string glyph, string text) { if (_note != null || Where(false).Island?.Stay(glyph, text) != true) StayBelow(glyph, text); }
    public static void StayBelow(string glyph, string text)
    {
        var o = _note; if (o != null) { o._text.Text += "\n" + text; return; }
        var at = Where(false).At; o = _note = new Osd(); o._icon.Text = glyph; o._track.Visibility = Visibility.Collapsed; o._text.Text = text; o._text.MaxWidth = 420; o._text.TextWrapping = TextWrapping.Wrap; o._text.Margin = new Thickness(12, 0, 16, 0); ((StackPanel)o._text.Parent).Children.Add(Ui.Glyph("\uE711", 10));
        o.Closed += (_, _) => { if (_note == o) _note = null; }; o.SizeChanged += (_, _) => { if ((Native.Monitors().Find(x => x.Handle == at?.Handle) ?? Native.Monitors().Find(x => x.Primary)) is { } m) Native.SetWindowPos(Ui.Handle(o), Native.HWND_TOPMOST, m.Bounds.Left + (int)(m.Bounds.Width - o.ActualWidth * m.Scale) / 2, m.Bounds.Top + (int)(48 * m.Scale), 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE); }; o.Show();
    }

    private static Osd Open(string glyph, string text, int ms, Action? click, Native.MonitorInfo? at)
    {
        var m = at ?? Native.Monitors().Find(x => x.Primary); if (_now != null && _now._screen != m?.Handle) _now.Close(); // on another screen, with another scale, a new one is simpler
        var o = _now ??= new Osd(); o._screen = m?.Handle ?? IntPtr.Zero; o._icon.Text = glyph; o._text.Text = text; o._text.Margin = default; o._click = click; o._timer.Stop(); o._timer.Interval = TimeSpan.FromMilliseconds(ms); o._timer.Start();
        if (!o.IsVisible) { o.Opacity = 0; Move(true); o.Show(); } // unseen until it stands in its place, and on the right screen from the start, because of its scale
        o.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { Move(false); o.Opacity = 1; });
        return o;
        void Move(bool first)
        {
            var h = first ? Ui.Handle(o) : Ui.Live(o); if (m == null || h == IntPtr.Zero) return;
            Native.SetWindowPos(h, Native.HWND_TOPMOST, m.Bounds.Left + (int)(m.Bounds.Width - o.ActualWidth * m.Scale) / 2, m.Bounds.Bottom - (int)(190 * m.Scale), 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE);
        }
    }

    /// <summary>Hides Windows' own volume pop-up so there aren't two. Recognised by class and its small size.</summary>
    public static void HideNative(IntPtr h)
    {
        if (Native.Class(h) != "XamlExplorerHostIslandWindow" || !Native.GetWindowRect(h, out var r)) return;
        var m = Native.Monitors().Find(x => x.Handle == Native.MonitorFromWindow(h, 2)); if (m == null) return;
        if (r.Width < 420 * m.Scale && r.Height < 140 * m.Scale && r.Height > 0) Native.ShowWindowAsync(h, 0);
    }
}

/// <summary>Bluetooth devices and their battery level, asked from Windows only when the list is opened. Charge.cs waits for the same values to change.</summary>
internal static class Bluetooth
{
    internal const string Devices = "System.Devices.DeviceInstanceId:~<\"BTH\"", Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2", Connected = "{83DA6326-97A6-4088-9453-A1923F573B29} 15", Container = "System.Devices.ContainerId";
    internal static readonly string[] Asked = { Battery, Connected, Container };
    /// <summary>The computer itself: Windows counts its own Bluetooth adapter as a connected device.</summary>
    internal static bool Here(string container) => container.Trim('{', '}').Equals("00000000-0000-0000-ffff-ffffffffffff", StringComparison.OrdinalIgnoreCase);
    public static async Task<List<Device>> ReadAsync()
    {
        var result = new Dictionary<string, (string Name, bool On, int? Battery)>();
        try
        {
            foreach (var d in await DeviceInformation.FindAllAsync(Devices, Asked, DeviceInformationKind.Device))
            {
                string key = d.Properties.GetValueOrDefault(Container)?.ToString() ?? d.Id; int? b = d.Properties.GetValueOrDefault(Battery) is byte v ? v : null; bool on = d.Properties.GetValueOrDefault(Connected) is true;
                bool device = d.Id.Contains("DEV_", StringComparison.OrdinalIgnoreCase); // the headset itself rather than one of its services
                result[key] = result.TryGetValue(key, out var o) ? (device ? d.Name : o.Name, o.On || on, o.Battery ?? b) : (d.Name, on, b);
            }
        }
        catch (Exception e) when (Player.Odd(e)) { }
        return result.Where(x => x.Value.On && !Here(x.Key) && x.Value.Name.Length > 0).Select(x => new Device(x.Key, x.Value.Name, x.Value.Battery)).ToList();
    }
}

/// <summary>Windows power modes, switched when the charger is plugged in or out.</summary>
internal static class PowerMode
{
    public static readonly (string Key, string Name)[] Modes = { ("", "Don't change"), ("961cc777-2547-4f9d-8174-7d86181b8a7a", "Best power efficiency"), ("00000000-0000-0000-0000-000000000000", "Balanced"), ("ded574b5-45a0-4f42-8737-46345c09c238", "Best performance") };
    private static bool? _plugged; private static bool _chosen;
    /// <summary>For a scene: it holds until the charger comes or goes.</summary>
    public static void Choose(Guid mode) { _chosen = true; if (Current() != mode) Native.PowerSetActiveOverlayScheme(mode); }
    public static void Apply(Settings s, bool force)
    {
        bool plugged = Power.Read().Charging; if (plugged == _plugged && (!force || _chosen)) return; _plugged = plugged; _chosen = false;
        if (Guid.TryParse(plugged ? s.PowerPlugged : s.PowerBattery, out var g) && (!(Current() is { } now) || now != g)) Native.PowerSetActiveOverlayScheme(g);
    }
    public static Guid? Current() => Native.PowerGetEffectiveOverlayScheme(out var g) == 0 ? g : null;
}

internal static class Disks
{
    public static IEnumerable<System.IO.DriveInfo> Removable() => System.IO.DriveInfo.GetDrives().Where(d => d.DriveType == System.IO.DriveType.Removable);

    /// <summary>Runs Explorer's own "Eject" command, which refuses if files are in use. False if it failed. On another thread: what was copied last may still have to be written.</summary>
    public static async Task<bool> Eject(string root)
    {
        try
        {
            await Shell.Aside(() => {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; object? Call(object o, string n, params object[] a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);
            if (Call(shell, "NameSpace", 17) is { } pc && Call(pc, "ParseName", root) is { } item) Call(item, "InvokeVerb", "Eject"); }); return true;
        }
        catch (Exception e) when (e is COMException or TargetInvocationException) { return false; }
    }
}

/// <summary>A tiny usage graph for the top bar.</summary>
internal sealed class Graph : FrameworkElement
{
    private readonly double[] _v = new double[24]; private readonly string _name;
    private static readonly DependencyProperty Ink = DependencyProperty.Register("Ink", typeof(Brush), typeof(Graph), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender)); // redrawn at once when the theme changes
    public Graph(string name) { _name = name; SetResourceReference(Ink, "Text"); Width = 46; Height = 16; Margin = new Thickness(5, 0, 5, 0); VerticalAlignment = VerticalAlignment.Center; }
    public void Add(double v) { Array.Copy(_v, 1, _v, 0, _v.Length - 1); _v[^1] = Math.Clamp(v, 0, 1); ToolTip = $"{_name} {v * 100:0}%"; InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        var ink = (Brush)GetValue(Ink); double k = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (int i = 0; i < _name.Length; i++) { var t = new FormattedText(_name[i].ToString(), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 5.6, ink, k); dc.DrawText(t, new Point(3 - t.Width / 2, i * 5.3 - 0.6)); }
        var box = new Rect(9.5, 0.5, 36, 15); dc.DrawRectangle(Brushes.Transparent, new Pen(ink, 1), box); var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(new Point(11, 14), true, true); for (int i = 0; i < _v.Length; i++) c.LineTo(new Point(11 + i * 33.0 / (_v.Length - 1), 14 - _v[i] * 12), false, false); c.LineTo(new Point(44, 14), false, false); }
        g.Freeze(); dc.DrawGeometry(ink, null, g);
    }
}
