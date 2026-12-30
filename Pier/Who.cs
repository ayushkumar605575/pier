using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Pier;

/// <summary>
/// Which programs have a file, a folder or a drive open. Windows knows, and one question answers it (20 ms); it opens nothing of the file but its attributes and reads no contents.
/// Asked only when the user wants to know, never on the interface's thread.
/// </summary>
internal static class Who
{
    internal const string Glyph = "\uE9CE"; private const int Longest = 3000;
    /// <summary>The last number is what is asked. It stands here as it is, because the privacy check allows only this one: the programs that use a file.</summary>
    [DllImport("ntdll", ExactSpelling = true)] private static extern int NtQueryInformationFile(IntPtr file, IntPtr[] status, byte[] answer, int size, int what);
    private static int Ask(IntPtr file, byte[] answer) => NtQueryInformationFile(file, new IntPtr[2], answer, answer.Length, 47);

    /// <summary>The numbers of the programs that have this very file, folder or drive open, or null if Windows doesn't say.</summary>
    internal static List<uint>? Of(string path)
    {
        var h = Native.CreateFileW(path, 0x80 /* its attributes only */, 7, IntPtr.Zero, 3, 0x02200000 /* also folders, and a link itself, so nothing is fetched from anywhere */, IntPtr.Zero); if (h == new IntPtr(-1)) return null;
        try
        {
            for (int size = 4096; size <= 1 << 20; size *= 8)
            {
                var b = new byte[size]; int r = Ask(h, b); if (r is unchecked((int)0xC0000004) or unchecked((int)0x80000005) or unchecked((int)0xC0000023)) continue; if (r != 0) return null; // too small for them all
                int n = Math.Min(BitConverter.ToInt32(b, 0), size / 8 - 1); return Enumerable.Range(0, n).Select(i => (uint)BitConverter.ToInt64(b, 8 + i * 8)).ToList();
            }
            return null;
        }
        finally { Native.CloseHandle(h); }
    }

    private sealed record Found(string Name, Win? Window);
    /// <param name="All">False if there were too many files to look at each of them.</param>
    private sealed record Answer(List<uint> Pids, bool Known, bool All, bool Folder);

    private static Answer Look(string path)
    {
        bool folder = Directory.Exists(path); if (Of(path) is not { } own) return new(new(), false, true, folder); if (!folder) return new(own, true, true, false);
        var pids = own.Where(p => !Shows(p)).ToHashSet(); bool all = true; var w = Stopwatch.StartNew();
        try { foreach (var f in Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })) { if (w.ElapsedMilliseconds > Longest) { all = false; break; } if (Of(f) is not { } more) continue; pids.UnionWith(Directory.Exists(f) ? more.Where(p => !Shows(p)) : more); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { all = false; }
        return new(pids.ToList(), true, all, true);
    }
    private static string Exe(uint pid) => Path.GetFileName(Native.ExePath(pid) ?? "");
    /// <summary>Explorer only looks at the folders it shows, and lets go of them by itself.</summary>
    private static bool Shows(uint pid) => Exe(pid).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>Who they are, those with a window first. Programs without one are named after their file.</summary>
    private static async Task<List<Found>> Named(App app, List<uint> pids)
    {
        // What is read from the disk is read on another thread: the program may be on the very stick that is busy.
        var known = await Task.Run(() => pids.Where(p => p != Environment.ProcessId).Select(p => { string exe = Native.ExePath(p) ?? ""; return (Pid: p, Exe: exe, Id: Native.PackagedId(p), Says: exe.Length > 0 ? Described(exe) : ""); }).ToList());
        var all = new List<Found>(); var open = app.Tracker.ByUse().Concat(app.Tracker.Windows).Select(w => { Native.GetWindowThreadProcessId(w.Handle, out uint pid); return (Pid: pid, Win: w); }).ToList();
        foreach (var (pid, exe, id, says) in known)
        {
            var w = open.Find(x => x.Pid == pid).Win; string name = w?.App.Name ?? "";
            if (name.Length == 0) name = pid <= 4 ? "Windows" : exe.Length == 0 ? L.T("A program that Pier may not look at") : Catalog.Match(id, exe)?.Name ?? says; all.Add(new(name, w));
        }
        return all.GroupBy(x => x.Name).Select(g => g.FirstOrDefault(x => x.Window != null) ?? g.First()).OrderBy(x => x.Window == null).ToList();
    }
    private static string Described(string exe) { try { if (FileVersionInfo.GetVersionInfo(exe).FileDescription is { Length: > 0 and < 60 } d) return Signals.Plain(d); } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { } return Path.GetFileNameWithoutExtension(exe); }

