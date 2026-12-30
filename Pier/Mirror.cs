using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Pier;

/// <summary>
/// The picture of the camera, for a look at oneself before a call. The camera runs only while this exists: until the user closes it, for three minutes at most, and not while the PC is locked or asleep.
/// Each picture replaces the one before it in memory; nothing is recorded, saved or sent, and the microphone is left alone. A few times a second one of them is looked at for a QR code or barcode (Codes.cs).
/// </summary>
internal sealed class Mirror : IDisposable
{
    private readonly int _wide, _high, _gap = Power.Read() is { HasBattery: true, Charging: false } ? 60 : 30; /* milliseconds between two pictures */ private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher; private readonly Action _changed, _end; private readonly Action<string> _found; private volatile bool _reads; private Codes? _codes; private byte[] _grey = Array.Empty<byte>(); private int _reading; private long _looked; private readonly DispatcherTimer _most = new() { Interval = TimeSpan.FromMinutes(3) };
    private MediaCapture? _capture; private MediaFrameReader? _reader; private volatile bool _closed; private int _busy, _turn; private long _last; private byte[] _pixels = Array.Empty<byte>();
    public WriteableBitmap? Picture { get; private set; }
    /// <summary>Why there is no picture. Empty while it is on its way.</summary>
    public string Problem { get; private set; } = ""; public bool Denied { get; private set; }
    public int Cameras { get; private set; }

    /// <param name="changed">A first picture, another size, or a problem. Further pictures need no word: they are drawn into the same one.</param>
    /// <param name="found">Gets the text of each code that comes into the picture, while it <see cref="Reads"/>.</param>
    public Mirror(Action changed, Action end, string camera, double scale, bool reads, Action<string> found)
    {
        _found = found; _reads = reads; _wide = (int)(320 * Math.Clamp(scale, reads ? 2 : 1, 2)); _high = _wide * 9 / 16; // as many pixels as are shown, and enough to read a code
        _changed = changed; _end = end; _most.Tick += (_, _) => _end(); _most.Start(); SystemEvents.SessionSwitch += OnSession; SystemEvents.PowerModeChanged += OnPower; Start(camera);
    }
    private void OnSession(object s, SessionSwitchEventArgs e) { if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) _ui.BeginInvoke(() => { if (!_closed) _end(); }); }
    private void OnPower(object s, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Suspend) _ui.BeginInvoke(() => { if (!_closed) _end(); }); }

    /// <summary>The camera with this ID, or the first one. Another program may be using it at the same time.</summary>
    private async void Start(string wanted)
    {
        int turn = ++_turn; MediaCapture? c = null; MediaFrameReader? r = null; bool Gone() => _closed || turn != _turn;
        try
        {
            var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture); if (Gone()) return; Cameras = all.Count; if (all.Count == 0) { Fail("No camera was found"); return; }
            var camera = all.FirstOrDefault(d => d.Id == wanted) ?? all[0]; c = new MediaCapture();
            await c.InitializeAsync(new MediaCaptureInitializationSettings { VideoDeviceId = camera.Id, StreamingCaptureMode = StreamingCaptureMode.Video, SharingMode = MediaCaptureSharingMode.SharedReadOnly, MemoryPreference = MediaCaptureMemoryPreference.Cpu }); if (Gone()) return;
            var from = c.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color).OrderBy(s => s.Info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1).FirstOrDefault(); if (from == null) { Fail("The camera couldn't be opened"); return; }
            var f = from.CurrentFormat?.VideoFormat; double shape = f is { Width: > 0, Height: > 0 } ? f.Width / (double)f.Height : 16 / 9.0; uint w = (uint)(Math.Max(_wide, _high * shape) / 2) * 2, h = (uint)(w / shape / 2) * 2;
            r = await c.CreateFrameReaderAsync(from, MediaEncodingSubtypes.Bgra8, new BitmapSize { Width = w, Height = h }); if (Gone()) return; r.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime; r.FrameArrived += OnFrame; c.Failed += (_, _) => _ui.BeginInvoke(() => { if (!Gone()) Fail("The camera couldn't be opened"); });
            var said = await r.StartAsync(); if (Gone()) return; if (said != MediaFrameReaderStartStatus.Success) { Fail("The camera couldn't be opened"); return; }
            _capture = c; _reader = r; c = null; r = null;
        }
        catch (UnauthorizedAccessException) { if (!Gone()) { Denied = true; Fail("Windows doesn't let Pier use the camera"); } }
        catch (Exception e) when (Player.Odd(e) || e is TimeoutException) { if (!Gone()) Fail("The camera couldn't be opened"); }
        finally { if (r != null || c != null) Stop(c, r); }
    }
    private void Fail(string why) { Problem = why; Picture = null; _most.Stop(); _changed(); }

    private void OnFrame(MediaFrameReader r, MediaFrameArrivedEventArgs e)
    {
        if (_closed) return; long now = Environment.TickCount64; if (now - Volatile.Read(ref _last) < _gap || Interlocked.Exchange(ref _busy, 1) != 0) { try { r.TryAcquireLatestFrame()?.Dispose(); } catch (Exception x) when (Player.Odd(x)) { } return; } // no more than 30 a second, half of that on battery, and never two at once
        Volatile.Write(ref _last, now); bool sent = false;
        try
        {
            using var frame = r.TryAcquireLatestFrame(); using var bmp = frame?.VideoMediaFrame?.SoftwareBitmap; if (bmp == null || bmp.BitmapPixelFormat != BitmapPixelFormat.Bgra8) return;
            int w = bmp.PixelWidth, h = bmp.PixelHeight; if (_pixels.Length != w * h * 4) _pixels = new byte[w * h * 4]; bmp.CopyToBuffer(_pixels.AsBuffer()); Read(w, h, now); sent = true;
            _ui.BeginInvoke(DispatcherPriority.Render, () => { try { if (!_closed) Draw(w, h); } finally { Volatile.Write(ref _busy, 0); } });
        }
        catch (Exception x) when (Player.Odd(x)) { }
        finally { if (!sent) Volatile.Write(ref _busy, 0); }
    }
    /// <summary>Looks for a code, on a thread of its own and never twice at once: the picture goes on meanwhile.</summary>
    private void Read(int w, int h, long now)
    {
        if (!_reads || now - _looked < _gap * 8 || Interlocked.Exchange(ref _reading, 1) != 0) return; _looked = now; if (_grey.Length != w * h) _grey = new byte[w * h];
        for (int i = 0, p = 0; i < _grey.Length; i++, p += 4) _grey[i] = (byte)((_pixels[p] * 29 + _pixels[p + 1] * 150 + _pixels[p + 2] * 77) >> 8);
        Task.Run(() => { try { if (_closed) return; string? text = (_codes ??= new Codes()).Look(_grey, w, h, now); if (text != null) _ui.BeginInvoke(() => { if (!_closed && _reads) _found(text); }); } finally { Volatile.Write(ref _reading, 0); } });
    }
    /// <summary>The user may turn it off and on while the mirror is open.</summary>
    public bool Reads { set => _reads = value; }
    /// <summary>It couldn't be copied: the next look brings it again.</summary>
    public void Again(string text) => _codes?.Forget(text);
    private void Draw(int w, int h)
    {
        bool fresh = Picture == null || Picture.PixelWidth != w || Picture.PixelHeight != h; if (fresh) Picture = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null); Picture!.WritePixels(new Int32Rect(0, 0, w, h), _pixels, w * 4, 0); if (fresh) { Problem = ""; _changed(); }
    }
    private static async void Stop(MediaCapture? c, MediaFrameReader? r)
    {
        try { if (r != null) { await r.StopAsync(); r.Dispose(); } } catch (Exception e) when (Player.Odd(e)) { } finally { try { c?.Dispose(); } catch (Exception e) when (Player.Odd(e)) { } }
    }
    public void Dispose() { if (_closed) return; _closed = true; _most.Stop(); SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower; if (_reader != null) _reader.FrameArrived -= OnFrame; Stop(_capture, _reader); _capture = null; _reader = null; Picture = null; }

    /// <summary>The camera after this one, or an empty string.</summary>
    public static async Task<string> After(string now) { try { var all = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture); if (all.Count == 0) return ""; int at = all.ToList().FindIndex(d => d.Id == now); return all[(Math.Max(at, 0) + 1) % all.Count].Id; } catch (Exception e) when (Player.Odd(e)) { return ""; } }
}

