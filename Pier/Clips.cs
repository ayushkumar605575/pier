using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pier;

/// <summary>Something that was copied: a text, some files (only where they are), or a picture as PNG.</summary>
public sealed class Clip
{
    public string? Text { get; set; } public List<string>? Files { get; set; } public byte[]? Picture { get; set; }
    public string App { get; set; } = ""; public DateTime At { get; set; } public bool Pinned { get; set; }
    /// <summary>A short name the user gave it, or empty.</summary>
    public string Name { get; set; } = "";
    internal bool Same(Clip o) => Text != null ? Text == o.Text : Files != null ? o.Files != null && Files.SequenceEqual(o.Files, StringComparer.OrdinalIgnoreCase) : o.Picture != null && Picture.AsSpan().SequenceEqual(o.Picture);
    /// <summary>The mirror read it and had an "Open" button for a link, so nothing asks about that again.</summary>
    internal bool Read;
    /// <summary>Files that were cut, not copied: dragging them out moves them.</summary>
    internal bool Cut;
    /// <summary>A new screenshot, which nobody copied (Shots.cs).</summary>
    internal bool Shot;
    internal bool IsLink => Text is { Length: < 2000 } t && !t.Any(char.IsWhiteSpace) && Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
    internal bool Holds(string s) => Name.Contains(s, StringComparison.CurrentCultureIgnoreCase) || (Text != null ? Text.Contains(s, StringComparison.CurrentCultureIgnoreCase) : Files?.Any(f => f.Contains(s, StringComparison.CurrentCultureIgnoreCase)) == true);
}

/// <summary>Windows' clipboard. Nothing else in Pier may touch it.</summary>
internal static class Board
{
    private const int MostText = 500_000, MostPng = 12 << 20, MostRaw = 80 << 20; private const uint UnicodeText = 13, Dib = 8, Drop = 15;
    [DllImport("user32", ExactSpelling = true)] public static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern bool RemoveClipboardFormatListener(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32", ExactSpelling = true)] public static extern IntPtr GetClipboardOwner();
    [DllImport("user32", ExactSpelling = true)] private static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32", ExactSpelling = true)] private static extern bool CloseClipboard();
    [DllImport("user32", ExactSpelling = true)] private static extern bool EmptyClipboard();
    [DllImport("user32", ExactSpelling = true)] private static extern bool IsClipboardFormatAvailable(uint f);
    [DllImport("user32", ExactSpelling = true)] private static extern IntPtr GetClipboardData(uint f);
    [DllImport("user32", ExactSpelling = true)] private static extern IntPtr SetClipboardData(uint f, IntPtr m);
    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(IntPtr drop, uint i, [Out] char[]? name, uint n);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr GlobalAlloc(uint flags, nuint n);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr GlobalFree(IntPtr m);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr GlobalReAlloc(IntPtr m, nuint n, uint flags);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr GlobalLock(IntPtr m);
    [DllImport("kernel32", ExactSpelling = true)] private static extern bool GlobalUnlock(IntPtr m);
    [DllImport("kernel32", ExactSpelling = true)] private static extern nuint GlobalSize(IntPtr m);
    private static readonly uint Png = RegisterClipboardFormatW("PNG"), Effect = RegisterClipboardFormatW("Preferred DropEffect"), Allowed = RegisterClipboardFormatW("CanIncludeInClipboardHistory"), Cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");
    private static readonly uint[] Secret = { RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), RegisterClipboardFormatW("Clipboard Viewer Ignore") };

    /// <summary>Another program may have it open for a moment.</summary>
    private static bool Open(IntPtr h, int tries) { for (int i = 0; i < tries; i++) { if (OpenClipboard(h)) return true; Thread.Sleep(25); } return false; }
    private static byte[]? Bytes(uint f, int most)
    {
        var m = GetClipboardData(f); if (m == IntPtr.Zero) return null; long n = (long)GlobalSize(m); if (n <= 0 || n > most) return null; var p = GlobalLock(m); if (p == IntPtr.Zero) return null;
        try { var b = new byte[n]; Marshal.Copy(p, b, 0, (int)n); return b; } finally { GlobalUnlock(m); if (n > Large) GlobalReAlloc(m, 16, 2); }
    }
    /// <summary>Windows gives each program that reads or writes a copy of its own and keeps it there until the next copy: 20 MB for a picture of the whole screen. A large one is made small once it isn't needed; the clipboard itself keeps everything.</summary>
    private const long Large = 1 << 20;

