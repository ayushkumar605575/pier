using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Enumeration;

namespace Pier;

/// <summary>
/// Which apps are using the microphone, camera or location right now. Windows keeps this list for its own privacy page;
/// Pier waits for it to change and reads it. Nothing is recorded.
/// </summary>
internal sealed class InUse : IDisposable
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    public static readonly (string Key, string Glyph, string Name)[] Kinds = { ("microphone", "\uE720", "Microphone"), ("webcam", "\uE722", "Camera"), ("location", "\uE81D", "Location") };
    private readonly List<(RegistryKey Key, AutoResetEvent Signal, RegisteredWaitHandle Wait)> _watch = new(); private readonly Action _changed; private bool _closed;

    public InUse(Action<Action> post, Action changed)
    {
        _changed = changed;
        foreach (var kind in Kinds)
        {
            var key = Registry.CurrentUser.OpenSubKey(Store + kind.Key); if (key == null) continue;
            var signal = new AutoResetEvent(false); Arm(key, signal);
            _watch.Add((key, signal, ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => post(() => { if (_closed) return; Arm(key, signal); _changed(); }), null, -1, false)));
        }
    }
    private static void Arm(RegistryKey k, AutoResetEvent e) => Native.RegNotifyChangeKeyValue(k.Handle.DangerousGetHandle(), true, 0x10000005, e.SafeWaitHandle.DangerousGetHandle(), true);

    /// <summary>Names of the apps using one device now.</summary>
    public static List<string> Read(string kind)
    {
        var names = new List<string>();
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Store + kind); if (root == null) return names;
            void Look(RegistryKey parent, bool desktop)
            {
                foreach (var n in parent.GetSubKeyNames())
                {
                    if (n == "NonPackaged") { using var inner = parent.OpenSubKey(n); if (inner != null) Look(inner, true); continue; }
                    using var k = parent.OpenSubKey(n);
                    if (k?.GetValue("LastUsedTimeStart") is long a && a > 0 && k.GetValue("LastUsedTimeStop") is long b && b == 0)
                        names.Add(desktop ? Path.GetFileNameWithoutExtension(n.Replace('#', '\\')) : Catalog.Apps.FirstOrDefault(x => x.Id.StartsWith(n + "!", StringComparison.OrdinalIgnoreCase))?.Name ?? n.Split('_')[0]);
                }
            }
            Look(root, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return names.Distinct().ToList();
    }
    public void Dispose() { _closed = true; foreach (var (k, s, w) in _watch) { w.Unregister(null); k.Dispose(); s.Dispose(); } _watch.Clear(); }
}

/// <summary>Says when a paired Bluetooth device connects or leaves. Windows raises the events; Pier never scans.</summary>
internal sealed class BluetoothNotice : IDisposable
{
    private readonly List<DeviceWatcher> _watch = new(); private readonly Dictionary<string, string> _names = new(); internal int Ready; private bool _closed;
    public BluetoothNotice(Dispatcher ui)
    {
        foreach (var protocol in new[] { "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}" }) // classic, low energy
            try
            {
                var w = DeviceInformation.CreateWatcher($"System.Devices.Aep.ProtocolId:=\"{protocol}\" AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True AND System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True", null, DeviceInformationKind.AssociationEndpoint); bool listed = false;
                w.Added += (_, d) => { bool tell = listed; ui.BeginInvoke(() => { if (_closed) return; _names[d.Id] = d.Name; if (tell && d.Name.Length > 0) Osd.Message("\uE702", L.T("{0} connected", d.Name), null); }); };
                w.Removed += (_, d) => ui.BeginInvoke(() => { if (!_closed && _names.Remove(d.Id, out var n) && n.Length > 0) Osd.Message("\uE702", L.T("{0} disconnected", n), null); });
                w.Updated += (_, _) => { };
                w.EnumerationCompleted += (_, _) => { listed = true; Interlocked.Increment(ref Ready); };
                w.Start(); _watch.Add(w);
            }
            catch (Exception e) when (e is COMException or ArgumentException or UnauthorizedAccessException) { }
    }
    public void Dispose() { _closed = true; foreach (var w in _watch) if (w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop(); _watch.Clear(); }
}

/// <summary>Newest items of a folder, fanning out from its dock icon.</summary>
internal sealed class FanWindow : Window
{
    private bool _closing;
    public FanWindow(AppEntry folder, List<FileSystemInfo> files, int x, int y, Native.MonitorInfo mon)
    {
        Title = "Pier Fan"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        double k = mon.Scale; const double Step = 58, Wide = 420, Foot = 330; int n = Math.Clamp((int)((y - mon.Bounds.Top) / k / Step) - 2, 1, 10); var shown = files.Take(n).ToList(); double high = (shown.Count + 1) * Step + 20;
        var canvas = new Canvas(); Content = canvas;
        void Add(int i, string text, FrameworkElement pic, Action open)
        {
            var label = new Border { Child = Ui.Label(text, 12.5), Padding = new Thickness(9, 3, 9, 4), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 10, 0), MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center }.Themed(Border.BackgroundProperty, "Panel");
            pic.Width = pic.Height = 46; var row = new DockPanel { Width = 310, Background = Brushes.Transparent, LastChildFill = false, Cursor = Cursors.Hand }; DockPanel.SetDock(pic, Dock.Right); DockPanel.SetDock(label, Dock.Right); row.Children.Add(pic); row.Children.Add(label);
            System.Windows.Automation.AutomationProperties.SetName(row, text); row.MouseLeftButtonUp += (_, e) => { e.Handled = true; Finish(); open(); };
            double bend = i * i * 0.85, end = high - (i + 1) * Step; var move = new TranslateTransform(); row.RenderTransform = new TransformGroup { Children = { new RotateTransform(i * 0.9, 287, 23), move } };
            Canvas.SetLeft(row, Foot - 287 - 23 + bend); Canvas.SetTop(row, end); canvas.Children.Add(row);
            var time = TimeSpan.FromMilliseconds(150 + i * 22); var ease = new BackEase { Amplitude = 0.25, EasingMode = EasingMode.EaseOut };
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(high - end, 0, time) { EasingFunction = ease }); move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-bend, 0, time) { EasingFunction = ease }); row.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
        }
        for (int i = 0; i < shown.Count; i++) { var f = shown[i]; var im = new Image(); Load(im, f.FullName, (int)(46 * k)); Add(i, f.Name, im, () => Shell.Open(f.FullName)); }
        Add(shown.Count, L.T(files.Count == 0 ? "This folder is empty or can't be read." : "Open in Explorer"), new Border { CornerRadius = new CornerRadius(23), Child = new TextBlock { Text = "\uE838", FontFamily = Ui.Glyphs, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Themed(TextBlock.ForegroundProperty, "Text") }.Themed(Border.BackgroundProperty, "Panel"), () => Shell.Open(folder.ShellPath));
        var h = Ui.Handle(this); Native.MakeOverlay(h, false); Native.SetWindowPos(h, Native.HWND_TOPMOST, x - (int)(Foot * k), y - (int)(high * k), (int)(Wide * k), (int)(high * k), 0);
        Loaded += (_, _) => Activate(); Deactivated += (_, _) => Finish(); KeyDown += (_, e) => { if (e.Key == Key.Escape) Finish(); }; MouseLeftButtonUp += (_, _) => Finish();
    }
    private static async void Load(Image im, string path, int px) => im.Source = await Icons.GetAsync(path, "", px);
    private void Finish() { if (!_closing) Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }
}

