using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Pier;

/// <summary>
/// A file, large, by the space bar: pictures, texts, PDF pages and what is in a folder; for anything else the picture that Windows has of it. Nothing is started, and files that are only online stay there.
/// The window never takes the keyboard: whoever opened it, such as Launchpad, keeps it and says what to show next.
/// </summary>
internal sealed class Peek : Window
{
    private static Peek? _now; private Action? _ended; private int _turn; private readonly Native.MonitorInfo _mon; private readonly int _top; private readonly IntPtr _hwnd; private readonly Grid _body = new(); private readonly TextBlock _name = Ui.Label("", 14), _about = Ui.Label("", 12, "SubText"); private bool _closed;
    public static bool IsOpen => _now != null;
    /// <summary>Which file it shows, or null.</summary>
    public static string? Path { get; private set; }
    /// <param name="top">Nothing of it may be above this, in pixels of the screen. 0: anywhere.</param>
    /// <param name="ended">Called once it is closed, however that came about.</param>
    public static void Show(string path, Native.MonitorInfo mon, int top = 0, Action? ended = null) { if (_now == null || _now._mon.Handle != mon.Handle || _now._top != top) { if (_now?._ended == ended && _now != null) _now._ended = null; /* it goes on in another window, so its owner keeps the keys */ Shut(); _now = new Peek(mon, top); } Path = path; _now._ended = ended; _now.Fill(path); }
    /// <summary>True if there was one to close.</summary>
    public static bool Shut() { if (_now is not { } p) return false; _now = null; Path = null; p.Close(); return true; }

