using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Pier;

/// <summary>One window of a layout: which app, which screen, and its place as fractions of the free screen area. Titles and documents are not kept.</summary>
public sealed class LayoutWindow { public string App { get; set; } = ""; public string Screen { get; set; } = ""; public double X { get; set; } public double Y { get; set; } public double W { get; set; } = 1; public double H { get; set; } = 1; public bool Max { get; set; } }
/// <summary>A named set of windows, the front one first. Its ID is also the name of its shortcut key.</summary>
public sealed class WindowLayout { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public List<LayoutWindow> Windows { get; set; } = new(); }

/// <summary>Saves where the open windows are, and later opens those apps and puts each window back in its place.</summary>
internal static class Layouts
{
    public const string Key = "layout:", Glyph = "\uE8A9"; private const uint Still = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x4000;
    private static int _run; // opening another layout ends the one still waiting for its apps

    public static WindowLayout? Find(Settings s, string id) => s.Layouts.Find(l => l.Id == id);

    /// <summary>Keeps the windows that can be seen now. A layout of the same name is replaced and keeps its shortcut key.</summary>
    public static bool Save(App app, string name)
    {
        name = name.Trim(); if (name.Length == 0) return false; if (name.Length > 40) name = name[..40].Trim();
        app.Tracker.Rescan(); var mons = Native.Monitors(); var stack = new List<IntPtr>(); Native.EnumWindows((h, _) => { stack.Add(h); return true; }, IntPtr.Zero); var list = new List<LayoutWindow>();
        foreach (var w in app.Tracker.Windows.Where(w => !w.Minimized && w.App.IsProgram && !app.Dropped(w.Handle)).OrderBy(w => stack.IndexOf(w.Handle)))
        {
            if (Read(w.App.Id, w.Handle, mons) is { } at) list.Add(at);
        }
        if (list.Count == 0) { Osd.Message("\uE783", L.T("No windows are open"), null); return false; }
        var s = app.Settings; if (s.Layouts.Find(l => l.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) is { } old) { old.Name = name; old.Windows = list; } else s.Layouts.Add(new WindowLayout { Id = Key + Guid.NewGuid().ToString("N")[..8], Name = name, Windows = list });
        s.Save(); Osd.Message(Glyph, L.T("Layout saved: {0}", name), null); return true;
    }
    /// <summary>Where a window is now.</summary>
    internal static LayoutWindow? Read(string id, IntPtr h, List<Native.MonitorInfo> mons)
    {
        if (mons.Find(m => m.Handle == Native.MonitorFromWindow(h, 2)) is not { } mon) return null; bool max = IsMax(h); var r = max ? Native.NormalRect(h) : Snapper.Frame(h); var a = mon.Work;
        double F(int v, int of) => Math.Round((double)v / of, 5); return new LayoutWindow { App = id, Screen = mon.Device, X = F(r.Left - a.Left, a.Width), Y = F(r.Top - a.Top, a.Height), W = F(r.Width, a.Width), H = F(r.Height, a.Height), Max = max };
    }
    public static void Remove(App app, string id) { var s = app.Settings; s.Layouts.RemoveAll(l => l.Id == id); s.Hotkeys.Remove(id); s.Aliases.Remove(id); s.Save(); app.BindKeys(); }

