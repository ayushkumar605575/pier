using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace Pier;

/// <summary>
/// "Uninstall…" in the menu of an app in Launchpad. Pier removes nothing itself: a Store app is removed by Windows, any other by its own uninstaller, which Windows lists in the registry. It always asks first
/// and names what goes, which may be more than the one app. The list is read only then.
/// </summary>
internal static class Removal
{
    /// <summary>One line of Windows' list of installed programs.</summary>
    internal sealed record Entry(string Name, string Command, string Icon, string Place);
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows); private static bool _asks;

    /// <summary>Not for what belongs to Windows. Whether there is an uninstaller is known only later.</summary>
    public static bool Offers(AppEntry a) => a.IsProgram && !a.Id.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) && (a.Exe != null ? !Within(a.Exe, Windows) : !a.Id.StartsWith('{'));

    public static async void Ask(App app, AppEntry a)
    {
        if (_asks) return; _asks = true;
        try
        {
            if (a.Id.IndexOf('!') is > 0 and var at && await Task.Run(() => Packages(a.Id[..at])) is { Count: > 0 } all)
            {
                if (all.Any(p => p.System)) { Osd.Message("\uE7BA", L.T("{0} belongs to Windows and can't be uninstalled.", a.Name), null); return; }
                if (!Sure(app, a.Name, L.T("Windows removes the app and what it saved on this PC."))) return; Osd.Message("\uE74D", L.T("Uninstalling {0}…", a.Name), null);
                bool gone = true; foreach (var p in all) gone &= await Remove(p.Name); if (gone) Osd.Message("\uE73E", L.T("{0} was uninstalled", a.Name), null); else Elsewhere(a.Name); return;
            }
            if (Match(await Task.Run(Read), a.Name, a.Exe) is not { } e || Split(e.Command, File.Exists) is not var (exe, args)) { Elsewhere(a.Name); return; }
            string more = L.T("Its own uninstaller opens and does the rest."); if (!e.Name.Contains(a.Name, StringComparison.CurrentCultureIgnoreCase)) more = L.T("{0} belongs to it.", a.Name) + " " + more; if (!Sure(app, e.Name, more)) return;
            int error = await Task.Run(() => { try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true })?.Dispose(); return 0; } catch (Win32Exception x) { return x.NativeErrorCode; } catch (Exception x) when (x is FileNotFoundException or InvalidOperationException) { return 2; } }); // Windows may ask for permission meanwhile
            if (error is not (0 or 1223)) Elsewhere(a.Name); // 1223: the user said no
        }
        finally { _asks = false; }
    }
    private static bool Sure(App app, string name, string more) { var over = Frozen.Over(app); try { return MessageBox.Show(over, L.T("Uninstall {0}?", name) + "\n\n" + more, "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK; } finally { over.Close(); } }
    private static void Elsewhere(string name) => Osd.Message("\uE7BA", L.T("Pier can't uninstall {0}. Click for Windows' list of apps.", name), () => Shell.Open("ms-settings:appsfeatures"), true);

    // ---- Store apps ---------------------------------------------------------------------------------------------

    private static List<(string Name, bool System)> Packages(string family)
    {
        try { return new PackageManager().FindPackagesForUser("", family).Select(p => (p.Id.FullName, p.IsFramework || p.SignatureKind == global::Windows.ApplicationModel.PackageSignatureKind.System)).ToList(); } catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException) { return new(); }
    }
    private static async Task<bool> Remove(string package) { try { return (await new PackageManager().RemovePackageAsync(package)).ExtendedErrorCode == null; } catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException) { return false; } }

    // ---- all others ---------------------------------------------------------------------------------------------

    private static List<Entry> Read()
    {
        var all = new List<Entry>(); const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var (hive, view) in new[] { (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.CurrentUser, RegistryView.Default) })
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view); using var list = root.OpenSubKey(Key); if (list == null) continue;
                foreach (var id in list.GetSubKeyNames())
                {
                    using var k = list.OpenSubKey(id); string Text(string n) => k?.GetValue(n) as string ?? ""; bool One(string n) => k?.GetValue(n) is int and 1; if (k == null || One("SystemComponent") || One("NoRemove") || Text("ParentKeyName").Length > 0 || Text("DisplayName").Trim() is not { Length: > 0 } name) continue;
                    string command = One("WindowsInstaller") && Guid.TryParse(id, out _) ? "msiexec.exe /X" + id : Text("UninstallString"); if (command.Length > 0) all.Add(new Entry(name, command, Text("DisplayIcon"), Text("InstallLocation")));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return all.Distinct().ToList();
    }

    // ---- the arithmetic, without Windows calls ------------------------------------------------------------------

    /// <summary>The line that belongs to an app: by its program file or folder, otherwise only by the same name. Null if none does, or more than one equally well: a wrong one would be worse.</summary>
    internal static Entry? Match(IEnumerable<Entry> all, string name, string? exe)
    {
        int Rank(Entry e)
        {
            int n = 0; string icon = e.Icon.Trim().Trim('"'); int comma = icon.LastIndexOf(','); if (comma > 1) icon = icon[..comma].Trim('"');
            if (exe != null) { if (icon.Equals(exe, StringComparison.OrdinalIgnoreCase)) n = 100; else if (Deep(e.Place) && Within(exe, e.Place)) n = 90; else if (Split(e.Command, _ => true) is var (by, _) && Path.GetDirectoryName(by) is { } folder && Deep(folder) && Within(exe, folder)) n = 80; }
            if (e.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) n += 60; else if (e.Name.StartsWith(name, StringComparison.CurrentCultureIgnoreCase) && !char.IsLetter(e.Name[name.Length..].TrimStart().FirstOrDefault('0'))) n += 50; return n; // "7-Zip 24.08 (x64)"
        }
        var best = all.Select(e => (Entry: e, Rank: Rank(e))).Where(x => x.Rank > 0).OrderByDescending(x => x.Rank).Take(2).ToList(); return best.Count == 0 || best.Count == 2 && best[0].Rank == best[1].Rank ? null : best[0].Entry;
    }
    private static bool Within(string file, string folder) => file.StartsWith(folder.Trim('"').TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    /// <summary>A folder of one program, not one that many share, such as "Program Files" or "Common Files".</summary>
    private static bool Deep(string folder)
    {
        folder = folder.Trim('"').TrimEnd('\\'); if (!Path.IsPathFullyQualified(folder) || folder.Count(c => c == '\\') < 2 || Within(folder + "\\", Windows)) return false;
        return Path.GetFileName(folder).ToLowerInvariant() is not ("common files" or "program files" or "program files (x86)" or "programs" or "local" or "roaming" or "package cache" or "installer" or "programdata");
    }
    /// <summary>The program and its arguments. Many write a path with spaces without quotation marks: then it ends with the first ".exe" that is there.</summary>
    internal static (string Exe, string Args)? Split(string command, Func<string, bool> there)
    {
        command = command.Trim(); if (command.StartsWith('"')) { int end = command.IndexOf('"', 1); return end < 2 ? null : (command[1..end], command[(end + 1)..].Trim()); }
        if (command.StartsWith("msiexec", StringComparison.OrdinalIgnoreCase)) { int gap = command.IndexOf(' '); return gap < 0 ? null : ("msiexec.exe", command[(gap + 1)..].Trim().Replace("/I{", "/X{", StringComparison.OrdinalIgnoreCase)); } // "/I" would offer to repair it
        for (int i = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); i > 0; i = command.IndexOf(".exe", i + 4, StringComparison.OrdinalIgnoreCase)) if ((i + 4 == command.Length || command[i + 4] == ' ') && Path.IsPathFullyQualified(command) && there(command[..(i + 4)])) return (command[..(i + 4)], command[(i + 4)..].Trim());
        return null;
    }
}