/// <summary>Adds a command, file or web link to the dock. A link opens in the user's own browser.</summary>
internal sealed class CommandWindow : Window
{
    public CommandWindow(App app)
    {
        Title = L.T("Command or link"); Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen; SetResourceReference(BackgroundProperty, "Panel");
        TextBox Box() => new() { Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 12) }; TextBox name = Box(), target = Box(), args = Box();
        var ok = new Button { Content = L.T("Add"), IsDefault = true, Padding = new Thickness(16, 3, 16, 3), HorizontalAlignment = HorizontalAlignment.Left };
        ok.Click += (_, _) =>
        {
            string t = target.Text.Trim().Trim('"'); if (t.Length == 0) { target.Focus(); return; }
            string id = "cmd:" + Guid.NewGuid().ToString("N")[..8]; app.Settings.Commands[id] = new DockCommand { Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : t, Target = t, Args = args.Text.Trim() }; app.TogglePin(id); Close();
        };
        Content = new StackPanel { Margin = new Thickness(20), Children = { Ui.Label("Name"), name, Ui.Label("Program, file or link"), target, Ui.Label("Options (not needed for links)"), args, ok } };
    }
}

/// <summary>Live pictures of minimized windows, drawn by Windows over their places in the dock.</summary>
internal sealed class DockShots : IDisposable
{
    private readonly HwndSource _layer; private readonly Native.MonitorInfo _mon; private readonly Dictionary<IntPtr, IntPtr> _thumbs = new(); private bool _on = true;
    public DockShots(IntPtr dock, Native.MonitorInfo mon) { _mon = mon; _layer = Layer.Create(mon, "Pier Shots"); Native.SetWindowLongPtrW(_layer.Handle, -8, dock); Native.ShowWindow(_layer.Handle, 8); }
    internal int Count => _thumbs.Count;
    public void Keep(IEnumerable<IntPtr> windows)
    {
        var want = windows.ToHashSet(); foreach (var h in _thumbs.Keys.Where(h => !want.Contains(h)).ToList()) { Native.DwmUnregisterThumbnail(_thumbs[h]); _thumbs.Remove(h); }
        foreach (var h in want) if (!_thumbs.ContainsKey(h) && Native.DwmRegisterThumbnail(_layer.Handle, h, out var t) == 0) _thumbs[h] = t;
    }
    public void Draw(IntPtr window, double x, double y, double size) { if (_thumbs.TryGetValue(window, out var t)) PreviewWindow.Fit(t, x - _mon.Bounds.Left, y - _mon.Bounds.Top, size, size); }
    public void Show(bool on) { if (on == _on) return; _on = on; Native.ShowWindow(_layer.Handle, on ? 8 : 0); }
    public void Dispose() { foreach (var t in _thumbs.Values) Native.DwmUnregisterThumbnail(t); _thumbs.Clear(); _layer.Dispose(); }
}