    /// <summary>What is on the clipboard now. Null if it is empty, too large, of another kind, or marked as secret, as password managers do. It can take long when the other program has to prepare it first, so never on the interface's thread.</summary>
    /// <param name="peek">For a picture it is enough to know that there is one: the clip then holds an empty one.</param>
    /// <param name="peek">Only whether there is a picture.</param>
    /// <param name="texts">Without it a text isn't even read.</param>
    public static Clip? Read(bool pictures, bool peek = false, bool texts = true)
    {
        byte[]? png = null, raw = null;
        if (!Open(IntPtr.Zero, 8)) return null;
        try
        {
            if (Secret.Any(IsClipboardFormatAvailable) || IsClipboardFormatAvailable(Allowed) && Bytes(Allowed, 64) is not { Length: >= 4 } or [0, 0, 0, 0, ..]) return null;
            if (IsClipboardFormatAvailable(Drop))
            {
                var d = GetClipboardData(Drop); if (d == IntPtr.Zero) return null; uint n = DragQueryFileW(d, 0xFFFFFFFF, null, 0); if (n is 0 or > 500) return null; var files = new List<string>();
                for (uint i = 0; i < n; i++) { var name = new char[DragQueryFileW(d, i, null, 0) + 1]; DragQueryFileW(d, i, name, (uint)name.Length); files.Add(new string(name, 0, name.Length - 1)); }
                return new Clip { Files = files, Cut = IsClipboardFormatAvailable(Effect) && Bytes(Effect, 64) is [var how, ..] && (how & 3) == 2 /* to move, not to copy */ };
            }
            if (IsClipboardFormatAvailable(UnicodeText))
            {
                if (!texts) return null;
                if (Bytes(UnicodeText, MostText * 2) is not { } b) return null; string s = Encoding.Unicode.GetString(b); int end = s.IndexOf('\0'); if (end >= 0) s = s[..end]; return string.IsNullOrWhiteSpace(s) ? null : new Clip { Text = s };
            }
            if (peek && (IsClipboardFormatAvailable(Png) || IsClipboardFormatAvailable(Dib))) return new Clip { Picture = Array.Empty<byte>() };
            if (!pictures) return null;
            if (IsClipboardFormatAvailable(Png)) png = Bytes(Png, MostPng); if (png is not [0x89, 0x50, 0x4E, 0x47, ..]) { png = null; if (IsClipboardFormatAvailable(Dib)) raw = Bytes(Dib, MostRaw); }
        }
        finally { CloseClipboard(); }
        png ??= raw != null ? Pack(raw) : null; return png is { Length: <= MostPng } ? new Clip { Picture = png } : null; // packed only after the clipboard is free again
    }
    /// <summary>These files were cut and have just been moved. As Explorer does after Ctrl+V, the clipboard is emptied if they are still on it, because they can't be pasted any more.</summary>
    public static void Moved(Clip c)
    {
        uint n = GetClipboardSequenceNumber(); if (Read(false, true, false) is not { Cut: true } now || !c.Same(now) || !Open(IntPtr.Zero, 8)) return; try { if (GetClipboardSequenceNumber() == n /* nothing new meanwhile */) EmptyClipboard(); } finally { CloseClipboard(); }
    }
    /// <summary>A picture as Windows hands it over, made small.</summary>
    private static byte[]? Pack(byte[] d)
    {
        if (d.Length < 40) return null; int head = BitConverter.ToInt32(d, 0), w = BitConverter.ToInt32(d, 4), h = BitConverter.ToInt32(d, 8), bits = BitConverter.ToInt16(d, 14), pack = BitConverter.ToInt32(d, 16);
        if (head < 40 || head > d.Length || w is <= 0 or > 32000 || h == 0 || Math.Abs((long)h) > 32000 || bits is not (24 or 32) || pack is not (0 or 3)) return null; int from = head + (pack == 3 && head == 40 ? 12 : 0), stride = (w * bits / 8 + 3) / 4 * 4, high = Math.Abs(h);
        if (from + (long)stride * high > d.Length) return null; if (h > 0) for (int a = 0, b = high - 1; a < b; a++, b--) { var x = d.AsSpan(from + a * stride, stride); var y = d.AsSpan(from + b * stride, stride); Swap(x, y); } // it is stored from bottom to top
        var pin = GCHandle.Alloc(d, GCHandleType.Pinned);
        try { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, high, 96, 96, bits == 24 ? PixelFormats.Bgr24 : PixelFormats.Bgr32, null, pin.AddrOfPinnedObject() + from, stride * high, stride))); using var s = new MemoryStream(); enc.Save(s); return s.ToArray(); }
        catch (Exception e) when (Odd(e)) { return null; }
        finally { pin.Free(); }
        static void Swap(Span<byte> a, Span<byte> b) { Span<byte> t = stackalloc byte[4096]; for (int i = 0; i < a.Length; i += t.Length) { int n = Math.Min(t.Length, a.Length - i); a.Slice(i, n).CopyTo(t); b.Slice(i, n).CopyTo(a[i..]); t[..n].CopyTo(b[i..]); } }
    }
    internal static bool Odd(Exception e) => e is NotSupportedException or ArgumentException or InvalidOperationException or IOException or FormatException or COMException or OverflowException or UnauthorizedAccessException;

    /// <summary>An entry in the shapes that other programs ask for.</summary>
    public static List<(uint Format, byte[] Data)> Shapes(Clip c)
    {
        if (c.Text != null) return new() { (UnicodeText, Encoding.Unicode.GetBytes(c.Text + "\0")) };
        if (c.Files != null)
        {
            var names = Encoding.Unicode.GetBytes(string.Join("\0", c.Files) + "\0\0"); var d = new byte[20 + names.Length]; d[0] = 20; d[16] = 1; names.CopyTo(d, 20); return new() { (Drop, d), (Effect, new byte[] { 1, 0, 0, 0 }) }; // to copy, never to move
        }
        var all = new List<(uint, byte[])> { (Png, c.Picture!) };
        try
        {
            var p = new FormatConvertedBitmap(BitmapFrame.Create(new MemoryStream(c.Picture!), BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgr32, null, 0); int stride = p.PixelWidth * 4; var d = new byte[40 + stride * p.PixelHeight];
            foreach (var (at, v) in new[] { (0, 40), (4, p.PixelWidth), (8, -p.PixelHeight), (12, 1 | 32 << 16), (20, stride * p.PixelHeight) }) BitConverter.TryWriteBytes(d.AsSpan(at), v);
            p.CopyPixels(d, stride, 40); for (int a = 0, b = p.PixelHeight - 1; a < b; a++, b--) { var t = d.AsSpan(40 + a * stride, stride).ToArray(); d.AsSpan(40 + b * stride, stride).CopyTo(d.AsSpan(40 + a * stride)); t.CopyTo(d, 40 + b * stride); } BitConverter.TryWriteBytes(d.AsSpan(8), p.PixelHeight); // from bottom to top: some programs know nothing else
            all.Add((Dib, d));
        }
        catch (Exception e) when (Odd(e)) { }
        return all;
    }
    /// <param name="secret">Marked as password managers do: no clipboard history keeps it, neither Pier's nor Windows' own.</param>
    public static bool Write(IntPtr owner, List<(uint Format, byte[] Data)> shapes, bool secret = false)
    {
        if (secret) shapes = shapes.Append((Secret[0], new byte[4])).Append((Allowed, new byte[4])).ToList(); if (!Open(owner, 8)) return false; bool any = false; var large = new List<IntPtr>();
        try
        {
            EmptyClipboard();
            foreach (var (f, d) in shapes.Append((Cloud, new byte[4]))) // the last one asks Windows not to send it to the user's other devices, should that be on
            {
                var m = GlobalAlloc(2, (nuint)d.Length); if (m == IntPtr.Zero) continue; var p = GlobalLock(m); if (p == IntPtr.Zero) { GlobalFree(m); continue; }
                Marshal.Copy(d, 0, p, d.Length); GlobalUnlock(m); if (SetClipboardData(f, m) == IntPtr.Zero) GlobalFree(m); else { any |= f != Cloud; if (d.Length > Large) large.Add(m); } // from then on it is Windows'
            }
        }
        finally { CloseClipboard(); }
        foreach (var m in large) GlobalReAlloc(m, 16, 2); return any;
    }
}

