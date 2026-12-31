// Pier's installer and uninstaller. Built with the C# compiler that is part of Windows (C# 5), so it runs on any Windows 10 or 11.
// Installs for the current user only: no administrator rights, no service, no network use.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Pier Setup")]
[assembly: AssemblyProduct("Pier")]
[assembly: AssemblyVersion("0.28.0.0")]

static class Setup
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Pier", RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", List = "installed-files.txt";
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Pier.lnk");
    static string _dir = Path.Combine(Local, @"Programs\Pier");

    [STAThread]
    static int Main(string[] args)
    {
        bool quiet = args.Contains("/quiet"), remove = args.Contains("/uninstall"), settings = args.Contains("/removesettings");
        foreach (var a in args) if (a.StartsWith("/dir=")) { _dir = Path.GetFullPath(a.Substring(5).TrimEnd('"')); if (_dir.Length > 3) _dir = _dir.TrimEnd('\\'); } // "C:\\x\\" would take in the closing quote
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            if (remove)
            {
                string self = Assembly.GetExecutingAssembly().Location;
                if (Inside(self)) // a running program can't delete itself: carry on from a copy
                {
                    string copy = Path.Combine(Path.GetTempPath(), "Pier-Uninstall.exe"); File.Copy(self, copy, true);
                    Process.Start(new ProcessStartInfo(copy, "/uninstall \"/dir=" + _dir + "\"" + (quiet ? " /quiet" : "") + (settings ? " /removesettings" : "")) { UseShellExecute = false }); return 0; // not waiting: this file can only be deleted once it has closed
                }
                if (!quiet)
                {
                    if (MessageBox.Show("Remove Pier from this PC?", "Pier", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 1;
                    settings = MessageBox.Show("Delete your Pier settings, themes and profiles too?", "Pier", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                }
                Uninstall(settings); if (!quiet) MessageBox.Show("Pier was removed.", "Pier"); return 0;
            }
            if (quiet) { Install(!args.Contains("/noshortcut")); return 0; }
            Application.Run(new SetupForm()); return 0;
        }
        catch (Exception e) { if (quiet) Console.Error.WriteLine(e.Message); else MessageBox.Show(e.Message, "Pier Setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }

    static bool Inside(string file) { return Path.GetFullPath(file).StartsWith(_dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
    public static string Exe { get { return Path.Combine(_dir, "Pier.exe"); } }
    public static bool Installed { get { return File.Exists(Exe); } }

    /// <summary>Pier needs Microsoft's free .NET 10 Desktop Runtime.</summary>
    public static bool HasRuntime()
    {
#if STANDALONE
        return true; // it is included
#else
        var roots = new List<string> { Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"), Environment.GetEnvironmentVariable("DOTNET_ROOT") };
        using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)) using (var k = b.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64")) if (k != null) roots.Add(k.GetValue("InstallLocation") as string);
        return roots.Any(r => { try { string d = string.IsNullOrEmpty(r) ? null : Path.Combine(r, @"shared\Microsoft.WindowsDesktop.App"); return d != null && Directory.Exists(d) && Directory.GetDirectories(d, "10.*").Length > 0; } catch (Exception) { return false; } });
#endif
    }

    /// <summary>An update would leave a Pier that works now unable to start.</summary>
    public static bool Stuck { get { return Installed && !HasRuntime(); } }
    public const string Needed = "This version needs Microsoft's free \".NET 10 Desktop Runtime (x64)\". Install that first, or use Pier-Setup-Standalone.exe. Your Pier stays as it is until then.";

    /// <summary>Asks a running Pier to close properly, so the Windows taskbar comes back first.</summary>
    static void ClosePier()
    {
        if (!Installed) return; Func<List<Process>> open = () => Process.GetProcessesByName("Pier").Where(p => { try { return Inside(p.MainModule.FileName); } catch (Exception) { return false; } }).ToList();
        if (open().Count == 0) { Unguarded(); return; } Start(Exe, "--quit"); for (int i = 0; i < 100; i++) { Thread.Sleep(100); if (open().Count == 0) { Unguarded(); return; } } throw new IOException("Pier is still open. Right-click the dock, choose Quit Pier, then try again.");
    }
    /// <summary>Pier's guard ends right after Pier. Until then its file can't be replaced.</summary>
    static void Unguarded() { for (int i = 0; i < 50 && Process.GetProcessesByName("Pier.Guard").Any(p => { try { return Inside(p.MainModule.FileName); } catch (Exception) { return false; } }); i++) Thread.Sleep(100); }
    static void Start(string exe, string args) { using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = _dir })) p.WaitForExit(10000); }

    public static void Install(bool shortcut)
    {
        if (Stuck) throw new InvalidOperationException(Needed);
        if (Directory.Exists(_dir) && !File.Exists(Path.Combine(_dir, List)) && Directory.GetFileSystemEntries(_dir).Length > 0) throw new IOException("This folder already holds other files:\n" + _dir);
        ClosePier(); Directory.CreateDirectory(_dir); var old = Files(); var now = new List<string>(); string root = _dir.TrimEnd('\\') + "\\";
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.zip")) using (var zip = new ZipArchive(s))
            foreach (var e in zip.Entries.Where(x => x.Name.Length > 0))
            {
                string to = Path.GetFullPath(Path.Combine(_dir, e.FullName)); if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Damaged installer.");
                Directory.CreateDirectory(Path.GetDirectoryName(to)); e.ExtractToFile(to, true); now.Add(to.Substring(root.Length));
            }
        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(_dir, "Uninstall.exe"), true); now.Add("Uninstall.exe"); now.Add(List);
        foreach (var f in old.Except(now, StringComparer.OrdinalIgnoreCase)) File.Delete(Path.Combine(_dir, f)); // files an older version had
        File.WriteAllLines(Path.Combine(_dir, List), now);
        if (shortcut) { dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic link = shell.CreateShortcut(Shortcut); link.TargetPath = Exe; link.WorkingDirectory = _dir; link.Description = "Dock, top bar and Launchpad"; link.Save(); }
        using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            k.SetValue("DisplayName", "Pier"); k.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(Exe).FileVersion); k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", _dir); string u = "\"" + Path.Combine(_dir, "Uninstall.exe") + "\" /uninstall \"/dir=" + _dir + "\"";
            k.SetValue("UninstallString", u); k.SetValue("QuietUninstallString", u + " /quiet"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", (int)(now.Where(f => File.Exists(Path.Combine(_dir, f))).Sum(f => new FileInfo(Path.Combine(_dir, f)).Length) / 1024));
        }
    }
    /// <summary>Exactly the files the installer wrote. Nothing else is ever deleted from the folder.</summary>
    static List<string> Files()
    {
        string f = Path.Combine(_dir, List); if (!File.Exists(f)) return new List<string>(); return File.ReadAllLines(f).Where(l => l.Length > 0 && !Path.IsPathRooted(l) && !l.Contains("..")).ToList();
    }
    static void Uninstall(bool settings)
    {
        if (!File.Exists(Path.Combine(_dir, List))) throw new IOException("Pier isn't installed in:\n" + _dir);
        ClosePier(); if (Installed) Start(Exe, "--restore"); // puts the taskbar and window settings back even after a crash
        var files = Files(); foreach (var f in files) { string p = Path.Combine(_dir, f); for (int i = 0; ; i++) try { File.Delete(p); break; } catch (Exception) { if (i == 20) throw; Thread.Sleep(150); } }
        foreach (var d in files.Select(f => Path.GetDirectoryName(Path.Combine(_dir, f))).Concat(new[] { _dir }).Distinct().OrderByDescending(d => d.Length)) if (Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d);
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) { var v = k.GetValue("Pier") as string; if (v != null && Inside(v.Trim('"'))) k.DeleteValue("Pier", false); }
        bool ours; using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) ours = k != null && string.Equals(k.GetValue("InstallLocation") as string, _dir, StringComparison.OrdinalIgnoreCase);
        if (ours) { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); if (File.Exists(Shortcut)) File.Delete(Shortcut); }
        string data = Path.Combine(Local, "Pier"); if (settings && Directory.Exists(data)) Directory.Delete(data, true);
    }
}

