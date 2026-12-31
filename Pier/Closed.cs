using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The apps and Explorer folders that were closed last, to open them again from Launchpad. Made only while Settings.ReopenList is on, and in memory only. A window that closes no longer
/// says which folder it showed, so the folders are asked for while it is open: once when it comes, and again when its title changes. Without such a window nothing is asked at all.
/// </summary>
internal sealed class RecentlyClosed : IDisposable
{
    /// <param name="Folder">The path of a folder, or null for an app.</param>
    public sealed record Item(AppEntry App, string? Folder, DateTime At) { public string Name => Folder == null ? App.Name : Called(Folder); }
    private const int Most = 12; private static readonly string Temp = Path.GetTempPath(); private readonly App _app; private readonly List<Item> _all = new(); private readonly Dictionary<IntPtr, AppEntry> _known = new(); private Dictionary<IntPtr, List<string>> _folders = new();
    private readonly Native.WinEventProc _named; private readonly Dictionary<uint, IntPtr> _hooks = new(); private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) }; private bool _asking, _again, _closed;

    public RecentlyClosed(App app)
    {
        _app = app; _named = (_, _, h, obj, child, _, _) => { if (obj == 0 && child == 0 && _known.ContainsKey(h) && Shows(h)) { _soon.Stop(); _soon.Start(); } }; _soon.Tick += (_, _) => { _soon.Stop(); Ask(); };
        app.Tracker.Changed += Look; app.Tracker.Gone += Went; Look();
    }
    /// <summary>What isn't open again already, the last one first.</summary>
    public List<Item> Items => _all.Where(i => i.Folder == null ? _known.Values.All(a => a.Id != i.App.Id) : !_folders.Any(f => _known.ContainsKey(f.Key) && f.Value.Contains(i.Folder, StringComparer.OrdinalIgnoreCase))).ToList();
    private static bool Shows(IntPtr h) => Native.Class(h) == "CabinetWClass";

    private void Look()
    {
        foreach (var h in _known.Keys.Where(h => !Native.IsWindow(h)).ToList()) Went(h); bool fresh = false;
        foreach (var w in _app.Tracker.Windows) if (_known.TryAdd(w.Handle, w.App) && Shows(w.Handle)) fresh = true;
        Listen(); if (fresh) { _soon.Stop(); _soon.Start(); }
    }
    private void Went(IntPtr h)
    {
        if (!_known.TryGetValue(h, out var a) || Native.IsWindow(h)) return; /* only out of sight */ _known.Remove(h);
        if (_folders.Remove(h, out var its)) Shut(a, its);
        else if (a.IsProgram && a.Id != "Microsoft.Windows.Explorer" && _known.Values.All(x => x.Id != a.Id) && !(a.Exe ?? "").StartsWith(Temp, StringComparison.OrdinalIgnoreCase) /* setup programs */) Add(new Item(a, null, DateTime.Now));
    }
    private void Shut(AppEntry a, IEnumerable<string> folders) { foreach (var f in folders) if (f.Length > 0) Add(new Item(a, f, DateTime.Now)); }
    private void Add(Item i) { _all.RemoveAll(x => i.Folder == null ? x.Folder == null && x.App.Id == i.App.Id : i.Folder.Equals(x.Folder, StringComparison.OrdinalIgnoreCase)); _all.Insert(0, i); if (_all.Count > Most) _all.RemoveAt(Most); }
    /// <summary>Hears of titles from the threads of Explorer's windows only, and only while there are any.</summary>
    private void Listen()
    {
        var threads = _known.Keys.Where(Shows).Select(h => Native.GetWindowThreadProcessId(h, out _)).Where(t => t != 0).ToHashSet();
        foreach (var t in _hooks.Keys.Where(t => !threads.Contains(t)).ToList()) { Native.UnhookWinEvent(_hooks[t]); _hooks.Remove(t); }
        foreach (var t in threads) if (!_hooks.ContainsKey(t)) _hooks[t] = Native.ListenThread(0x800C, _named, t);
    }
    private async void Ask()
    {
        if (_asking) { _again = true; return; } _asking = true; Dictionary<IntPtr, List<string>>? got = null;
        try { await Shell.Aside(() => got = Read()); } catch (Exception e) when (e is COMException or TargetInvocationException or InvalidCastException or MissingMemberException) { } // Explorer is starting anew
        _asking = false; if (_closed) return; if (got != null) { foreach (var (h, was) in _folders) if (!got.ContainsKey(h) && _known.ContainsKey(h)) got[h] = was; /* closed meanwhile, and not told yet */ else if (got.TryGetValue(h, out var its) && its.Count < was.Count && _known.TryGetValue(h, out var a)) Shut(a, was.Except(its)); /* a tab was closed */ _folders = got; } if (_again) { _again = false; Ask(); }
    }
    /// <summary>The folders in Explorer's windows, the one in front in each window last, so that it is the first in the list. It has a window for each, also for its tabs.</summary>
    private static Dictionary<IntPtr, List<string>> Read()
    {
        var all = new Dictionary<IntPtr, List<string>>(); var held = new List<object>(); object? Get(object? o, string name, BindingFlags how = BindingFlags.GetProperty, params object[] a) { if (o == null) return null; var x = o.GetType().InvokeMember(name, how, null, o, a); if (x != null && Marshal.IsComObject(x)) held.Add(x); return x; }
        try
        {
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!; held.Add(shell); var windows = Get(shell, "Windows", BindingFlags.InvokeMethod); int n = Convert.ToInt32(Get(windows, "Count") ?? 0);
            for (int i = 0; i < Math.Min(n, 40); i++)
                try
                {
                    var w = Get(windows, "Item", BindingFlags.InvokeMethod, i); if (w == null) continue; var h = new IntPtr(Convert.ToInt64(Get(w, "HWND") ?? 0)); if (Get(Get(Get(Get(w, "Document"), "Folder"), "Self"), "Path") is not string path || !Path.IsPathFullyQualified(path)) path = ""; // "Home" and "This PC" aren't worth a place
                    if (!all.TryGetValue(h, out var its)) all[h] = its = new(); if (Native.Text(h).StartsWith(Called(path), StringComparison.CurrentCultureIgnoreCase)) its.Add(path); else its.Insert(0, path);
                }
                catch (Exception e) when (e is COMException or TargetInvocationException or MissingMemberException) { } // it is closing
            return all;
        }
        finally { foreach (var o in held) Marshal.ReleaseComObject(o); }
    }
    internal static string Called(string path) => Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path;
    internal void Demo(params string[] folders) { foreach (var f in folders) Add(new Item(Catalog.Find("Microsoft.Windows.Explorer")!, f, DateTime.Now)); }
    public void Dispose() { if (_closed) return; _closed = true; _soon.Stop(); _app.Tracker.Changed -= Look; _app.Tracker.Gone -= Went; foreach (var h in _hooks.Values) Native.UnhookWinEvent(h); _hooks.Clear(); }
}