/// <summary>Files that only this Windows user can read, on this PC (Windows' data protection).</summary>
internal static class Sealed
{
    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int N; public IntPtr P; }
    [DllImport("crypt32", ExactSpelling = true, SetLastError = true)] private static extern bool CryptProtectData(ref Blob from, IntPtr name, IntPtr extra, IntPtr none, IntPtr ask, uint flags, out Blob to);
    [DllImport("crypt32", ExactSpelling = true, SetLastError = true)] private static extern bool CryptUnprotectData(ref Blob from, IntPtr name, IntPtr extra, IntPtr none, IntPtr ask, uint flags, out Blob to);
    [DllImport("kernel32", ExactSpelling = true)] private static extern IntPtr LocalFree(IntPtr m);
    public static byte[]? Close(byte[] d) => Do(d, true); public static byte[]? Open(byte[] d) => Do(d, false);
    private static byte[]? Do(byte[] d, bool close)
    {
        var pin = GCHandle.Alloc(d, GCHandleType.Pinned);
        try
        {
            var from = new Blob { N = d.Length, P = pin.AddrOfPinnedObject() }; if (!(close ? CryptProtectData(ref from, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var to) : CryptUnprotectData(ref from, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out to))) return null;
            try { var b = new byte[to.N]; Marshal.Copy(to.P, b, 0, to.N); return b; } finally { LocalFree(to.P); }
        }
        finally { pin.Free(); }
    }
}

