using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// A new screenshot goes to the island's shelf. Made only while Settings.IslandShots is on. Windows reports new files in the Screenshots folder by itself; the picture is read only to
/// draw it small. A file that comes from another PC through OneDrive isn't new here: it is only online at first, or old.
/// </summary>
internal sealed class Shots : IDisposable
{
    private static readonly string[] Kinds = { ".png", ".jpg", ".jpeg" }; private readonly App _app; private FileSystemWatcher? _watch; private readonly HashSet<string> _busy = new(StringComparer.OrdinalIgnoreCase); private bool _closed;
    public Shots(App app) { _app = app; Start(); }
    /// <summary>On another thread: the folder may be on a drive that is asleep.</summary>
    private async void Start() { var w = await Task.Run(Watch); if (_closed) w?.Dispose(); else _watch = w; }
    private FileSystemWatcher? Watch()
    {
        try
        {
            string dir = Folder(); Directory.CreateDirectory(dir); /* Windows makes it only with the first screenshot */ var w = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName };
            w.Created += (_, e) => Post(e.FullPath); w.Renamed += (_, e) => Post(e.FullPath); w.EnableRaisingEvents = true; return w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }
    /// <summary>Where Windows and its Snipping Tool put them; the user may have moved it.</summary>
    internal static string Folder()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
        return k?.GetValue("{B7BEDE81-DF94-4682-A7D8-57A52620B86F}") as string is { Length: > 0 } s ? s : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
    }
    private void Post(string file) { if (Kinds.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) _app.Dispatcher.BeginInvoke(() => Seen(file)); }
    private async void Seen(string file)
    {
        if (_closed || !_busy.Add(file)) return; bool ready = await Task.Run(() => Ready(file)); _busy.Remove(file); if (ready && !_closed) _app.Island.Shot(new Clip { Files = new() { file }, At = DateTime.Now, Shot = true });
    }
    /// <summary>Waits until it is written, three seconds at most. By then the copy that most tools make as well has been heard of, too.</summary>
    private static async Task<bool> Ready(string file)
    {
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(i == 0 ? 900 : 400);
            try
            {
                var f = new FileInfo(file); if (!f.Exists || ((int)f.Attributes & 0x441000 /* only online */) != 0 || DateTime.Now - f.LastWriteTime > TimeSpan.FromMinutes(1)) return false;
                using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); if (s.Length > 0) return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it is still being written
        }
        return false;
    }
    public void Dispose() { _closed = true; _watch?.Dispose(); }
}

internal sealed partial class IslandState
{
    /// <summary>Most tools copy a screenshot as well. Then its picture is on the shelf already, and the file takes its place: one thing, and with its own name.</summary>
    public void Shot(Clip c)
    {
        var twin = Shelf.Copied.FirstOrDefault(x => x.Picture != null && DateTime.Now - x.At < TimeSpan.FromSeconds(8)); if (twin != null) { Shelf.Leave(x => x == twin); Shelf.Put(c); return; }
        if (!Splits && HasClips && Newest is { Picture: not null } card && DateTime.Now - card.At < TimeSpan.FromSeconds(8)) return; // it is among the cards
        Shelf.Put(c); Mark(true); if (Now is { Clip: null } || !Show(new Brief("", "", null, null, false, null, null, c), 5000)) Tell();
    }
}