    private Peek(Native.MonitorInfo mon, int top)
    {
        _mon = mon; _top = top; Title = "Pier Preview"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true; SetResourceReference(BackgroundProperty, "Panel"); _name.FontWeight = FontWeights.SemiBold;
        var shut = Ui.Button(Ui.Glyph("\uE711", 11), () => Shut(), new Thickness(9, 8, 9, 8), 7); AutomationProperties.SetName(shut, L.T("Close")); var head = new DockPanel { Margin = new Thickness(16, 9, 8, 9) }; DockPanel.SetDock(shut, Dock.Right); DockPanel.SetDock(_about, Dock.Right); _about.Margin = new Thickness(14, 0, 8, 0); head.Children.Add(shut); head.Children.Add(_about); head.Children.Add(_name);
        var all = new DockPanel(); DockPanel.SetDock(head, Dock.Top); all.Children.Add(head); all.Children.Add(_body); Content = all; _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd); int round = 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4);
        Closed += (_, _) => { _closed = true; _turn++; _pdf?.Dispose(); _pdf = null; if (_now == this) { _now = null; Path = null; } _ended?.Invoke(); };
    }
    /// <summary>Room for the file itself, in units.</summary>
    private Size Most { get { double k = _mon.Scale; int from = Math.Max(_mon.Work.Top, _top); return new(_mon.Work.Width / k * 0.66, Math.Max(160, Math.Min(_mon.Work.Height * 0.8, _mon.Work.Bottom - from - 16 * k) / k - Head)); } }
    private const double Head = 48;
    private void Place(double wide, double high)
    {
        double k = _mon.Scale; var most = Most; int w = (int)(Math.Clamp(wide, 360, most.Width) * k), h = (int)((Math.Clamp(high, 120, most.Height) + Head) * k), from = Math.Max(_mon.Work.Top, _top), y = Math.Max(from, _mon.Work.Top + (_mon.Work.Height - h) / 2);
        Ui.Put(_hwnd, _mon.Work.Left + (_mon.Work.Width - w) / 2, Math.Min(y, Math.Max(from, _mon.Work.Bottom - h)), w, h); if (!IsVisible) Show();
    }

    private async void Fill(string path)
    {
        int turn = ++_turn; _pdf?.Dispose(); _pdf = null; string name = System.IO.Path.GetFileName(path.TrimEnd('\\')); _name.Text = name.Length > 0 ? name : path; AutomationProperties.SetName(this, _name.Text); _about.Text = ""; var most = Most; double k = _mon.Scale;
        var got = await Task.Run(() => Read(path, (int)(most.Width * k), (int)(most.Height * k))); if (turn != _turn || _closed) return; _about.Text = got.About; _body.Children.Clear();
        if (got.Picture is { } pic) { Picture(pic, got.Wide, got.High, most); return; }
        if (got.Text != null) { Words(got); return; }
        if (got.Pdf) { if (await Pages(path, turn, most) || turn != _turn || _closed) return; }
        if (got.Inside is { } inside) { Folder(inside); return; }
        var img = got.Gone || got.Online ? null : await Icons.ThumbAsync(path, (int)(Math.Min(most.Height, 560) * k)); if (turn != _turn || _closed) return; if (img is BitmapSource b && b.PixelWidth > 64) { _body.Children.Clear(); Picture(b, b.PixelWidth / k, b.PixelHeight / k, most); return; } // Windows' own picture: a cover, a moment of a film
        var icon = got.Gone ? null : await Icons.GetAsync(path, "", (int)(128 * k)); if (turn != _turn || _closed) return; _body.Children.Clear(); string say = got.Gone ? "This file can't be read" : got.Online ? "This file is only online, so it isn't opened here" : "";
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) }; if (icon != null) middle.Children.Add(new Image { Source = icon, Width = 128, Height = 128 }); if (say.Length > 0) { var t = Ui.Label(say, 12.5, "SubText"); t.Margin = new Thickness(0, icon != null ? 10 : 0, 0, 0); middle.Children.Add(t); } _body.Children.Add(middle); Place(420, icon == null ? 120 : 200);
    }
    private void Picture(ImageSource pic, double wide, double high, Size most)
    {
        double by = Math.Min(1, Math.Min(most.Width / wide, most.Height / high)); var im = new Image { Source = pic, Width = wide * by, Height = high * by, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); _body.Children.Add(im); Place(wide * by, high * by);
    }
    private static ScrollViewer Rolls(UIElement of) => new() { Content = of, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private void Words(Got g)
    {
        var t = new TextBlock { Text = g.Text, FontSize = 13, LineHeight = 19, TextWrapping = TextWrapping.Wrap, FontFamily = g.Plain ? new FontFamily("Segoe UI") : new FontFamily("Cascadia Mono, Consolas"), Margin = new Thickness(18, 4, 18, 18) }.Themed(TextBlock.ForegroundProperty, "Text"); var all = new StackPanel { Children = { t } };
        if (g.Cut) { var more = Ui.Label("Only the beginning is shown here", 12, "SubText"); more.Margin = new Thickness(18, 0, 18, 16); all.Children.Add(more); } _body.Children.Add(Rolls(all)); t.Measure(new Size(760 - 36, double.PositiveInfinity)); Place(760, t.DesiredSize.Height + (g.Cut ? 40 : 8));
    }
    private void Folder(List<(string Name, bool Folder)> all)
    {
        var rows = new StackPanel { Margin = new Thickness(16, 2, 16, 14) }; foreach (var (n, folder) in all) { var icon = Ui.Glyph(folder ? "\uE8B7" : "\uE7C3", 14); icon.Width = 26; var t = Ui.Label("", 13); t.Text = n; rows.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Height = 25, Children = { icon, t } }); }
        if (all.Count == 0) rows.Children.Add(Ui.Label("This folder is empty or can't be read.", 13, "SubText")); _body.Children.Add(Rolls(rows)); Place(520, all.Count * 25 + 30);
    }
    private PdfPages? _pdf;
    /// <summary>The pages of a PDF. Further ones follow when the end of the last is near.</summary>
    private async Task<bool> Pages(string file, int turn, Size most)
    {
        var pdf = _pdf = new PdfPages(file); int next = 0; bool drawing = false; double wide; var pages = new StackPanel { Margin = new Thickness(0, 0, 0, 10) }; var view = Rolls(pages); bool Gone() => turn != _turn || _closed;
        var (count, w0, h0) = await Task.Run(pdf.Open); if (Gone()) return true; if (count == 0 || w0 <= 0 || h0 <= 0) { pdf.Dispose(); return false; } // damaged, or with a password
        wide = Math.Min(most.Width, Math.Max(480, most.Height * 0.95 * w0 / h0)); await More(1); if (Gone()) return true; if (pages.Children.Count == 0) { pdf.Dispose(); return false; } // the first page is all in sight
        _about.Text += "  ·  " + (count == 1 ? L.T("1 page") : L.T("{0} pages", count)); _body.Children.Add(view); Place(wide, (wide - 28) * h0 / w0 + 12); view.ScrollChanged += async (_, _) => { if (view.VerticalOffset + view.ViewportHeight * 2 > view.ExtentHeight) await More(2); }; return true;
        async Task More(int many)
        {
            if (drawing) return; drawing = true;
            for (int end = Math.Min(Math.Min(count, 60), next + many); next < end && !Gone(); next++)
            {
                int n = next; double w = wide - 28; var got = await Task.Run(() => pdf.Page(n, (int)(w * _mon.Scale))); if (Gone()) return; if (got is not { } p) { next = count; break; }
                pages.Children.Add(new Border { Child = new Image { Source = p.Picture, Width = w, Height = w * p.High / p.Wide }, Background = Brushes.White, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Center });
            }
            drawing = false;
        }
    }

    // ---- reading, on another thread ------------------------------------------------------------------------

    internal sealed class Got { public string About = ""; public ImageSource? Picture; public double Wide, High; public string? Text; public bool Plain, Cut, Online, Gone, Pdf; public List<(string, bool)>? Inside; }
    private const int TextMost = 60000;
    internal static Got Read(string path, int wide, int high)
    {
        var g = new Got(); try
        {
            var at = File.GetAttributes(path);
            if ((at & FileAttributes.Directory) != 0)
            {
                var all = new DirectoryInfo(path).EnumerateFileSystemInfos().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Take(1000).ToList(); g.About = all.Count == 1000 ? L.T("More than {0} items", 999) : all.Count == 1 ? L.T("1 item") : L.T("{0} items", all.Count);
                g.Inside = all.OrderByDescending(f => f is DirectoryInfo).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(200).Select(f => (f.Name, f is DirectoryInfo)).ToList(); return g;
            }
            var i = new FileInfo(path); g.About = $"{(i.Length < 1000 ? $"{i.Length} B" : Downloads.Text(i.Length))}  ·  {i.LastWriteTime:d}"; g.Online = (at & (FileAttributes.Offline | (FileAttributes)0x440000 /* fetched when opened or read */)) != 0; if (g.Online || i.Length == 0) return g;
            string kind = i.Extension.ToLowerInvariant(); if (kind == ".pdf") { g.Pdf = true; return g; }
            if (kind is ".png" or ".jpg" or ".jpeg" or ".jfif" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".ico" or ".webp" or ".heic" or ".avif") { if (i.Length < 300 << 20) Photo(g, Open, wide, high); return g; }
            using var s = Open(); var b = new byte[TextMost]; int n = s.ReadAtLeast(b, b.Length, false); if (Words(b.AsSpan(0, n), n < i.Length) is { } text) { g.Text = text; g.Cut = n < i.Length; g.Plain = kind is ".txt" or ".md" or ".srt"; }
        }
        catch (Exception e) when (Board.Odd(e) || e is System.Security.SecurityException) { g.Gone = !File.Exists(path) && !Directory.Exists(path) || e is UnauthorizedAccessException; } return g;
        FileStream Open() => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
    private static void Photo(Got g, Func<Stream> open, int wide, int high)
    {
        int w, h, turn = 1; using (var s = open()) { var f = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames.MaxBy(x => x.PixelWidth)!; w = f.PixelWidth; h = f.PixelHeight; try { if (f.Metadata is BitmapMetadata m && m.GetQuery("/app1/ifd/{ushort=274}") is ushort o) turn = o; } catch (Exception e) when (Board.Odd(e)) { } } // how the camera was held
        if (w <= 0 || h <= 0) return; bool side = turn is 5 or 6 or 7 or 8; double by = Math.Min(1, Math.Min(wide / (double)(side ? h : w), high / (double)(side ? w : h))); using var again = open(); var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; if (by < 1) b.DecodePixelWidth = Math.Max(1, (int)(w * by)); b.StreamSource = again; b.Rotation = turn switch { 3 or 4 => Rotation.Rotate180, 5 or 6 => Rotation.Rotate90, 7 or 8 => Rotation.Rotate270, _ => Rotation.Rotate0 }; b.EndInit(); b.Freeze();
        g.Picture = b; g.Wide = side ? h : w; g.High = side ? w : h; g.About = $"{g.Wide:0} × {g.High:0}  ·  {g.About}";
    }
    /// <summary>Null if these bytes aren't a text.</summary>
    internal static string? Words(ReadOnlySpan<byte> b, bool cut)
    {
        Encoding? e = b.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? Encoding.UTF8 : b.StartsWith(new byte[] { 0xFF, 0xFE }) ? Encoding.Unicode : b.StartsWith(new byte[] { 0xFE, 0xFF }) ? Encoding.BigEndianUnicode : null; string s;
        if (e != null) s = e.GetString(b).TrimStart('\uFEFF');
        else
        {
            if (b.IndexOf((byte)0) >= 0) return null; int odd = 0; foreach (byte x in b) if (x < 32 && x is not (9 or 10 or 12 or 13 or 27)) odd++; if (odd > b.Length / 200) return null;
            int end = b.Length; if (cut) while (end > 0 && end > b.Length - 4 && (b[end - 1] & 0xC0) == 0x80) end--; if (cut && end > 0 && b[end - 1] >= 0xC0) end--; // not in the middle of a letter
            try { s = new UTF8Encoding(false, true).GetString(b[..end]); } catch (DecoderFallbackException) { s = Encoding.Latin1.GetString(b); }
        }
        var lines = s.Split('\n').Take(1500).Select(l => l.Length > 2000 ? l[..2000] + "…" : l); return string.Join('\n', lines).TrimEnd();
    }
}

