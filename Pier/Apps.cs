using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pier;

public sealed record AppEntry(string Id, string Name, string? Exe)
{
    public const string ExePrefix = "exe:";

    /// <summary>Entries drawn by Pier: sys:calendar, sys:start, sys:tasks, sys:desktop, sep:N.</summary>
    public bool BuiltIn => Id.StartsWith("sys:") || Id.StartsWith("sep:") || Id.StartsWith("cmd:");
    public bool IsFolder => Id.StartsWith(ExePrefix) && Directory.Exists(Id[ExePrefix.Length..]);
    public bool IsProgram => !BuiltIn && !IsFolder && (Exe == null || Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
    public string ShellPath => Id.StartsWith(ExePrefix) ? Id[ExePrefix.Length..] : "shell:AppsFolder\\" + Id;
    public void Launch() { if (Id.StartsWith("cmd:")) { if (((App)Application.Current).Settings.Commands.TryGetValue(Id, out var c)) Shell.Open(c.Target, c.Args); } else if (BuiltIn) Actions.Run(Id[4..]); else Shell.Open(ShellPath); }
}

public static class Shell
{
    /// <summary>For what Windows may take long to do, or shows a window of its own for: on a thread of its own, of the kind that Explorer's functions need, so that Pier goes on.</summary>
    internal static Task Aside(Action act)
    {
        var done = new TaskCompletionSource(); var t = new System.Threading.Thread(() => { try { act(); done.SetResult(); } catch (Exception e) { done.SetException(e); } }) { IsBackground = true, Name = "Pier aside" };
        t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); return done.Task;
    }
    public static void Open(string target, string args = "", bool admin = false)
    {
        try { Process.Start(new ProcessStartInfo(target, args) { UseShellExecute = true, Verb = admin ? "runas" : "" })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { } // the user said no to the Windows prompt
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        { string name = target.StartsWith("shell:") ? "" : Path.GetFileName(target.TrimEnd('\\')); Osd.Message("\uE783", name.Length == 0 ? L.T("Couldn't open this item.") : L.T("Couldn't open: {0}", name.Length > 60 ? name[..60] + "…" : name), null); } // no message box: all of Pier would stand still until it is closed
    }
}

/// <summary>The Start menu's app list (shell:AppsFolder).</summary>
public static class Catalog
{
    public static IReadOnlyList<AppEntry> Apps { get; private set; } = Array.Empty<AppEntry>();
    private static Dictionary<string, AppEntry> _byId = new(StringComparer.OrdinalIgnoreCase), _byExe = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, AppEntry> _loose = new(StringComparer.OrdinalIgnoreCase);