/// <summary>
/// The clipboard history. Only if the user turned it on. When only the island wants to know what was copied (Offers.cs), it holds nothing but the last copy. Windows tells Pier when something was copied, so nothing is asked repeatedly. It is kept in
/// memory; only with "Keep it after a restart" it is also written to clips.dat, encrypted for this Windows user. It is never sent anywhere.
/// </summary>
internal sealed class Clips : IDisposable
{
    private const long MostBytes = 24 << 20; private static readonly object _disk = new(); private static string FilePath => Path.Combine(Settings.Dir, "clips.dat");
    /// <summary>Password managers whose copies are left out even if they forget to mark them.</summary>
    private static readonly HashSet<string> Vaults = new(StringComparer.OrdinalIgnoreCase) { "KeePass", "KeePassXC", "1Password", "Bitwarden", "Dashlane", "LastPass", "Enpass", "ProtonPass", "Proton Pass", "NordPass", "RoboForm", "KeeperPasswordManager" };
    private readonly App _app; private readonly IntPtr _hwnd; private volatile uint _own; private bool _reading, _again, _closed, _dirty; private int _writing; private Task? _saving;
    private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) }, _save = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    /// <summary>The newest first.</summary>
    public List<Clip> Items { get; } = new();
    /// <summary>The whole history, not only the last copy.</summary>
    public bool Whole { get; }
    /// <summary>What Ctrl+V would paste now. Null if Pier doesn't know it or it is secret.</summary>
    public Clip? Current { get; private set; }
    private void Now(Clip? c) { Current = c; _app.Offers?.Copied(); if (Whole) _app.Island.Told(); /* the card that Ctrl+V would paste is marked */ }
    /// <summary>The island offers a copy only for a while. Without the history nothing of it is kept any longer.</summary>
    internal void Expire() { if (Whole) return; Items.Clear(); Current = null; }
    private bool Keeps => Whole && _app.Settings.ClipKeep;
    public event Action? Changed;

    public Clips(App app, IntPtr hwnd, bool whole)
    {
        _app = app; _hwnd = hwnd; Whole = whole; if (hwnd == IntPtr.Zero) return; // only for a picture of the window
        _soon.Tick += (_, _) => { _soon.Stop(); Read(); }; _save.Tick += (_, _) => { _save.Stop(); Save(false); }; if (Keeps) Load(); Board.AddClipboardFormatListener(hwnd); Apply();
    }
    /// <summary>The settings may have changed.</summary>
    public void Apply()
    {
        var s = _app.Settings; int had = Items.Count; Items.RemoveAll(c => Whole && c.Picture != null && !s.ClipPictures || s.ClipSkip.Contains(c.App)); Shelf.Leave(c => s.ClipSkip.Contains(c.App)); Fit(); if (Items.Count != had) Note();
        if (!Keeps) { _save.Stop(); Forget(); } else if (Items.Count > 0 && !File.Exists(FilePath)) Note();
    }
    /// <summary>Windows says that something was copied. Programs often do it in several steps, so it is read a moment later.</summary>
    public void Arrived() { if (Board.GetClipboardSequenceNumber() != _own) Now(null); _soon.Stop(); _soon.Start(); }

    private async void Read()
    {
        if (_reading) { _again = true; return; } if (Board.GetClipboardSequenceNumber() == _own) return; // put there by Pier
        Native.GetWindowThreadProcessId(Board.GetClipboardOwner(), out var pid); var active = _app.Tracker.ActiveApp; bool shelf = _app.Settings.Shelves, holds = Whole || Offers.Copies(_app.Settings) /* otherwise only the shelf wants to know */, pictures = shelf || _app.Settings.ClipPictures; _reading = true;
        var (clip, exe, id) = await Task.Run(() => { string? x = pid != 0 ? Native.ExePath(pid) : null; if (Vault(x) || Vault(active?.Exe)) return (null, x, null); var c = Board.Read(pictures, !Whole && !shelf, holds); if (c?.Picture != null) App.Tidy(); /* the raw picture may be 30 MB */ return (c, x, pid != 0 ? Native.PackagedId(pid) : null); });
        _reading = false; if (_closed) return; bool own = Board.GetClipboardSequenceNumber() == _own /* Pier copied something meanwhile */, old = _again || own; if (_again) { _again = false; _soon.Start(); } if (clip == null) { if (Shelf.Copied.Any(c => c.Cut)) Shelf.Prune(); /* Explorer empties the clipboard when it has moved what was cut */ return; }
        var from = exe != null ? Catalog.Match(id, exe) : null; var s = _app.Settings; if (from != null && s.ClipSkip.Contains(from.Id) || active != null && s.ClipSkip.Contains(active.Id)) return;
        if (s.ClipSecrets && Secrets.Looks(clip.Text))
        {
            uint at = Board.GetClipboardSequenceNumber(); if (Whole && !old && s.IslandClipNews) Osd.Message("\uE72E", L.T("Not kept: it looks like a password or a key. Click to keep it."), () => { if (_closed) return; clip.App = active?.Id ?? ""; clip.At = DateTime.Now; Add(clip); if (Board.GetClipboardSequenceNumber() == at) Now(clip); }); return; // it is on the clipboard as always
        }
        clip.App = (from != null && _app.Tracker.Windows.Any(w => w.App.Id == from.Id) ? from : active ?? from)?.Id ?? ""; clip.At = DateTime.Now; bool shelved = clip.Text == null && s.Shelves; if (shelved) Shelf.Put(clip); if (holds && !(Whole && clip.Picture != null && !s.ClipPictures)) { Add(clip); if (own && Current is { } c && Items.Remove(c)) { Items.Insert(0, c); Note(); } if (!old) Now(clip); } if (!old && (Whole || shelved)) _app.Island.Copied(clip, shelved); // Store apps copy through a helper of Windows
    }
    private static bool Vault(string? exe) => exe != null && Vaults.Contains(Path.GetFileNameWithoutExtension(exe));
    internal void Add(Clip c)
    {
        int at = Items.FindIndex(c.Same); if (at >= 0) { c.Pinned = Items[at].Pinned; c.Name = Items[at].Name; Items.RemoveAt(at); } Items.Insert(0, c); Fit(); Note();
    }
    /// <summary>Lets go of the oldest that aren't pinned.</summary>
    private void Fit()
    {
        int most = Whole ? (int)_app.Settings.ClipMost : 1, n = 0; long size = Items.Where(c => c.Pinned).Sum(Size); foreach (var c in Items.Where(c => !c.Pinned).ToList()) { long own = Size(c); if (n >= most || n > 0 && size + own > MostBytes) Items.Remove(c); else { n++; size += own; } }
        static long Size(Clip c) => (c.Picture?.LongLength ?? 0) + 2L * (c.Text?.Length ?? 0);
    }
    private void Note() { _dirty = true; if (Keeps && _hwnd != IntPtr.Zero) { _save.Stop(); _save.Start(); } Changed?.Invoke(); }

    /// <summary>A text that Pier itself puts on the clipboard (a code that the mirror read).</summary>
    public async Task<bool> Take(Clip c) { bool holds = Whole || Offers.Copies(_app.Settings); if (!await Put(c)) return false; if (holds && !_closed) Add(c); if (!_closed) _app.Island.Copied(); return true; }
    /// <summary>Puts an entry on the clipboard again.</summary>
    public async Task<bool> Put(Clip c)
    {
        bool done = await Task.Run(() => { bool ok = Board.Write(_hwnd, Board.Shapes(c)); if (ok) _own = Board.GetClipboardSequenceNumber(); if (c.Picture != null) App.Tidy(); return ok; }); if (_closed) return false; if (done && Items.Remove(c)) { Items.Insert(0, c); Note(); }
        if (done) { c.Cut = false; /* from now on it is a copy */ Now(c); } return done;
    }
    /// <summary>A new text made of entries. It becomes an entry too, so it can be had again.</summary>
    public async void Make(string text) { bool done = await Take(new Clip { Text = text, At = DateTime.Now }); if (!_closed) Say(done); }
    public async void Use(Clip c)
    {
        bool done = await Put(c); if (_closed) return; if (done && !_app.Island.Shelved(c)) _app.Island.Copied(); Say(done);
    }
    private static void Say(bool done)
    {
        Osd.Message(done ? "\uE8C8" : "\uE783", L.T(done ? "Copied. Paste it with Ctrl+V." : "Another program is using the clipboard. Try again."), null);
    }
    /// <summary>Presses Ctrl+V in the app that is in use, because the user clicked "Paste". The island never takes the keyboard, so the text cursor is still where it was.</summary>
    public async Task Paste(Clip c)
    {
        var h = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(h, out uint to); Native.GetWindowThreadProcessId(_app.Tracker.Foreground, out uint meant); if (to == 0 || to != meant) return;
        if (Current != c && !await Put(c)) { Osd.Message("\uE783", L.T("Another program is using the clipboard. Try again."), null); return; }
        if (Native.GetForegroundWindow() != h) return; if (!Native.Reachable(h)) { Osd.Message("\uE8C8", L.T("This app runs as administrator. Paste with Ctrl+V."), null); return; }
        Native.PressPaste();
    }
    /// <summary>An entry as text: that of a file is its place. Null for a picture.</summary>
    internal static string? Words(Clip c) => c.Text ?? (c.Files != null ? string.Join(Environment.NewLine, c.Files) : null);
    /// <summary>Several entries as one text, each on a line of its own.</summary>
    internal static string Join(IEnumerable<Clip> all) => string.Join(Environment.NewLine, all.Select(Words).OfType<string>().Select(t => t.TrimEnd('\r', '\n')));
    /// <summary>The menu that copies this text in another form.</summary>
    internal MenuItem As(string text, Action? first = null)
    {
        var m = new MenuItem { Header = L.T("Copy as") }; void Put(string name, Func<string> how) => m.Items.Add(Ui.Item(name, () => { string made = how(); first?.Invoke(); Make(made); }));
        Put("Plain text", () => text); Put("UPPER CASE", () => text.ToUpper()); Put("lower case", () => text.ToLower()); Put("One line", () => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))); return m;
    }
    public void Remove(Clip c) { if (Items.Remove(c)) { Shelf.Leave(c.Same); Drop(); Note(); Wipe(); } }
    public void Pin(Clip c) { c.Pinned = !c.Pinned; Note(); }
    /// <summary>Asks for its short name. A name is meant to last, so the entry is pinned with it; each name is there only once.</summary>
    public void AskName(Clip c) => new NameWindow("Name for this entry", "Name", c.Name, "Type it in Launchpad or in this list to find the entry. A named entry is also pinned. Leave it empty to remove the name.", n =>
    {
        if (_closed || !Items.Contains(c)) return true; if (n.Length > 0) { foreach (var x in Items) if (x.Name.Equals(n, StringComparison.CurrentCultureIgnoreCase)) x.Name = ""; c.Pinned = true; } c.Name = n; Note(); return true;
    }).Show();
    /// <summary>What was copied to the shelf has its own "Clear all"; only "Delete everything" takes it along.</summary>
    public void Clear(bool pinned) { if (pinned) Shelf.Forget(); if (Items.RemoveAll(c => pinned || !c.Pinned) > 0) { Drop(); Note(); Wipe(); } }
    /// <summary>What was deleted isn't offered any more, although Windows still has it.</summary>
    private void Drop() { if (Current is { } c && !Items.Contains(c) && !Shelf.Copied.Contains(c)) Now(null); }
    /// <summary>What was deleted leaves the disk at once.</summary>
    private void Wipe() { _save.Stop(); Save(false); }
    public void Skip(string app) { var l = _app.Settings.ClipSkip; if (app.Length > 0 && !l.Contains(app)) { l.Add(app); _app.Settings.Save(); } Apply(); Drop(); Wipe(); }

    // ---- after a restart -----------------------------------------------------------------------------------

    private void Load()
    {
        try { if (File.Exists(FilePath) && Sealed.Open(File.ReadAllBytes(FilePath)) is { } d) Items.AddRange((JsonSerializer.Deserialize<List<Clip>>(d) ?? new()).Where(c => c != null && (c.Text != null || c.Files is { Count: > 0 } || c.Picture != null))); foreach (var c in Items) { c.App = Catalog.Current(c.App ?? ""); c.Name ??= ""; } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    /// <summary>Pictures are only written if they are pinned: they would be written again with every copy.</summary>
    private void Save(bool now)
    {
        if (!_dirty || !Keeps) return; _dirty = false; var all = Items.Where(c => c.Picture == null || c.Pinned).Select(c => new Clip { Text = c.Text, Files = c.Files, Picture = c.Picture, App = c.App, At = c.At, Pinned = c.Pinned, Name = c.Name }).ToList(); int turn = Interlocked.Increment(ref _writing); string file = FilePath;
        void Do()
        {
            try { if (Sealed.Close(JsonSerializer.SerializeToUtf8Bytes(all)) is not { } d) return; lock (_disk) { if (turn != Volatile.Read(ref _writing)) return; Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file + ".tmp", d); File.Move(file + ".tmp", file, true); } }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (now) Do(); else _saving = Task.Run(Do);
    }
    private void Forget() { Interlocked.Increment(ref _writing); Delete(); }
    /// <summary>Nothing stays behind on the disk.</summary>
    public static void Delete() { lock (_disk) foreach (var f in new[] { FilePath, FilePath + ".tmp" }) try { if (File.Exists(f)) File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>Turned off: everything it kept is gone.</summary>
    public void End() { Items.Clear(); Forget(); _dirty = false; Dispose(); }
    public void Dispose() { if (_closed) return; _closed = true; _soon.Stop(); _save.Stop(); if (_hwnd == IntPtr.Zero) return; Board.RemoveClipboardFormatListener(_hwnd); _saving?.Wait(2000); Save(true); }

    /// <summary>Made-up entries for --snapshot.</summary>
    internal static Clips Demo(App app)
    {
        var c = new Clips(app, IntPtr.Zero, true); void Put(string? text, bool pin = false, params string[] files) => c.Items.Add(new Clip { Text = text, Files = files.Length > 0 ? files.ToList() : null, Pinned = pin, App = "Microsoft.Windows.Explorer", At = DateTime.Today.AddHours(9), Name = pin ? "regards" : "" });
        Put("Kind regards\nAnna", true); Put("Are you coming on Friday? We start at seven, and there will be cake for everybody who helped."); Put(null, false, @"C:\Users\Public\Documents\Report.docx", @"C:\Users\Public\Documents\Plan.xlsx"); Put("12 Harbour Street"); Put("#FF8A3D"); c.Items.Insert(2, new Clip { Picture = Sunset(), App = "Microsoft.Windows.Explorer", At = DateTime.Today.AddHours(9) }); return c;
        static byte[] Sunset()
        {
            var v = new DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(38, 52, 110), Color.FromRgb(255, 150, 90), 90), null, new Rect(0, 0, 320, 200)); dc.DrawEllipse(Brushes.Moccasin, null, new Point(210, 128), 30, 30); dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 30, 62)), null, new Rect(0, 150, 320, 50)); }
            var b = new RenderTargetBitmap(320, 200, 96, 96, PixelFormats.Pbgra32); b.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var m = new MemoryStream(); e.Save(m); return m.ToArray();
        }
    }
}