internal sealed partial class IslandState
{
    public Mirror? Mirror { get; private set; } private bool _posed;
    /// <summary>For pictures of the views only: no camera is opened.</summary>
    internal bool Posed => _posed; internal void DemoMirror(bool on, string? read = null) { _posed = on; Scanned = read != null ? new Scan(read, true) : null; Tell(); }
    /// <summary>The last code that the open mirror read.</summary>
    public Scan? Scanned { get; private set; }
    /// <summary>The key: opens or closes it.</summary>
    public void Reflect() { if (Mirror != null) EndMirror(); else BeginMirror(); }
    private void BeginMirror() { if (!_app.HasIsland) { Osd.Message("\uE722", L.T("The mirror needs the island, which can't be shown now"), null); return; } EndPrompt(); _brief.Stop(); Now = null; Mirror = new Mirror(Tell, EndMirror, _app.Settings.MirrorCamera, _app.IslandScale, _app.Settings.MirrorCodes, Read); Held(); }
    private async void Read(string text) { var m = Mirror; bool done = await _app.Copy(text); if (m == null || Mirror != m) return; if (!done) m.Again(text); Scanned = new Scan(text, done); Tell(); }
    public void EndMirror() { if (Mirror == null) return; Mirror.Dispose(); Mirror = null; Scanned = null; Held(); }
    public async void NextCamera() { string next = await Pier.Mirror.After(_app.Settings.MirrorCamera); if (Mirror == null || next.Length == 0) return; _app.Settings.MirrorCamera = next; _app.Settings.Save(); EndMirror(); BeginMirror(); }
}