sealed class SetupForm : Form
{
    public SetupForm()
    {
        bool update = Setup.Installed; Text = "Pier Setup"; Font = new Font("Segoe UI", 10f); AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(460, 300); BackColor = Color.White; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        var icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); Icon = icon; Controls.Add(new PictureBox { Image = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("pier.png")), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(28, 28, 64, 64) });
        var title = new Label { Text = update ? "Update Pier" : "Install Pier", Font = new Font("Segoe UI Semibold", 17f), AutoSize = true, Location = new Point(106, 28) }; var text = new Label { Text = "A dock, top bar and Launchpad for Windows. It works offline and needs no administrator rights.", Bounds = new Rectangle(109, 64, 325, 44), ForeColor = Color.FromArgb(90, 95, 102) };
        var link = new CheckBox { Text = "Add Pier to the Start menu", Checked = true, AutoSize = true, Location = new Point(32, 126) }; var open = new CheckBox { Text = "Open Pier when finished", Checked = true, AutoSize = true, Location = new Point(32, 154) };
        var note = new Label { Bounds = new Rectangle(30, 184, 404, 58), ForeColor = Color.FromArgb(176, 74, 0) }; if (!Setup.HasRuntime()) { note.Text = update ? Setup.Needed : "Pier also needs Microsoft's free \".NET 10 Desktop Runtime (x64)\", which isn't on this PC. Install it before opening Pier."; open.Checked = open.Enabled = false; }
        var go = new Button { Text = update ? "Update" : "Install", Bounds = new Rectangle(236, 246, 96, 34), FlatStyle = FlatStyle.System }; var no = new Button { Text = "Cancel", Bounds = new Rectangle(340, 246, 96, 34), FlatStyle = FlatStyle.System };
        Controls.AddRange(new Control[] { title, text, link, open, note, go, no }); AcceptButton = go; CancelButton = no; using (var g = CreateGraphics()) Scale(new SizeF(g.DpiX / 96, g.DpiY / 96)); // sizes above are for 100%
        if (Setup.Stuck) go.Enabled = link.Enabled = false; no.Click += delegate { Close(); };
        go.Click += delegate
        {
            go.Enabled = no.Enabled = false; Cursor = Cursors.WaitCursor; Application.DoEvents();
            try { Setup.Install(link.Checked); } catch (Exception e) { Cursor = Cursors.Default; go.Enabled = no.Enabled = true; MessageBox.Show(this, e.Message, "Pier Setup", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            if (open.Checked) Process.Start(new ProcessStartInfo(Setup.Exe) { UseShellExecute = true }); Close();
        };
    }
}