    // ---- what the user asks --------------------------------------------------------------------------------

    /// <summary>"Report.docx is in use. By Word", with a button that goes there.</summary>
    public static async void Tell(App app, string path)
    {
        path = path.Trim().Trim('"'); string name = Path.GetFileName(path.TrimEnd('\\')); if (name.Length == 0) name = path; if (path.Length > 3) path = path.TrimEnd('\\');
        var look = Task.Run(() => Look(path)); if (await Task.WhenAny(look, Task.Delay(500)) != look) Osd.Message(Glyph, L.T("Checking what is using {0}…", name), null); var a = await look; var who = await Named(app, a.Pids); if (app.Dispatcher.HasShutdownStarted) return;
        if (!a.Known) { Osd.Message("\uE783", L.T("Windows doesn't say what is using {0}", name), null); return; }
        if (who.Count == 0) { Osd.Message("\uE73E", L.T(a.All ? "No program is using {0}" : "No program found in the part of {0} that Pier looked at", name), null); return; }
        Say(app, L.T("{0} is in use", name), who, null);
    }
    /// <summary>By whom, with a button for each that has a window.</summary>
    private static void Say(App app, string title, List<Found> who, (string Name, Action Do)? more)
    {
        string by = string.Join(", ", who.Take(3).Select(x => x.Name)) + (who.Count > 3 ? " +" + (who.Count - 3) : ""); var go = who.Where(x => x.Window != null).Take(2).Select(x => (L.T("Go to {0}", x.Name), (Action)(() => app.Restore(x.Window!)))).ToList(); if (more is { } m) go.Add((L.T(m.Name), m.Do));
        var hint = new Hints.Hint(Glyph, title, L.T("By {0}", by), go.ToArray(), null); if (!app.Island.Suggest(hint)) Osd.Message(Glyph, $"{title}  \u00B7  {hint.Why}", go.Count > 0 ? go[0].Item2 : null, true);
    }
    /// <summary>Ejects a stick, and if programs still use it says which. Programs of Windows itself let go of it when it is ejected.</summary>
    public static async void Eject(App app, string root, bool anyway = false)
    {
        string drive = root.TrimEnd('\\'); if (!anyway && await Task.Run(() => Of(@"\\.\" + drive)?.Where(Holds).ToList()) is { Count: > 0 } pids && await Named(app, pids) is { Count: > 0 } who) { Say(app, L.T("{0} is still in use", drive), who, ("Eject anyway", () => Eject(app, root, true))); return; }
        if (!await Disks.Eject(root)) Osd.Message("\uE783", L.T("Couldn't eject {0}", root), null);
    }
    private static bool Holds(uint pid)
    {
        if (pid <= 4 || pid == Environment.ProcessId) return false; string exe = Native.ExePath(pid) ?? ""; if (exe.Length == 0) return false; // a service of Windows or a virus scanner
        return !exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(exe).ToLowerInvariant() is "cmd.exe" or "powershell.exe" or "notepad.exe" or "robocopy.exe" or "mmc.exe";
    }
    /// <summary>For Launchpad: the user picks the file.</summary>
    public static void Pick(App app) { var d = new Microsoft.Win32.OpenFileDialog { Title = L.T("What is using a file…"), CheckFileExists = false, DereferenceLinks = false }; if (d.ShowDialog() == true) Tell(app, d.FileName); }
}