internal sealed partial class IslandWindow
{
    private View Mirroring()
    {
        const double W = 320; var word = Line(13, W - 40); word.TextWrapping = TextWrapping.Wrap; word.TextAlignment = TextAlignment.Center; word.HorizontalAlignment = HorizontalAlignment.Center; var pic = new Border { Width = W, Height = 180, CornerRadius = Looks.R(14), Background = Grey, Child = word }; AutomationProperties.SetName(pic, L.T("Camera mirror")); object? had = null; Scan? told = null;
        var allow = Ui.Button(Ui.Label("Camera access, in Windows' settings", 12), () => { _state.EndMirror(); Shell.Open("ms-settings:privacy-webcam"); }, new Thickness(10, 6, 10, 6), 13); var other = Do("\uE89E", 13, "Next camera", _state.NextCamera); other.ToolTip = L.T("Next camera"); var shut = Do("\uE711", 12, "Close", _state.EndMirror); shut.ToolTip = L.T("Close");
        var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0), Children = { allow, other, shut } };
        // what a code said, below the picture. A frame lights up around the picture at that moment, because one looks there
        var ring = new Border { Width = W, Height = 180, CornerRadius = pic.CornerRadius, BorderThickness = new Thickness(3), BorderBrush = Green, Opacity = 0, IsHitTestVisible = false }; var tick = Ui.Glyph("\uE73E", 14); tick.VerticalAlignment = VerticalAlignment.Center; tick.Margin = new Thickness(4, 0, 11, 0);
        var said = Line(13, W - 40); said.FontWeight = FontWeights.SemiBold; said.TextWrapping = TextWrapping.Wrap; said.MaxHeight = 36; said.HorizontalAlignment = HorizontalAlignment.Left; var rest = Line(11, W - 40, "SubText"); rest.HorizontalAlignment = HorizontalAlignment.Left; var note = Line(11, W - 40, "SubText"); note.HorizontalAlignment = HorizontalAlignment.Left; note.Margin = new Thickness(0, 1, 0, 0);
        var open = Ui.Button(Ui.Label("Open", 12), () => { if (_state.Scanned is { } s && Link(s) != null) { _state.EndMirror(); Shell.Open(s.Text); } }, new Thickness(11, 6, 11, 6), 13); Full(open, true, (TextBlock)open.Child); open.VerticalAlignment = VerticalAlignment.Center;
        var result = new DockPanel { Width = W, Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed }; DockPanel.SetDock(tick, Dock.Left); DockPanel.SetDock(open, Dock.Right); result.Children.Add(tick); result.Children.Add(open); result.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { said, rest, note } });
        static Uri? Link(Scan s) => new Clip { Text = s.Text }.IsLink && Uri.TryCreate(s.Text, UriKind.Absolute, out var u) ? u : null;
        void Tell()
        {
            if (ReferenceEquals(_state.Scanned, told) || told is { Copied: false } && _state.Scanned == told) return; /* the same one again is copied again, and says so; only one that can't be copied doesn't flash each time */ told = _state.Scanned; result.Visibility = told != null ? Visibility.Visible : Visibility.Collapsed; if (told is not { } s) return; var u = Link(s); bool plain = !_app.Settings.OfferText; double wide = u != null ? W - 110 : W - 34; said.MaxWidth = rest.MaxWidth = note.MaxWidth = wide;
            Set(said, plain ? L.T(u != null ? "Link" : "Text") : u != null ? u.IdnHost /* the real one, whatever it looks like */ : Signals.Plain(s.Text)); Set(rest, u != null ? Signals.Plain(s.Text) : ""); rest.Visibility = u != null && !plain ? Visibility.Visible : Visibility.Collapsed; Set(note, L.T(s.Copied ? "Copied. Paste it with Ctrl+V." : "Another program is using the clipboard. Try again."));
            Set(tick, s.Copied ? "\uE73E" : "\uE783"); tick.Foreground = s.Copied ? Green : Orange; ring.BorderBrush = tick.Foreground; open.Visibility = u != null ? Visibility.Visible : Visibility.Collapsed; AutomationProperties.SetName(open, L.T("Open") + (u != null ? ": " + u.IdnHost : ""));
            if (!_state.Posed) ring.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromSeconds(1.4)).Paced());
        }
        return new View { Root = new StackPanel { Margin = new Thickness(14, 12, 14, 7), Children = { new Grid { Children = { pic, ring } }, result, keys } }, Fill = () =>
        {
            Tell();
            if (_state.Posed) { pic.Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x7F, 0xA6), Color.FromRgb(0xD9, 0xA0, 0x7C), 60); allow.Visibility = Visibility.Collapsed; return; }
            if (_state.Mirror is not { } m) return; Set(word, m.Picture != null ? "" : L.T(m.Problem.Length > 0 ? m.Problem : "Opening the camera…")); allow.Visibility = m.Denied ? Visibility.Visible : Visibility.Collapsed; other.Visibility = m.Cameras > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (m.Picture == had) return; had = m.Picture; if (m.Picture is { } p) pic.Background = new ImageBrush(p) { Stretch = Stretch.UniformToFill, RelativeTransform = new ScaleTransform(-1, 1, 0.5, 0.5) }; else pic.Background = Grey; // the way round one knows from a mirror
        } };
    }
}
