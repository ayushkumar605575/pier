using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pier;

/// <summary>
/// Small jobs for a file on the shelf. The file itself is never changed: the result is a new one beside it, or in Downloads if there it can't be written, and lies on the shelf too.
/// One job at a time, on another thread.
/// </summary>
internal static class FileJobs
{
    private const string Glyph = "\uE8B7"; private const int Small = 1920; private const long Largest = 200 << 20;
    private static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".jfif", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".avif" };
    private static readonly string[] Packed = { ".zip", ".7z", ".rar", ".gz", ".jpg", ".jpeg", ".png", ".webp", ".heic", ".avif", ".mp4", ".mkv", ".mov", ".webm", ".mp3", ".m4a", ".ogg", ".docx", ".xlsx", ".pptx", ".msix", ".apk" }; // packing them again only takes time
    private static CancellationTokenSource? _stop; private static Task? _work;
    private sealed class Told : Exception { public Told(string text) : base(text) { } }

    /// <summary>What can be done with these files. Asked on another thread, because it looks at the disk.</summary>
    /// <param name="files">Where they are. For a copied picture they are only written when a job begins, so then this is one name that ends in .png.</param>
    public static List<MenuItem> For(App app, IReadOnlyList<string> files, bool folder, Func<Task<string[]?>> real)
    {
        var all = new List<MenuItem>(); string Kind(string f) => Path.GetExtension(f).ToLowerInvariant(); void Put(string name, Func<string, CancellationToken, string> job) => all.Add(Ui.Item(name, () => Run(app, real, (f, t) => f.Select(x => job(x, t)).ToList())));
        if (!folder && files.All(f => Pictures.Contains(Kind(f))))
        {
            if (files.All(f => Kind(f) is not (".jpg" or ".jpeg" or ".jfif"))) Put("Save as JPG", (f, _) => Jpg(f, "", 0, 92)); Put("Make the picture smaller", (f, _) => Jpg(f, L.T("small"), Small, 82));
            if (files.All(f => Kind(f) is ".jpg" or ".jpeg" or ".jfif" or ".png")) Put("Remove place and camera data", (f, _) => Clean(f));
        }
        all.Add(Ui.Item("Make a ZIP", () => Run(app, real, (f, t) => new() { Zip(f, t) }))); if (!folder && files.Count == 1) all.Add(Ui.Item("Copy the checksum (SHA-256)", () => Sum(app, real))); return all;
    }
    /// <summary>Pier is closing: what isn't finished is deleted.</summary>
    public static void Leave() { if (_work is not { IsCompleted: false } w) return; _stop?.Cancel(); try { w.Wait(2000); } catch (AggregateException) { } }

    // ---- running one ---------------------------------------------------------------------------------------

    private static async Task<T?> Do<T>(Func<Task<string[]?>> real, Func<string[], CancellationToken, T> job) where T : class
    {
        if (_work is { IsCompleted: false }) { Osd.Message(Glyph, L.T("Pier is still busy with the last file"), null); return null; } var stop = _stop = new CancellationTokenSource();
        var work = Task.Run(async () => { var files = await real() ?? throw new Told(L.T("The picture couldn't be saved")); try { return job(files, stop.Token); } finally { App.Tidy(); } }); _work = work; // a picture may take 100 MB while it is changed
        if (await Task.WhenAny(work, Task.Delay(1200)) != work) Osd.Message(Glyph, L.T("This takes a moment. Pier says when it is done."), null);
        try { return await work; }
        catch (OperationCanceledException) { }
        catch (Told e) { Osd.Message("\uE783", e.Message, null); }
        catch (Exception e) when (Board.Odd(e) || e is OutOfMemoryException) { Osd.Message("\uE783", L.T(e is FileNotFoundException or DirectoryNotFoundException ? "The file isn't there any more" : (e.HResult & 0xFFFF) == 112 ? "The disk is full" : "This file can't be read"), null); }
        return null;
    }
    private static async void Run(App app, Func<Task<string[]?>> real, Func<string[], CancellationToken, List<string>> job)
    {
        long before = 0; if (await Do(real, (f, t) => { before = f.Length == 1 && File.Exists(f[0]) ? new FileInfo(f[0]).Length : 0; return job(f, t); }) is not { Count: > 0 } made) return;
        string last = made[^1]; long size = await Task.Run(() => { try { return new FileInfo(last).Length; } catch (Exception e) when (Board.Odd(e)) { return 0L; } }); if (app.Settings.Island && app.Settings.IslandShelf) Shelf.Add(made.Take(Shelf.Most - Shelf.All.Count));
        string name = Path.GetFileName(last); if (name.Length > 44) name = name[..28] + "…" + name[^14..]; Osd.Message("\uE73E", made.Count > 1 ? L.T("{0} files were made", made.Count) : $"{name}  ·  {Text(size)}{(before > size * 1.02 ? "  (" + L.T("was {0}", Text(before)) + ")" : "")}", () => Downloads.Show(last));
        static string Text(long n) => n < 1000 ? $"{n} B" : Downloads.Text(n);
    }
    private static async void Sum(App app, Func<Task<string[]?>> real)
    {
        if (await Do(real, (f, t) => { using var s = Open(f[0]); return Convert.ToHexStringLower(SHA256.HashDataAsync(s, t).AsTask().GetAwaiter().GetResult()); }) is not { } sum) return;
        Osd.Message(await app.Copy(sum) ? "\uE8C8" : "\uE783", $"SHA-256  ·  {sum[..8]}…{sum[^8..]}", null);
    }

    private static FileStream Open(string f) => new(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
    /// <summary>A new file beside the old one that never takes the place of another. What Pier keeps for itself (copied pictures) goes to Downloads, as does what can't be written beside the old one.</summary>
    private static string Make(string of, string name, string kind, Action<Stream> write)
    {
        string beside = Path.GetDirectoryName(of.TrimEnd('\\')) ?? "", own = Settings.Dir; bool ours = beside.StartsWith(own, StringComparison.OrdinalIgnoreCase); FileStream? to = null; string file = "";
        foreach (var dir in ours || beside.Length == 0 ? new[] { Downloads.Folder() } : new[] { beside, Downloads.Folder() })
            try { for (int i = 1; to == null; i++) { file = Path.Combine(dir, i == 1 ? name + kind : $"{name} ({i}){kind}"); if (!File.Exists(file) && !Directory.Exists(file)) to = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite); } break; }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        if (to == null) throw new Told(L.T("The new file couldn't be saved")); try { using (to) write(to); return file; } catch { try { File.Delete(file); } catch (Exception e) when (Board.Odd(e)) { } throw; }
    }
    private static string Name(string f, string more = "") => Path.GetFileNameWithoutExtension(f) + (more.Length > 0 ? $" ({more})" : "");

    // ---- pictures ------------------------------------------------------------------------------------------

    /// <summary>A new JPG, without what the camera noted. White comes behind what was see-through.</summary>
    /// <param name="most">For the longer side, or 0 to keep the size. Then the result must also be a smaller file.</param>
    private static string Jpg(string f, string more, int most, int quality)
    {
        long was = new FileInfo(f).Length; if (was > Largest) throw new Told(L.T("This picture is too large")); int w, h, turn = 1; var head = new byte[Math.Min(was, 1 << 17)];
        using (var s = Open(f)) { s.ReadAtLeast(head, head.Length, false); if (head.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8 })) turn = Bare.Turn(head); s.Position = 0; var d = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames.MaxBy(x => x.PixelWidth)!; w = d.PixelWidth; h = d.PixelHeight; }
        if ((long)w * h > 120_000_000) throw new Told(L.T("This picture is too large"));
        using var from = Open(f); var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.None; b.StreamSource = from; if (most > 0 && Math.Max(w, h) > most) { if (w >= h) b.DecodePixelWidth = most; else b.DecodePixelHeight = most; } b.EndInit();
        var e = new JpegBitmapEncoder { QualityLevel = quality }; e.Frames.Add(BitmapFrame.Create(Solid(b))); using var m = new MemoryStream(); e.Save(m); var made = m.GetBuffer().AsMemory(0, (int)m.Length);
        if (most > 0 && made.Length >= was) throw new Told(L.T("This picture is small already")); return Make(f, Name(f, more), ".jpg", to => { if (turn > 1) { to.Write(made.Span[..2]); to.Write(Bare.Turned(turn)); to.Write(made.Span[2..]); } else to.Write(made.Span); });
    }
    /// <summary>JPG knows no transparency, and what is see-through is often black underneath.</summary>
    private static BitmapSource Solid(BitmapSource b)
    {
        var p = b.Format; bool clear = p == PixelFormats.Bgra32 || p == PixelFormats.Pbgra32 || p == PixelFormats.Rgba64 || p == PixelFormats.Prgba64 || p == PixelFormats.Rgba128Float || p == PixelFormats.Prgba128Float || b.Palette?.Colors.Any(c => c.A < 255) == true; if (!clear) return b;
        var w = new WriteableBitmap(new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0)); w.Lock(); int wide = w.PixelWidth * 4; var row = new byte[wide];
        for (int y = 0; y < w.PixelHeight; y++)
        {
            var at = w.BackBuffer + y * w.BackBufferStride; System.Runtime.InteropServices.Marshal.Copy(at, row, 0, wide);
            for (int i = 0; i < wide; i += 4) { int rest = 255 - row[i + 3]; if (rest == 0) continue; row[i] = (byte)Math.Min(255, row[i] + rest); row[i + 1] = (byte)Math.Min(255, row[i + 1] + rest); row[i + 2] = (byte)Math.Min(255, row[i + 2] + rest); row[i + 3] = 255; } // the colours are multiplied already
            System.Runtime.InteropServices.Marshal.Copy(row, 0, at, wide);
        }
        w.Unlock(); return w;
    }
    private static string Clean(string f)
    {
        if (new FileInfo(f).Length > Largest) throw new Told(L.T("This picture is too large")); byte[] b; using (var s = Open(f)) { b = new byte[s.Length]; s.ReadExactly(b); }
        var bare = Bare.Of(b) ?? throw new Told(L.T("This file can't be read")); return Make(f, Name(f, L.T("clean")), Path.GetExtension(f).ToLowerInvariant(), to => to.Write(bare));
    }

    // ---- ZIP -----------------------------------------------------------------------------------------------

    private static string Zip(string[] files, CancellationToken stop) => Make(files[0], files.Length > 1 ? $"{L.T("Files")} {DateTime.Now:yyyy-MM-dd}" : Directory.Exists(files[0]) ? ClipWindow.Named(files[0]).Replace(":", "") : Name(files[0]), ".zip", to =>
    {
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, true); var had = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var f in files) if (Directory.Exists(f)) Folder(new DirectoryInfo(f), Free(ClipWindow.Named(f).Replace(":", ""))); else One(new FileInfo(f), Free(Path.GetFileName(f)));
        string Free(string name) { string n = name; for (int i = 2; !had.Add(n); i++) n = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}"; return n; } // two of the same name from two folders
        void Folder(DirectoryInfo d, string at)
        {
            bool any = false; foreach (var f in d.EnumerateFiles()) { any = true; One(f, at + "/" + f.Name); } foreach (var s in d.EnumerateDirectories()) if (s.LinkTarget == null /* a link could lead back here */) { any = true; Folder(s, at + "/" + s.Name); } if (!any) zip.CreateEntry(at + "/");
        }
        void One(FileInfo f, string name)
        {
            stop.ThrowIfCancellationRequested(); FileStream s; try { s = Open(f.FullName); } catch (Exception e) when (e is IOException or UnauthorizedAccessException && f.Exists) { throw new Told(L.T("{0} can't be read, so there is no ZIP", f.Name)); }
            using (s) { var e = zip.CreateEntry(name, Packed.Contains(f.Extension.ToLowerInvariant()) ? CompressionLevel.NoCompression : CompressionLevel.Optimal); var t = f.LastWriteTime; if (t.Year is >= 1980 and < 2108) e.LastWriteTime = t; using var o = e.Open(); s.CopyToAsync(o, 1 << 17, stop).GetAwaiter().GetResult(); }
        }
    });
}