/// <summary>
/// Draws the pages of a PDF in a process of its own, "Pier.exe --pages FILE", which ends as soon as the preview closes. What Windows draws PDFs with loads the graphics driver: that takes about 80 MB for good,
/// and one driver crashes when the program ends. A damaged file, or one made to attack its reader, can't reach Pier this way either. The two talk through the standard input and output.
/// </summary>
internal sealed class PdfPages : IDisposable
{
    private const int Most = 64 << 20; private Process? _p; private readonly string _file; private readonly object _gate = new(); private bool _closed;
    public PdfPages(string file) => _file = file;
    private static bool Odd(Exception e) => e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException || Board.Odd(e);

    /// <summary>How many pages it has, and the size of the first. Zero if it can't be read. This and Page wait, so never on the interface thread.</summary>
    public (int Count, double Wide, double High) Open()
    {
        try
        {
            lock (_gate) { if (_closed) return default; var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }; start.ArgumentList.Add(Command); start.ArgumentList.Add(_file); _p = Process.Start(start); }
            if (_p == null) return default; var r = new BinaryReader(_p.StandardOutput.BaseStream); return (Math.Clamp(r.ReadInt32(), 0, 100000), r.ReadDouble(), r.ReadDouble());
        }
        catch (Exception e) when (Odd(e)) { return default; }
    }
    public (ImageSource Picture, double Wide, double High)? Page(int n, int pixels)
    {
        try
        {
            var p = _p; if (p == null) return null; var w = new BinaryWriter(p.StandardInput.BaseStream); w.Write(n); w.Write(pixels); w.Flush(); var r = new BinaryReader(p.StandardOutput.BaseStream); double wide = r.ReadDouble(), high = r.ReadDouble(); int many = r.ReadInt32(); if (many is <= 0 or > Most || wide <= 0 || high <= 0) return null;
            var all = r.ReadBytes(many); if (all.Length != many) return null; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(all); b.EndInit(); b.Freeze(); return (b, wide, high);
        }
        catch (Exception e) when (Odd(e)) { return null; }
    }
    public void Dispose() { lock (_gate) { if (_closed) return; _closed = true; try { _p?.Kill(); } catch (Exception e) when (Odd(e)) { } _p?.Dispose(); } }

    public const string Command = "--pages";
    /// <summary>The other side: what the second process does. It ends when Pier closes its end, or ends itself, so none can stay behind.</summary>
    public static void Serve(string file)
    {
        var from = new BinaryReader(Console.OpenStandardInput()); var to = new BinaryWriter(Console.OpenStandardOutput());
        try { Task.Run(Work).Wait(); } catch (AggregateException) { } Process.GetCurrentProcess().Kill(); // not in the ordinary way, in which the driver would crash
        async Task Work()
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); var doc = await PdfDocument.LoadFromStreamAsync(s.AsRandomAccessStream()); using (var first = doc.GetPage(0)) { to.Write((int)doc.PageCount); to.Write(first.Size.Width); to.Write(first.Size.Height); to.Flush(); }
            while (true)
            {
                int n = from.ReadInt32(), pixels = Math.Clamp(from.ReadInt32(), 16, 4000); using var page = doc.GetPage((uint)n); using var pic = new InMemoryRandomAccessStream(); await page.RenderToStreamAsync(pic, new PdfPageRenderOptions { DestinationWidth = (uint)pixels });
                var all = new byte[pic.Size]; pic.Seek(0); pic.AsStreamForRead().ReadExactly(all); to.Write(page.Size.Width); to.Write(page.Size.Height); to.Write(all.Length); to.Write(all); to.Flush();
            }
        }
    }
}