/// <summary>The list, opened by a key, a hot corner, the dock or Launchpad. It takes the keyboard while it is open and gives it back afterwards, so that Ctrl+V goes where the user was.</summary>
internal sealed class ClipWindow : Window
{
    private const double Wide = 440, High = 560; private const int Most = 60;
    private static ClipWindow? _now; private readonly App _app; private readonly Clips _clips; private readonly IntPtr _before; private readonly double _k; private bool _done, _ready;
    private readonly bool _soft = Looks.On; private readonly TextBox _find = new() { Width = double.NaN, FontSize = 14 }; private readonly StackPanel _list = new(); private readonly ScrollViewer _scroll; private readonly TextBlock _none, _help; private readonly List<(Border Row, Clip Clip)> _rows = new(); private int _at;
    private readonly List<Clip> _marked = new(); private readonly Dictionary<Clip, Border> _numbers = new(); private const string Help = "Enter copies, Shift+Down marks several, Delete removes, Ctrl+P pins, F2 names"; // in the order in which they were marked

    public static void Toggle(App app)
    {
        if (_now != null) { _now.Finish(true); return; } if (app.Clips is not { Whole: true } c) { Osd.Message("\uF0E3", L.T("Clipboard history is off. Click to turn it on."), () => { app.ShowSettings(); app.OpenSettings("Clipboard"); }); return; }
        var at = Native.MonitorFromWindow(Native.GetForegroundWindow(), 2); var mons = Native.Monitors(); new ClipWindow(app, c, mons.Find(m => m.Handle == at) ?? mons.First(m => m.Primary)).Start();
    }
    internal static ClipWindow Demo(App app) { var w = new ClipWindow(app, Clips.Demo(app), Native.Monitors().First(m => m.Primary)) { ShowActivated = false }; w.Show(); return w; }
    public static bool IsOpen => _now != null;
    public static void Shut() => _now?.Finish(false);