/// <summary>
/// Takes out of a JPG or PNG what the camera and other programs noted: place, time, device, author, small pictures of the picture. The picture itself isn't drawn again, so it loses nothing.
/// What it needs to look right stays: colours, and how the camera was held. Only arithmetic; null for a file it doesn't understand.
/// </summary>
internal static class Bare
{
    public static byte[]? Of(byte[] b) => b.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8 }) ? Jpeg(b) : b.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) ? Png(b) : null;
    private static bool Is(byte[] b, int at, string s) => at + s.Length <= b.Length && Encoding.ASCII.GetString(b, at, s.Length) == s;

    private static byte[]? Jpeg(byte[] b)
    {
        int turn = Turn(b); using var o = new MemoryStream(b.Length); o.Write(b, 0, 2); if (turn > 1) o.Write(Turned(turn)); int i = 2; bool drawn = false;
        while (i + 1 < b.Length)
        {
            if (b[i] != 0xFF) return null; int m = b[i + 1]; if (m == 0xFF) { i++; continue; } // filled up
            if (m == 0xD9) { if (!drawn) return null; break; } /* whatever follows the end, such as a film or a second picture with a place of its own, is left out */ if (m is 0x01 or >= 0xD0 and <= 0xD7) { o.Write(b, i, 2); i += 2; continue; }
            if (i + 4 > b.Length) return null; int n = 2 + (b[i + 2] << 8 | b[i + 3]); if (n < 4 || i + n > b.Length) return null;
            if (m == 0xE0) { if (Is(b, i + 4, "JFIF\0") && n >= 18) { o.Write(new byte[] { 0xFF, 0xE0, 0, 16 }); o.Write(b, i + 4, 12); o.Write(new byte[2]); } } // without its small picture
            else if (m is not (>= 0xE1 and <= 0xEF or 0xFE) || m == 0xE2 && Is(b, i + 4, "ICC_PROFILE\0") || m == 0xEE && Is(b, i + 4, "Adobe")) o.Write(b, i, n);
            i += n; if (m != 0xDA) continue; drawn = true; int from = i; while (i < b.Length && !(b[i] == 0xFF && i + 1 < b.Length && b[i + 1] is not (0 or >= 0xD0 and <= 0xD7 or 0xFF))) i++; o.Write(b, from, i - from);
        }
        if (!drawn) return null; o.Write(new byte[] { 0xFF, 0xD9 }); return o.ToArray();
    }
    private static byte[]? Png(byte[] b)
    {
        using var o = new MemoryStream(b.Length); o.Write(b, 0, 8);
        for (int i = 8; i + 12 <= b.Length;)
        {
            long n = 12L + ((uint)b[i] << 24 | (uint)b[i + 1] << 16 | (uint)b[i + 2] << 8 | b[i + 3]); if (i + n > b.Length) return null; string kind = Encoding.ASCII.GetString(b, i + 4, 4);
            if (char.IsUpper(kind[0]) || kind is "tRNS" or "gAMA" or "cHRM" or "sRGB" or "iCCP" or "cICP" or "mDCV" or "cLLI" or "sBIT" or "bKGD" or "pHYs" or "hIST" or "sPLT" or "acTL" or "fcTL" or "fdAT") o.Write(b, i, (int)n); i += (int)n; if (kind == "IEND") return o.ToArray();
        }
        return null;
    }
    /// <summary>How the camera was held, from 1 to 8. 1 if the picture doesn't say.</summary>
    public static int Turn(byte[] b)
    {
        for (int i = 2; i + 4 <= b.Length && b[i] == 0xFF;)
        {
            int m = b[i + 1]; if (m == 0xFF) { i++; continue; } if (m is 0xDA or 0xD9) return 1; int n = 2 + (b[i + 2] << 8 | b[i + 3]);
            if (m == 0xE1 && Is(b, i + 4, "Exif\0\0"))
            {
                int at = i + 10, end = Math.Min(b.Length, i + n); bool small = Is(b, at, "II"); int Two(int p) => p + 2 > end ? 0 : small ? b[p] | b[p + 1] << 8 : b[p] << 8 | b[p + 1]; long Four(int p) => small ? (uint)Two(p) | (long)Two(p + 2) << 16 : (long)Two(p) << 16 | (uint)Two(p + 2);
                long dir = at + Four(at + 4); if (dir + 2 > end) return 1; int many = Two((int)dir); for (int k = 0; k < many && dir + 2 + 12 * (k + 1) <= end; k++) if (Two((int)dir + 2 + 12 * k) == 0x112) return Two((int)dir + 10 + 12 * k) is >= 1 and <= 8 and var t ? t : 1; return 1;
            }
            i += n;
        }
        return 1;
    }
    /// <summary>The smallest note that says how the camera was held, and nothing else.</summary>
    public static byte[] Turned(int turn) => new byte[] { 0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)turn, 0, 0, 0, 0, 0, 0 };
}