    private static int _open;
    /// <summary>A layout is just being opened.</summary>
    internal static bool Busy => _open > 0;
    public static async void Open(App app, WindowLayout l) { _open++; try { await Begin(app, l); } finally { _open--; } }
    private static async Task Begin(App app, WindowLayout l)
    {
        if (app.Tracker.Fullscreen) return; int run = ++_run; app.Tracker.Rescan(); var mons = Native.Monitors(); var known = app.Tracker.Windows.Select(w => w.Handle).ToHashSet(); var free = app.Tracker.Windows.Where(w => !app.Dropped(w.Handle)).ToList(); var have = new Dictionary<LayoutWindow, IntPtr>();
        foreach (var x in l.Windows) // the open windows of the same app, the nearest first
        {
            var to = Target(x, mons).Area; if (free.Where(w => w.App.Id.Equals(x.App, StringComparison.OrdinalIgnoreCase)).OrderBy(w => w.Minimized).ThenBy(w => Far(app.Place(w.Handle), to)).FirstOrDefault() is not { } w) continue;
            have[x] = w.Handle; free.Remove(w);
        }
        if (app.Settings.Stage) StageManager.Together(app, l.Windows.Select(w => w.App).Distinct(StringComparer.OrdinalIgnoreCase)); // otherwise it would put all but one app aside
        app.Quietly(() => { foreach (var w in free) if (!w.Minimized) { app.Hush(); w.PutAside(); } });
        await Task.WhenAll(have.Select(p => Put(app, p.Value, p.Key, mons))); if (run != _run) return; Order(l, have);

        var lost = new List<string>(); await Task.WhenAll(l.Windows.Where(x => !have.ContainsKey(x)).GroupBy(x => x.App, StringComparer.OrdinalIgnoreCase).Select(g => Fill(app, g.Key, g.ToList(), have, known, mons, lost, () => run == _run)));
        if (run != _run) return;
        if (have.ContainsValue(Native.GetForegroundWindow()) || Native.GetForegroundWindow() == IntPtr.Zero) Order(l, have); // unless the user went on to something else meanwhile
        if (lost.Count > 0) Osd.Message("\uE783", L.T("Couldn't open: {0}", string.Join(", ", lost)), null);
    }

    /// <summary>Opens an app as often as windows are missing. One start may bring several windows, so each is waited for before the next.</summary>
    private static async Task Fill(App app, string id, List<LayoutWindow> want, Dictionary<LayoutWindow, IntPtr> have, HashSet<IntPtr> known, List<Native.MonitorInfo> mons, List<string> lost, Func<bool> current)
    {
        if (Catalog.Find(id) is not { IsProgram: true } entry) /* a layout only ever holds programs; a file from someone else might say otherwise */ { lost.Add(Wellbeing.NameOf(id)); return; }
        for (int i = 0; i < want.Count; i++)
        {
            var h = i == 0 ? IntPtr.Zero : await Next(app, id, known, 1500); if (!current()) return;
            if (h == IntPtr.Zero) { entry.Launch(); h = await Next(app, id, known, 25000); } if (!current()) return;
            for (int again = 0; h != IntPtr.Zero; again++)
            {
                await Put(app, h, want[i], mons); await Task.Delay(900); if (!current()) return;
                if (!Native.IsWindow(h) && again < 3) { h = await Next(app, id, known, 15000); if (!current()) return; continue; } // that was only its start picture
                if (!There(h, want[i], mons)) await Put(app, h, want[i], mons); // some apps go back to their own old place once they are ready
                break;
            }
            if (h == IntPtr.Zero) { if (i == 0) lost.Add(entry.Name); return; } // an app that allows only one window
            have[want[i]] = h;
        }
    }
    /// <summary>Waits for a window of this app that wasn't there before. Windows' own events bring the news; nothing is asked repeatedly.</summary>
    private static async Task<IntPtr> Next(App app, string id, HashSet<IntPtr> known, int patience)
    {
        IntPtr Look() { foreach (var w in app.Tracker.Windows) if (w.App.Id.Equals(id, StringComparison.OrdinalIgnoreCase) && known.Add(w.Handle)) return w.Handle; return IntPtr.Zero; }
        var now = Look(); if (now != IntPtr.Zero) return now;
        var found = new TaskCompletionSource<IntPtr>(); void See() { if (!found.Task.IsCompleted && Look() is var h && h != IntPtr.Zero) found.TrySetResult(h); }
        using var end = new CancellationTokenSource(); app.Tracker.Changed += See;
        try { return await Task.WhenAny(found.Task, Task.Delay(patience, end.Token)) == found.Task ? found.Task.Result : IntPtr.Zero; }
        finally { app.Tracker.Changed -= See; end.Cancel(); }
    }