    private ClipWindow(App app, Clips clips, Native.MonitorInfo mon)
    {
        _app = app; _clips = clips; _k = mon.Scale; _before = Native.GetForegroundWindow(); Title = "Pier Clipboard"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; UseLayoutRounding = true; SetResourceReference(BackgroundProperty, "Panel"); AutomationProperties.SetName(this, L.T("Clipboard history"));
        var clear = Ui.Button(Ui.Glyph("\uE74D", 14), () => _clips.Clear(false), new Thickness(9, 7, 9, 7), 7); clear.ToolTip = L.T("Delete all except pinned"); clear.Margin = new Thickness(8, 0, 0, 0); AutomationProperties.SetName(clear, L.T("Delete all except pinned")); AutomationProperties.SetName(_find, L.T("Search"));
        var top = new DockPanel { Margin = new Thickness(14, 14, 14, 10) }; DockPanel.SetDock(clear, Dock.Right); top.Children.Add(clear); top.Children.Add(_find);
        var help = _help = Ui.Label(Help, 11.5, "SubText"); help.TextTrimming = TextTrimming.CharacterEllipsis; help.Margin = new Thickness(18, 7, 18, 11); _none = Ui.Label("", 13, "SubText"); _none.TextWrapping = TextWrapping.Wrap; _none.TextAlignment = TextAlignment.Center; _none.Margin = new Thickness(40, 60, 40, 0); _none.VerticalAlignment = VerticalAlignment.Top;
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(8, 0, 2, 0) }; var all = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(help, Dock.Bottom); all.Children.Add(top); all.Children.Add(help); all.Children.Add(new Grid { Children = { _scroll, _none } }); Content = all;
        if (_soft)
        {
            Content = null; AllowsTransparency = true; Background = Brushes.Transparent; top.Children.Clear(); clear.Margin = new Thickness(2, 0, 4, 0); clear.CornerRadius = new CornerRadius(15); _find.Style = (Style)FindResource("OnlyText"); // the pill around it is the field
            var glass = Ui.Glyph("\uE721", 14); glass.Margin = new Thickness(14, 0, 9, 0); glass.Themed(TextBlock.ForegroundProperty, "SubText"); var hint = Ui.Label("Search", 14, "SubText"); hint.IsHitTestVisible = false; hint.VerticalAlignment = VerticalAlignment.Center; _find.TextChanged += (_, _) => hint.Visibility = _find.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            DockPanel.SetDock(glass, Dock.Left); DockPanel.SetDock(clear, Dock.Right); clear.VerticalAlignment = VerticalAlignment.Center; var field = new Border { Height = 38, CornerRadius = new CornerRadius(19), Child = new DockPanel { Children = { glass, clear, new Grid { Children = { hint, _find } } } } }.Themed(Border.BackgroundProperty, "Hover"); top.Children.Add(field); help.TextAlignment = TextAlignment.Center; help.Margin = new Thickness(18, 8, 18, 14); _scroll.Padding = new Thickness(14, 0, 8, 0);
            var sheet = new Border { BorderThickness = new Thickness(1) }.Glassy().Themed(Border.CornerRadiusProperty, "R18").Themed(Border.BorderBrushProperty, "DockEdge"); Content = new Grid { Children = { sheet, all } };
        }
        var h = Ui.Handle(this); Native.MakeOverlay(h, false); int round = _soft ? 1 : 2; Native.DwmSetWindowAttribute(h, 33, ref round, 4); int w = (int)(Wide * _k), high = Math.Min((int)(High * _k), mon.Work.Height); Ui.Put(h, mon.Work.Left + (mon.Work.Width - w) / 2, mon.Work.Top + (mon.Work.Height - high) / 2, w, high);
        _find.TextChanged += (_, _) => { _rows.Clear(); _at = 0; Fill(); }; PreviewKeyDown += Press; Deactivated += (_, _) => { if (_ready) Finish(false); }; _clips.Changed += Fill; Fill();
    }
    private void Start() { _now = this; Show(); Native.TakeKeyboard(Ui.Handle(this)); Activate(); _find.Focus(); _ready = true; }
    private void Finish(bool back) { if (_done) return; _done = true; if (_now == this) _now = null; if (back && Native.IsWindow(_before)) Native.SetForegroundWindow(_before); /* while Pier still has the focus, and may hand it on */ Close(); }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); _done = true; if (_now == this) _now = null; }
    protected override void OnClosed(EventArgs e) { base.OnClosed(e); _clips.Changed -= Fill; _app.Trim(); }

    private void Press(object o, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control; var now = _at < _rows.Count ? _rows[_at].Clip : null; e.Handled = true;
        switch (e.Key)
        {
            case Key.Down or Key.Up when Keyboard.Modifiers == ModifierKeys.Shift && now != null: Mark(now, true); Pick(_at + (e.Key == Key.Down ? 1 : -1)); Mark(_rows[_at].Clip, true); break;
            case Key.Space when ctrl: if (now != null) Mark(now); break;
            case Key.Down: Pick(_at + 1); break; case Key.Up: Pick(_at - 1); break; case Key.PageDown: Pick(_at + 6); break; case Key.PageUp: Pick(_at - 6); break;
            case Key.Enter: if (_marked.Count > 0) Together(); else if (now != null) Choose(now); break; case Key.Escape: if (_marked.Count > 0) { _marked.Clear(); Number(); } else if (_find.Text.Length > 0) _find.Clear(); else Finish(true); break;
            case Key.P when ctrl: if (now != null) _clips.Pin(now); break;
            case Key.F2: if (now != null) { Finish(false); _clips.AskName(now); } break;
            case Key.Delete when _find.SelectionLength == 0 && _find.CaretIndex == _find.Text.Length: if (now != null) _clips.Remove(now); break;
            default: e.Handled = false; break;
        }
    }
    private void Choose(Clip c) { Finish(true); _clips.Use(c); }

    /// <summary>Marks an entry, or takes the mark away. All that are marked are copied as one text.</summary>
    private void Mark(Clip c, bool on = false)
    {
        if (_marked.Contains(c)) { if (!on) _marked.Remove(c); } else if (Clips.Words(c) != null) _marked.Add(c); else { _help.Text = L.T("Pictures can't be joined with other entries"); return; } Number();
    }
    private void Number()
    {
        foreach (var (c, n) in _numbers) { int i = _marked.IndexOf(c); n.Visibility = i < 0 ? Visibility.Collapsed : Visibility.Visible; ((TextBlock)n.Child).Text = (i + 1).ToString(); AutomationProperties.SetHelpText((Border)n.Tag, i < 0 ? "" : L.T("Marked: {0}", i + 1)); }
        _help.Text = _marked.Count == 0 ? L.T(Help) : L.T("{0} marked. Enter copies them as one text, Esc takes the marks away.", _marked.Count);
    }
    private void Together() { if (_marked.Count == 1) { Choose(_marked[0]); return; } string all = Clips.Join(_marked); Finish(true); _clips.Make(all); }
    /// <summary>In "Soft" each row has a ground of its own, and that of the chosen one is lit.</summary>
    private static void Light(Border row, bool on)
    {
        row.SetResourceReference(Border.BackgroundProperty, on ? "Soft" : "Hover"); if (on) row.SetResourceReference(Border.BorderBrushProperty, "Accent"); else row.BorderBrush = Brushes.Transparent;
        if (row.Tag is Border { Child: TextBlock sign } chip) { chip.SetResourceReference(Border.BackgroundProperty, on ? "Accent" : "Hover"); sign.SetResourceReference(TextBlock.ForegroundProperty, on ? "OnAccent" : "Accent"); }
    }
    private void Pick(int i)
    {
        if (_rows.Count == 0) return; if (_soft) { if (_at < _rows.Count) Light(_rows[_at].Row, false); _at = Math.Clamp(i, 0, _rows.Count - 1); Light(_rows[_at].Row, true); _rows[_at].Row.BringIntoView(); return; }
        if (_at < _rows.Count) _rows[_at].Row.BorderBrush = Brushes.Transparent; _at = Math.Clamp(i, 0, _rows.Count - 1); _rows[_at].Row.SetResourceReference(Border.BorderBrushProperty, "Accent"); _rows[_at].Row.BringIntoView();
    }

    private void Fill()
    {
        if (_done) return; string s = _find.Text.Trim(); var chosen = _at < _rows.Count ? _rows[_at].Clip : null; var fit = _clips.Items.Where(c => s.Length == 0 || c.Holds(s) || Wellbeing.NameOf(c.App).Contains(s, StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(c => s.Length > 0 && c.Name.Equals(s, StringComparison.CurrentCultureIgnoreCase)).ThenByDescending(c => c.Pinned).Take(Most).ToList();
        _rows.Clear(); _numbers.Clear(); _list.Children.Clear(); foreach (var c in fit) { var r = Row(c); _rows.Add((r, c)); _list.Children.Add(r); } _marked.RemoveAll(c => !_clips.Items.Contains(c)); if (_marked.Count > 0 || _help.Text != L.T(Help)) Number();
        _none.Text = fit.Count > 0 ? "" : L.T(s.Length > 0 ? "Nothing found" : "Copy something, and it appears here."); int same = _rows.FindIndex(r => r.Clip == chosen); Pick(same >= 0 ? same : _at);
    }
    private Border Row(Clip c)
    {
        FrameworkElement what; string name;
        if (c.Picture != null) { var im = new Image { MaxHeight = 84, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 4) }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); Thumb(im, c.Picture, (int)(84 * _k)); what = im; name = L.T("Picture"); }
        else
        {
            name = Called(c);
            var t = Ui.Label("", 13); t.Text = name; t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 36; t.LineHeight = 17.5; t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; what = t;
        }
        var about = Ui.Label("", 11.5, "SubText"); string app = c.App.Length > 0 ? Wellbeing.NameOf(c.App) : ""; about.Text = (app.Length > 0 ? app + "  ·  " : "") + c.At.ToString(c.At.Date == DateTime.Today ? "t" : "g"); about.Margin = new Thickness(0, 2, 0, 0);
        var icon = Ui.Glyph(c.Picture != null ? "\uE91B" : c.Files != null ? "\uE8B7" : c.IsLink ? "\uE71B" : "\uE8D2", 15); icon.Margin = new Thickness(2, 1, 12, 0); icon.VerticalAlignment = VerticalAlignment.Top; icon.Opacity = 0.7;
        var pin = Ui.Button(Ui.Glyph(c.Pinned ? "\uE841" : "\uE718", 13), () => _clips.Pin(c), new Thickness(7, 6, 7, 6), 7); pin.VerticalAlignment = VerticalAlignment.Top; pin.Opacity = c.Pinned ? 1 : 0.45; pin.ToolTip = L.T(c.Pinned ? "Unpin" : "Pin"); AutomationProperties.SetName(pin, L.T(c.Pinned ? "Unpin" : "Pin"));
        var named = Ui.Label("", 13); named.Text = c.Name; named.FontWeight = FontWeights.SemiBold; named.TextTrimming = TextTrimming.CharacterEllipsis; if (c.Name.Length == 0) named.Visibility = Visibility.Collapsed; else name = c.Name + ": " + name;
        FrameworkElement sign = icon; if (_soft) { icon.Margin = new Thickness(0); icon.Opacity = 1; icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; sign = new Border { Width = 34, Height = 34, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top, Child = icon }.Themed(Border.CornerRadiusProperty, "R6"); if (what is Image shot) shot.Loaded += (_, _) => shot.Clip = new RectangleGeometry(new Rect(shot.RenderSize), 9, 9); if (what is Image later) later.SizeChanged += (_, _) => later.Clip = new RectangleGeometry(new Rect(later.RenderSize), 9, 9); }
        var row = new DockPanel(); DockPanel.SetDock(sign, Dock.Left); DockPanel.SetDock(pin, Dock.Right); row.Children.Add(sign); row.Children.Add(pin);
        var digit = Ui.Label("", 11, "OnAccent"); digit.HorizontalAlignment = HorizontalAlignment.Center; digit.VerticalAlignment = VerticalAlignment.Center; var number = _numbers[c] = new Border { Child = digit, MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(6, 3, 3, 0), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed }.Themed(Border.BackgroundProperty, "Accent"); DockPanel.SetDock(number, Dock.Right); row.Children.Add(number); row.Children.Add(new StackPanel { Children = { named, what, about } });
        var b = Ui.Button(row, () => { if (Keyboard.Modifiers == ModifierKeys.Control) { Mark(c); Pick(_rows.FindIndex(r => r.Clip == c)); } else Choose(c); }, new Thickness(9, 8, 5, 8), 9); number.Tag = b; b.BorderThickness = new Thickness(1.5); b.BorderBrush = Brushes.Transparent; b.Margin = new Thickness(0, 0, 6, _soft ? 7 : 2); AutomationProperties.SetName(b, name);
        if (_soft) { b.CornerRadius = new CornerRadius(18); b.Padding = new Thickness(9, 8, 6, 8); b.BorderThickness = new Thickness(1); b.Tag = sign; Light(b, false); b.MouseEnter += (_, _) => Light(b, _at < _rows.Count && _rows[_at].Row == b); b.MouseLeave += (_, _) => Light(b, _at < _rows.Count && _rows[_at].Row == b); }
        b.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true; var m = new ContextMenu(); bool many = _marked.Count > 1 && _marked.Contains(c); m.Items.Add(many ? Ui.Item(L.T("Copy {0} entries as one text", _marked.Count), Together) : Ui.Item("Copy again", () => Choose(c))); if ((many ? Clips.Join(_marked) : Clips.Words(c)) is { } words) m.Items.Add(_clips.As(words, () => Finish(true))); if (c.Picture == null) m.Items.Add(Ui.Item(_marked.Contains(c) ? "Take the mark away" : "Mark", () => Mark(c))); m.Items.Add(Ui.Item(c.Pinned ? "Unpin" : "Pin", () => _clips.Pin(c))); m.Items.Add(Ui.Item("Name…", () => { Finish(false); _clips.AskName(c); })); m.Items.Add(Ui.Item("Delete", () => _clips.Remove(c)));
            if (app.Length > 0) { m.Items.Add(new Separator()); m.Items.Add(Ui.Item(L.T("Never keep anything from {0}", app), () => _clips.Skip(c.App))); } Ui.Open(this, m);
        };
        return b;
    }
    /// <summary>The names of the files, or the beginning of the text in one line.</summary>
    internal static string Called(Clip c) => c.Files != null ? c.Files.Count == 1 ? Named(c.Files[0]) : L.T("{0} files", c.Files.Count) + ": " + string.Join(", ", c.Files.Take(4).Select(Named)) : Short(c.Text!);
    /// <summary>A drive has no name of its own, only its letter.</summary>
    internal static string Named(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;
    private static string Short(string t) { var s = new StringBuilder(); foreach (char c in t) { if (s.Length >= 240) break; if (char.IsWhiteSpace(c) || char.IsControl(c)) { if (s.Length > 0 && s[^1] != ' ') s.Append(' '); } else s.Append(c); } return s.ToString(); }
    private static async void Thumb(Image im, byte[] png, int high) => im.Source = await Small(png, high);
    internal static Task<ImageSource?> Small(byte[] png, int high) => Task.Run(() =>
    {
        try { var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelHeight = high; b.StreamSource = new MemoryStream(png); b.EndInit(); b.Freeze(); return (ImageSource?)b; } catch (Exception e) when (Board.Odd(e)) { return null; }
    });
}