    private static DateTime _read;
    /// <summary>Reads the list again if apps may have come or gone since. Installing goes on for a while after the first change, so a recent change counts as well.</summary>
    public static async Task UpdateAsync()
    {
        var now = DateTime.UtcNow; if (now - _read < TimeSpan.FromDays(1) && _read - await Task.Run(Changed) > TimeSpan.FromMinutes(10)) return;
        await RefreshAsync();
    }
    /// <summary>When something last changed in the Start menu's folders or among the installed Store apps.</summary>
    private static DateTime Changed()
    {
        try
        {
            var last = Directory.GetLastWriteTimeUtc(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
            foreach (var f in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu })
            {
                var top = new DirectoryInfo(Environment.GetFolderPath(f)); if (!top.Exists) continue; if (top.LastWriteTimeUtc > last) last = top.LastWriteTimeUtc;
                foreach (var x in top.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 })) if (x.LastWriteTimeUtc > last) last = x.LastWriteTimeUtc;
            }
            return last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return DateTime.MaxValue; }
    }

    public static async Task RefreshAsync()
    {
        _read = DateTime.UtcNow; var list = await Task.Run(Read);
        Apps = list;
        _byId = new(StringComparer.OrdinalIgnoreCase); _byExe = new(StringComparer.OrdinalIgnoreCase);
        foreach (var a in list) { _byId.TryAdd(a.Id, a); if (a.Exe != null) _byExe.TryAdd(a.Exe, a); }
        if (_byId.TryGetValue("Microsoft.Windows.Explorer", out var files)) _byExe[Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")] = files; // its shortcut names no program
    }

    /// <summary>The ID an app has now. Up to 0.15.0 most apps' windows had one made of the program's path, although the Start menu knew the app, and settings hold such IDs; an app may also have come to the Start menu later.</summary>
    public static string Current(string id) => id.StartsWith(AppEntry.ExePrefix, StringComparison.Ordinal) && _byExe.TryGetValue(id[AppEntry.ExePrefix.Length..], out var a) ? a.Id : id;

    public static AppEntry? Find(string id)
    {
        if (_byId.TryGetValue(id, out var a)) return a;
        if (id.StartsWith("sep:")) return new AppEntry(id, "", null);
        if (id.StartsWith("cmd:")) return ((App)Application.Current).Settings.Commands.TryGetValue(id, out var c) ? new AppEntry(id, c.Name, null) : null;
        if (id.StartsWith("sys:")) return Actions.Names.TryGetValue(id[4..], out var label) ? new AppEntry(id, L.T(label), null) : null;
        if (id.StartsWith(AppEntry.ExePrefix) && Path.Exists(id[AppEntry.ExePrefix.Length..])) return Loose(id[AppEntry.ExePrefix.Length..]);
        return null;
    }

    /// <summary>The app a window belongs to: by its declared app ID first, then by its program file.</summary>
    public static AppEntry? Match(string? appId, string? exe)
    {
        if (appId != null)
        {
            if (_byId.TryGetValue(appId, out var a)) return a;
            for (int i = appId.LastIndexOf('.'); i > 0; i = appId.LastIndexOf('.', i - 1)) // "Chrome.Profile1" -> "Chrome"
                if (_byId.TryGetValue(appId[..i], out a)) return a;
        }
        if (exe == null) return null;
        return _byExe.TryGetValue(exe, out var b) ? b : Loose(exe);
    }

    private static AppEntry Loose(string exe)
    {
        if (_loose.TryGetValue(exe, out var a)) return a;
        string? name = null;
        try { if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return _loose[exe] = new AppEntry(AppEntry.ExePrefix + exe, string.IsNullOrWhiteSpace(name) ? (Directory.Exists(exe) ? new DirectoryInfo(exe).Name : Path.GetFileNameWithoutExtension(exe)) : name.Trim(), exe);
    }

    private static List<AppEntry> Read()
    {
        var result = new List<AppEntry>();
        Guid iid = typeof(Native.IShellItem2).GUID, enumItems = new("94F60519-2850-4924-AA5A-D15E84868039"), iidEnum = typeof(Native.IEnumShellItems).GUID;
        if (Native.SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iid, out var root) != 0 || root is not Native.IShellItem2 folder) return result;
        if (folder.BindToHandler(IntPtr.Zero, ref enumItems, ref iidEnum, out var en) != 0 || en is not Native.IEnumShellItems items) return result;
        var target = new Native.PROPERTYKEY { Fmt = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Pid = 2 }; // shortcut target
        var args = new Native.PROPERTYKEY { Fmt = new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"), Pid = 100 };
        while (items.Next(1, out var o, out var got) == 0 && got == 1 && o is Native.IShellItem2 it)
        {
            if (it.GetDisplayName(0, out var name) == 0 && it.GetDisplayName(0x80018001, out var id) == 0 && !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id)
                && !id.Contains("://")) // skip web links from the Start menu
            {
                string? exe = Path.IsPathRooted(id) ? id : null; // one with arguments only borrows the program: a command prompt isn't "Developer Command Prompt"
                if (exe == null && it.GetString(ref target, out var to) == 0 && to != null && to.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathRooted(to) && (it.GetString(ref args, out var with) != 0 || string.IsNullOrWhiteSpace(with))) exe = to;
                result.Add(new AppEntry(id, name, exe));
            }
            Marshal.ReleaseComObject(it);
        }
        Marshal.ReleaseComObject(items); Marshal.ReleaseComObject(folder);
        return result.GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

/// <summary>Loads icons off the UI thread at the exact size needed. Weak cache, so unused icons are freed.</summary>
public static class Icons
{
    private static readonly Dictionary<(string, int), WeakReference<ImageSource>> _cache = new();
    // The small ones stay for a while. Asking Windows for them again was the largest part of the cost of a search, and one takes about 16 KB.
    private static readonly List<ImageSource> _small = new();
    private static int Room => Motion.Simple ? 40 : Motion.Fine ? 400 : 100;
    private static ImageSource Stay(ImageSource s, int px) { if (px > 64) return s; int at = _small.LastIndexOf(s); if (at >= 0) _small.RemoveAt(at); _small.Add(s); Shrink(); return s; }
    /// <summary>Another mode has room for fewer.</summary>
    public static void Shrink() { if (_small.Count > Room) _small.RemoveRange(0, _small.Count - Room); }
    // Files of these kinds all have the same icon, so it is asked for once. Not in the list: whatever can have an icon of its own, such as programs and shortcuts.
    private static readonly HashSet<string> _alike = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".txt", ".md", ".log", ".csv", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ts", ".tsx", ".jsx", ".py", ".java", ".cs", ".c", ".h", ".cpp", ".go", ".rs", ".sql", ".yml", ".yaml", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".rtf", ".odt", ".zip", ".7z", ".rar", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".heic", ".mp3", ".wav", ".flac", ".m4a", ".mp4", ".mkv", ".mov", ".avi", ".webm", ".ics", ".eml" };
    // A few at a time: a whole page of Launchpad at once costs about a third more processor time, and is hardly faster.
    private static readonly System.Threading.SemaphoreSlim _gate = new(4, 4);
    private static async Task<ImageSource?> Load(Func<ImageSource?> read) { await _gate.WaitAsync(); try { return await Task.Run(read); } finally { _gate.Release(); } }

    public static async Task<ImageSource?> GetAsync(string path, string name, int px, string? image = null)
    {
        string? custom = image ?? Theme.IconOverride(name);
        string kind = name.Length == 0 && custom == null ? Path.GetExtension(path) : ""; var key = (_alike.Contains(kind) ? "*" + kind.ToLowerInvariant() : custom ?? path, px); // only a file has no name here
        if (_cache.TryGetValue(key, out var w) && w.TryGetTarget(out var hit)) return Stay(hit, px);
        var img = await Load(() => custom != null ? FromFile(custom, px) ?? FromShell(path, px) : FromShell(path, px));
        if (img != null) { _cache[key] = new(img); Stay(img, px); }
        if (_cache.Count > 400) foreach (var k in _cache.Where(c => !c.Value.TryGetTarget(out _)).Select(c => c.Key).ToList()) _cache.Remove(k);
        return img;
    }

    /// <summary>A file's own picture (a photo, a page, a video frame) if Windows has one, otherwise its icon. Files that are only online are left there.</summary>
    public static async Task<ImageSource?> PictureAsync(string path, int px)
    {
        if (await Task.Run(() => { try { return (File.GetAttributes(path), File.GetLastWriteTimeUtc(path).Ticks); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ((FileAttributes, long)?)null; } }) is not var (at, when)) return null; // on another thread: a drive that is busy, asleep or far away takes its time
        if ((at & (FileAttributes.Directory | FileAttributes.Offline | (FileAttributes)0x440000 /* fetched when opened or read */)) != 0) return await GetAsync(path, "", px);
        var key = (path + "|" + when, px); if (_cache.TryGetValue(key, out var w) && w.TryGetTarget(out var hit)) return hit;
        var img = await Load(() => FromShell(path, px, true)); if (img != null) _cache[key] = new(img); return img;
    }

    /// <summary>Only a picture of the content, which many kinds of files don't have. Not kept: it is large.</summary>
    public static Task<ImageSource?> ThumbAsync(string path, int px) => Load(() => FromShell(path, px, true, true));

    public static void Forget(string path) { foreach (var k in _cache.Keys.Where(k => k.Item1 == path).ToList()) _cache.Remove(k); }

    /// <summary>Opened as a file, never as an address: WPF would fetch a picture from the internet if a settings file named one there.</summary>
    private static ImageSource? FromFile(string file, int px)
    {
        try
        {
            using var s = File.OpenRead(file); var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = px; b.StreamSource = s; b.EndInit(); b.Freeze();
            return b;
        }
        catch (Exception e) when (Board.Odd(e)) { return null; } // a damaged picture, too
    }

    /// <summary>Windows centres icons that have no large version inside a thin square outline.</summary>
    private static bool Framed(byte[] bits, int w, int h)
    {
        int A(int x, int y) => bits[(y * w + x) * 4 + 3];
        for (int i = 4; i < w - 4; i += 4) if (A(i, 0) == 0 || A(i, h - 1) == 0 || (i > 5 && i < w - 6 && (A(i, 5) != 0 || A(i, h - 6) != 0))) return false;
        return true;
    }

    private static ImageSource? FromShell(string path, int px, bool picture = false, bool only = false)
    {
        var iid = typeof(Native.IShellItemImageFactory).GUID;
        if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var o) != 0 || o is not Native.IShellItemImageFactory f) return null;
        IntPtr bmp = IntPtr.Zero, dc = IntPtr.Zero;
        try
        {
            // "Pending" (0x8000000A) means Windows is still loading the icon; this runs on a worker thread, so wait briefly.
            for (int t = 0; ; t++)
            {
                int hr = f.GetImage(new Native.SIZE { W = px, H = px }, only ? 0x8 : picture ? 0x100 : 0x104 /* icon only, scale up */, out bmp);
                if (hr == 0 && bmp != IntPtr.Zero) break;
                if (hr != unchecked((int)0x8000000A) || t == 20) return null;
                System.Threading.Thread.Sleep(50);
            }
            Native.GetObjectW(bmp, Marshal.SizeOf<Native.BITMAP>(), out var b);
            int h = Math.Abs(b.Height), stride = b.Width * 4;
            var bits = new byte[stride * h];
            var bi = new Native.BITMAPINFOHEADER { Size = Marshal.SizeOf<Native.BITMAPINFOHEADER>(), Width = b.Width, Height = -h, Planes = 1, BitCount = 32 };
            dc = Native.CreateCompatibleDC(IntPtr.Zero);
            if (Native.GetDIBits(dc, bmp, 0, (uint)h, bits, ref bi, 0) == 0) return null;
            // Icons come back with either kind of alpha; a colour brighter than its alpha means "straight".
            bool alpha = false, straight = false;
            for (int i = 0; i < bits.Length; i += 4)
            {
                byte a = bits[i + 3]; alpha |= a != 0; straight |= bits[i] > a || bits[i + 1] > a || bits[i + 2] > a;
            }
            if (!picture && px > 48 && Framed(bits, b.Width, h)) return FromShell(path, 48);
            var img = BitmapSource.Create(b.Width, h, 96, 96, !alpha ? PixelFormats.Bgr32 : straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, bits, stride);
            img.Freeze();
            return img;
        }
        finally
        {
            if (dc != IntPtr.Zero) Native.DeleteDC(dc);
            if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
            Marshal.ReleaseComObject(f);
        }
    }
}