    private static bool IsMax(IntPtr h) => ((long)Native.GetWindowLongPtrW(h, Native.GWL_STYLE) & 0x01000000) != 0;
    private static double Far(Native.RECT a, Native.RECT b) => Math.Abs(a.Left + a.Right - b.Left - b.Right) + Math.Abs(a.Top + a.Bottom - b.Top - b.Bottom);
    /// <summary>The pixels a saved place covers now. If its screen isn't connected, the main one is used.</summary>
    internal static (Native.MonitorInfo Mon, Native.RECT Area) Target(LayoutWindow w, List<Native.MonitorInfo> mons)
    {
        var m = mons.Find(x => x.Device == w.Screen) ?? mons.Find(x => x.Primary) ?? mons[0]; var a = m.Work; int l = a.Left + (int)Math.Round(w.X * a.Width), t = a.Top + (int)Math.Round(w.Y * a.Height);
        return (m, new Native.RECT { Left = l, Top = t, Right = l + (int)Math.Round(w.W * a.Width), Bottom = t + (int)Math.Round(w.H * a.Height) });
    }
    internal static bool There(IntPtr h, LayoutWindow w, List<Native.MonitorInfo> mons)
    {
        var (mon, to) = Target(w, mons); if (Native.IsIconic(h) || IsMax(h) != w.Max) return false; if (w.Max) return Native.MonitorFromWindow(h, 2) == mon.Handle;
        var f = Snapper.Frame(h); return Math.Abs(f.Left - to.Left) + Math.Abs(f.Top - to.Top) + Math.Abs(f.Width - to.Width) + Math.Abs(f.Height - to.Height) < 12;
    }
    internal static async Task Put(App app, IntPtr h, LayoutWindow w, List<Native.MonitorInfo> mons)
    {
        if (There(h, w, mons)) return; var (mon, to) = Target(w, mons);
        if (Native.IsIconic(h)) { app.Hush(); Native.ShowWindowAsync(h, 4); for (int i = 0; i < 30 && Native.IsIconic(h); i++) await Task.Delay(15); }
        if (!w.Max || Native.MonitorFromWindow(h, 2) != mon.Handle) await app.Snap.Put(h, to, true, Native.MonitorFromWindow(h, 2) != mon.Handle);
        if (w.Max && !IsMax(h)) Native.ShowWindowAsync(h, 3);
    }
    /// <summary>Stacks the windows as they were, and gives the front one the keyboard.</summary>
    private static void Order(WindowLayout l, Dictionary<LayoutWindow, IntPtr> have)
    {
        var all = l.Windows.Where(have.ContainsKey).Select(x => have[x]).ToList(); if (all.Count == 0) return;
        foreach (var h in Enumerable.Reverse(all)) Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, Still); Native.SetForegroundWindow(all[0]);
    }

    /// <summary>Menu entries: each layout, and saving a new one.</summary>
    public static void Fill(ItemsControl menu, App app)
    {
        foreach (var l in app.Settings.Layouts) { string id = l.Id; var item = Ui.Item("", () => { if (Find(app.Settings, id) is { } x) Open(app, x); }); item.Header = l.Name.Replace("_", "__"); menu.Items.Add(item); }
        if (app.Settings.Layouts.Count > 0) menu.Items.Add(new Separator()); menu.Items.Add(Ui.Item("Save the windows open now…", () => Ask(app)));
    }
    public static void Ask(App app, Action? done = null) => new NameWindow("Window layout", "Name", "", "A layout with the same name is replaced. Pier remembers apps and places, not documents or tabs.", n => { if (!Save(app, n)) return false; done?.Invoke(); return true; }).Show();
}

/// <summary>Asks for one short text.</summary>
internal sealed class NameWindow : Window
{
    public NameWindow(string title, string label, string text, string note, Func<string, bool> take, int most = 40)
    {
        Title = L.T(title); Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; Ui.Centre(this); SetResourceReference(BackgroundProperty, "Panel");
        var box = new TextBox { Text = text, MaxLength = most, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 8) }; System.Windows.Automation.AutomationProperties.SetName(box, L.T(label)); var hint = Ui.Label(note, 12, "SubText"); hint.TextWrapping = TextWrapping.Wrap; hint.Margin = new Thickness(0, 0, 0, 12);
        var ok = new Button { Content = L.T("Save"), IsDefault = true, Padding = new Thickness(16, 3, 16, 3), HorizontalAlignment = HorizontalAlignment.Left }; ok.Click += (_, _) => { if (take(box.Text.Trim())) Close(); else box.Focus(); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Content = new StackPanel { Margin = new Thickness(20), Children = { Ui.Label(label), box, hint, ok } }; Loaded += (_, _) => { Activate(); box.Focus(); box.SelectAll(); };
    }
}
