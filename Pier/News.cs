using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Pier;

/// <summary>
/// Other apps' notifications, for the island. Only if the user turned it on. They are read on this PC, kept in memory while they are unread, and never
/// written anywhere or sent. Windows doesn't tell a program like Pier about a new one, but it notes the time of each app's last one in the registry, and
/// tells Pier when that changes; so nothing is asked repeatedly. Do Not Disturb is noticed in the same way.
/// </summary>
internal sealed class News : IDisposable
{
    internal sealed record Item(uint Id, string App, string Name, string Title, string Text, DateTime At)
    {
        /// <summary>The app in the Start menu that sent it.</summary>
        public AppEntry? Entry => App.Length > 0 ? Catalog.Match(App, null) : null;
    }
    private const int Most = 20; // Windows keeps no more of one app either
    private const string Cloud = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current";
    private readonly App _app; private readonly Action _changed; private readonly Action<Item> _arrived; private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _soon = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private Watch? _new, _calm; private HashSet<uint>? _known; private bool _reading, _again, _closed, _allowed;

    /// <summary>Those not looked at yet, the newest first.</summary>
    public List<Item> Items { get; } = new();
    /// <summary>How many came since the user last looked; the list keeps only the newest.</summary>
    public int Count { get; private set; }
    /// <summary>Do Not Disturb is on in Windows.</summary>
    public bool Quiet { get; private set; }

    public News(App app, Action changed, Action<Item> arrived) { _app = app; _changed = changed; _arrived = arrived; _soon.Tick += (_, _) => { _soon.Stop(); Read(); }; _until.Tick += (_, _) => Apply(); Start(); }
    private async void Start()
    {
        _allowed = await Ask(); if (_closed || !_allowed) return;
        _new = new Watch(() => Registry.CurrentUser.OpenSubKey(Banners.Root), _ui, () => { if (!_soon.IsEnabled) _soon.Start(); });
        _calm = new Watch(Quieter, _ui, () => { bool was = Quiet; Quiet = IsQuiet(); if (was == Quiet) return; Apply(); _changed(); });
        Quiet = IsQuiet(); _app.Tracker.ForegroundChanged += Front; Apply(); Read(); _changed();
    }
    public static bool Allowed { get { try { return UserNotificationListener.Current.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed; } catch (Exception e) when (Odd(e)) { return false; } } }
    /// <summary>Windows asks the user the first time, or not at all, depending on its version.</summary>
    private static async Task<bool> Ask() { try { return Allowed || await UserNotificationListener.Current.RequestAccessAsync() == UserNotificationListenerAccessStatus.Allowed; } catch (Exception e) when (Odd(e)) { return false; } }
    private static bool Odd(Exception e) => Player.Odd(e) || e is System.Security.SecurityException or TypeLoadException;

    /// <summary>Windows' own pop-ups: away while the island shows the same. With Do Not Disturb on, Windows holds them back itself and lets through what the user chose there.</summary>
    public void Apply()
    {
        if (_closed || !_allowed) return; var s = _app.Settings; var now = DateTime.UtcNow; bool over = false; foreach (var a in s.NotifyMuted.Where(m => m.Value <= now).Select(m => m.Key).ToList()) over |= s.NotifyMuted.Remove(a); if (over) s.Save();
        if ((s.NotifyAlone || s.NotifyMuted.Count > 0) && !Quiet) Banners.Take(s); else Banners.Restore(s);
        _until.Stop(); var next = s.NotifyMuted.Values.DefaultIfEmpty(DateTime.MaxValue).Min(); if (next < now.AddDays(20)) { _until.Interval = next - now + TimeSpan.FromSeconds(1); _until.Start(); } // one wake-up, when the first of them ends
    }
    private readonly DispatcherTimer _until = new(DispatcherPriority.Background);
    /// <summary>Nothing of this app comes up until then, here or from Windows. It stays in Windows' own list.</summary>
    public void Mute(Item i, DateTime until)
    {
        if (i.App.Length == 0) return; _app.Settings.NotifyMuted[i.App] = until; _app.Settings.Save(); int gone = Items.RemoveAll(x => x.App == i.App); Count = Items.Count == 0 ? 0 : Math.Max(Items.Count, Count - gone); Apply(); _changed();
        Osd.Message("\uE7ED", until.Year == 9999 ? L.T("{0} is muted. You can change that in Settings > Island.", i.Name) : L.T("{0} is muted until {1}", i.Name).Replace("{1}", until.ToLocalTime() is var t && t.Date == DateTime.Today ? t.ToString("t") : t.ToString("ddd") + " " + t.ToString("t")), null);
    }

    // ---- reading -------------------------------------------------------------------------------------------

    private async void Read()
    {
        if (_reading) { _again = true; return; } _reading = true; var known = _known; var got = await Task.Run(() => Fetch(known)); _reading = false; if (_closed) return; if (_again) { _again = false; _soon.Start(); }
        if (got is not { } g) return; bool first = _known == null; _known = g.Ids; int gone = Items.RemoveAll(i => !g.Ids.Contains(i.Id)); bool change = gone > 0; if (change && g.Ids.Count < Most) Count = Items.Count == 0 ? 0 : Math.Max(Items.Count, Count - gone); // dismissed in Windows, not pushed out by newer ones
        if (first) return; var s = _app.Settings; Item? show = null; bool other = false;
        foreach (var i in g.Fresh.OrderBy(i => i.At))
        {
            if (s.NotifySkip.Contains(i.App)) continue; if (s.NotifyMuted.TryGetValue(i.App, out var until) && until > DateTime.UtcNow) { other |= !s.SavedBanners.ContainsKey(i.App); continue; } bool hushed = Quiet || Banners.Off(s, i.App); other |= !s.SavedBanners.ContainsKey(i.App);
            if (Items.RemoveAll(x => x.App == i.App && x.Title == i.Title && x.Text == i.Text) > 0) hushed = true; else if (hushed || !InFront(i)) Count++; // the same again
            if (hushed || !InFront(i)) { Items.Insert(0, i); change = true; } if (!hushed) show = i;
        }
        if (Items.Count > Most) Items.RemoveRange(Most, Items.Count - Most); if (other) Apply(); // an app that never sent one before
        if (show != null) _arrived(show); if (change) _changed();
    }
    private static (HashSet<uint> Ids, List<Item> Fresh)? Fetch(HashSet<uint>? known)
    {
        try
        {
            var ids = new HashSet<uint>(); var fresh = new List<Item>();
            foreach (var n in UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast).AsTask().GetAwaiter().GetResult()) { ids.Add(n.Id); if (known != null && !known.Contains(n.Id) && Parse(n) is { } i) fresh.Add(i); }
            return (ids, fresh);
        }
        catch (Exception e) when (Odd(e)) { return null; }
    }
    private static Item? Parse(UserNotification n)
    {
        try
        {
            string app = "", name = ""; try { app = n.AppInfo?.AppUserModelId ?? ""; name = n.AppInfo?.DisplayInfo.DisplayName ?? ""; } catch (Exception e) when (Odd(e)) { } // an app that has just been removed
            var lines = n.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => Signals.Plain(t.Text ?? "")).Where(t => t.Length > 0).ToList(); if (lines is not { Count: > 0 }) return null;
            return new Item(n.Id, app, Signals.Plain(name), lines[0], string.Join("  ", lines.Skip(1)), n.CreationTime.LocalDateTime);
        }
        catch (Exception e) when (Odd(e)) { return null; }
    }

    // ---- what the user does --------------------------------------------------------------------------------

    private bool InFront(Item i) => _app.Tracker.ActiveApp is { } a && i.Entry?.Id == a.Id;
    private void Front() { if (Items.Count == 0) return; int gone = Items.RemoveAll(InFront); if (gone > 0) { Count = Math.Max(0, Math.Min(Count - gone, Count)); if (Items.Count == 0) Count = 0; _changed(); } }
    /// <summary>Brings the app forward, or starts it. What a click on the notification itself would open stays with Windows, which doesn't tell.</summary>
    public void Open(Item i)
    {
        var a = i.Entry; if (a == null) Centre(); else if (_app.Tracker.ByUse().Find(w => w.App.Id == a.Id) is { } w) _app.Restore(w); else a.Launch(); Drop(i);
    }
    /// <summary>Windows' own list, with the buttons that some notifications have.</summary>
    public static void Centre() => Shell.Open("ms-actioncenter:");
    public void Drop(Item i) { if (Items.Remove(i)) { Count = Items.Count == 0 ? 0 : Math.Max(Items.Count, Count - 1); _changed(); } }
    /// <summary>The user has looked at them. Windows keeps them in its own list.</summary>
    public void Seen() { if (Count == 0 && Items.Count == 0) return; Items.Clear(); Count = 0; _changed(); }

    // ---- Do Not Disturb ------------------------------------------------------------------------------------

    private static RegistryKey? Quieter()
    {
        using var all = Registry.CurrentUser.OpenSubKey(Cloud); var name = all?.GetSubKeyNames().FirstOrDefault(n => n.EndsWith(".quiethourssettings", StringComparison.OrdinalIgnoreCase)); if (name == null) return null;
        using var one = all!.OpenSubKey(name); return one?.GetSubKeyNames().FirstOrDefault() is { } inner ? one.OpenSubKey(inner) : null;
    }
    /// <summary>Windows notes the profile by name: everything comes through, only the most important, or only alarms.</summary>
    internal static bool IsQuiet()
    {
        try
        {
            using var k = Quieter(); if (k?.GetValue("Data") is not byte[] d) return false; string s = new(d.Where(b => b != 0).Select(b => (char)b).ToArray()); const string mark = "QuietHoursProfile."; int at = s.IndexOf(mark, StringComparison.OrdinalIgnoreCase);
            return at >= 0 && !s.AsSpan(at + mark.Length).StartsWith("Unrestricted", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (Odd(e)) { return false; }
    }

    /// <summary>Waits for Windows to say that something under a registry key changed.</summary>
    internal sealed class Watch : IDisposable
    {
        private readonly Func<RegistryKey?> _open; private RegistryKey? _key; private readonly AutoResetEvent _signal = new(false); private readonly RegisteredWaitHandle _wait; private bool _closed;
        public Watch(Func<RegistryKey?> open, Dispatcher ui, Action changed) { _open = open; Arm(); _wait = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => ui.BeginInvoke(() => { if (_closed) return; Arm(); changed(); }), null, -1, false); }
        private void Arm() { for (int i = 0; i < 2; i++) { try { _key ??= _open(); } catch (Exception e) when (Odd(e)) { } if (_key == null || Native.RegNotifyChangeKeyValue(_key.Handle.DangerousGetHandle(), true, 0x10000005, _signal.SafeWaitHandle.DangerousGetHandle(), true) == 0) return; _key.Dispose(); _key = null; } } // a key that was made anew is opened again
        public void Dispose() { _closed = true; _wait.Unregister(null); _key?.Dispose(); _signal.Dispose(); }
    }
    public void Dispose() { if (_closed) return; _closed = true; _soon.Stop(); _until.Stop(); _new?.Dispose(); _calm?.Dispose(); _app.Tracker.ForegroundChanged -= Front; Items.Clear(); Banners.Restore(_app.Settings); }
}

/// <summary>
/// Windows' setting "Show notification banners" of each app. It is turned off while the island shows notifications, and put back afterwards. The user's
/// values are kept in Settings.SavedBanners: 1, or -1 where there was none. An app whose banners the user turned off isn't touched.
/// </summary>
internal static class Banners
{
    internal const string Root = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings"; private const string Value = "ShowBanner";
    private static bool Odd(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException;
    private static RegistryKey? Key(string app, bool write) => Registry.CurrentUser.OpenSubKey(Root + "\\" + app, write);

    /// <summary>Every app that has sent a notification, with the time of the last one. An ID may contain backslashes, and is then several keys deep.</summary>
    public static List<(string App, long At)> Apps()
    {
        var all = new List<(string, long)>(); try { using var root = Registry.CurrentUser.OpenSubKey(Root); if (root != null) Look(root, "", 0); } catch (Exception e) when (Odd(e)) { } return all;
        void Look(RegistryKey k, string path, int deep)
        {
            foreach (var n in k.GetSubKeyNames()) { using var sub = k.OpenSubKey(n); if (sub == null) continue; if (sub.GetValue("LastNotificationAddedTime") is long at) all.Add((path + n, at)); if (deep < 8) Look(sub, path + n + "\\", deep + 1); }
        }
    }
    /// <summary>The user turned this app's pop-ups off in Windows.</summary>
    public static bool Off(Settings s, string app) { if (app.Length == 0 || s.SavedBanners.ContainsKey(app)) return false; try { using var k = Key(app, false); return k?.GetValue(Value) is 0; } catch (Exception e) when (Odd(e)) { return false; } }

    public static void Take(Settings s)
    {
        bool Hold(string a) => s.NotifyMuted.ContainsKey(a) || s.NotifyAlone && !s.NotifySkip.Contains(a); var back = s.SavedBanners.Keys.Where(a => !Hold(a)).ToList(); foreach (var a in back) { Put(a, s.SavedBanners[a]); s.SavedBanners.Remove(a); }
        var add = new List<string>(); foreach (var (a, _) in Apps()) if (!s.SavedBanners.ContainsKey(a) && Hold(a)) try { using var k = Key(a, false); if (k?.GetValue(Value) is 0) continue; s.SavedBanners[a] = k?.GetValue(Value) is int ? 1 : -1; add.Add(a); } catch (Exception e) when (Odd(e)) { }
        if (add.Count + back.Count > 0) s.Save(); /* written first, so a crash can be undone */ foreach (var a in add) try { using var k = Key(a, true); k?.SetValue(Value, 0, RegistryValueKind.DWord); } catch (Exception e) when (Odd(e)) { }
    }
    public static void Restore(Settings s) { if (s.SavedBanners.Count == 0) return; foreach (var (a, was) in s.SavedBanners) Put(a, was); s.SavedBanners.Clear(); s.Save(); }
    private static void Put(string app, int was) { try { using var k = Key(app, true); if (k?.GetValue(Value) is not 0) return; if (was < 0) k.DeleteValue(Value, false); else k.SetValue(Value, was, RegistryValueKind.DWord); } catch (Exception e) when (Odd(e)) { } }
}

internal sealed partial class IslandWindow
{
    private const string Bell = "\uEA8F", Hush = "\uE708";
    private static string Number(int n) => n > 99 ? "99+" : n.ToString();
    private static async void Face(Image im, News.Item i, double scale)
    {
        if (im.Tag as string == i.App) return; im.Tag = i.App; im.Source = null; if (i.Entry is not { } a) return; string app = i.App; var img = await Icons.GetAsync(a.ShellPath, a.Name, (int)Math.Ceiling(im.Width * scale)); if (im.Tag as string == app) im.Source = img;
    }
    private static Grid Portrait(out Image im, double size) { im = new Image { Width = size, Height = size }; var none = Ui.Glyph(Bell, size * 0.7); none.HorizontalAlignment = HorizontalAlignment.Center; none.Opacity = 0.35; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); return new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Children = { none, im } }; }

    /// <summary>One that has just arrived.</summary>
    private View Fresh()
    {
        var face = Portrait(out var im, 26); var title = Line(13, 330); title.FontWeight = FontWeights.SemiBold; var from = Line(11.5, 330, "SubText"); var text = Line(12.5, 330); text.TextWrapping = TextWrapping.Wrap; text.MaxHeight = 34; text.LineHeight = 16.5; text.Margin = new Thickness(0, 2, 0, 0); News.Item? had = null; var code = CodeButton(() => _state.Now?.From); code.Margin = new Thickness(14, 0, -6, 0);
        return new View { Enter = new(face, from, title, text, code), Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 9, 20, 11), Children = { face, new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { from, title, text } }, code } }, Fill = () =>
        {
            if (_state.Now?.From is not { } i) return; if (had != i) { had = i; Offer(code, i); code.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); title.MaxWidth = from.MaxWidth = text.MaxWidth = code.Visibility == Visibility.Visible ? Math.Clamp(372 - code.DesiredSize.Width, 150, 250) : 330; /* the button is wider in some languages */ } Face(im, i, _mon.Scale * 1.0); Set(title, i.Title); Set(from, i.Name); from.Visibility = i.Name.Length > 0 && i.Name != i.Title ? Visibility.Visible : Visibility.Collapsed; Set(text, _app.Settings.NotifyText ? i.Text : ""); text.Visibility = text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        } };
    }
    /// <summary>"Copy 482913". With the texts of notifications turned off, it doesn't say the code either.</summary>
    private Border CodeButton(Func<News.Item?> which)
    {
        var words = Line(12.5, 150); words.FontWeight = FontWeights.SemiBold; var b = Ui.Button(new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Glyph("\uE8C8", 12), words } }, () => { if (which() is { } i) _state.CopyCode(i); }, new Thickness(11, 7, 12, 7), 14); words.Margin = new Thickness(7, 0, 0, 1); b.VerticalAlignment = VerticalAlignment.Center; b.HorizontalAlignment = HorizontalAlignment.Left; b.Tag = words;
        b.BorderThickness = new Thickness(1); b.SetResourceReference(Border.BorderBrushProperty, "Track"); return Full(b, true, words, (TextBlock)((StackPanel)b.Child).Children[0]);
    }
    private void Offer(Border b, News.Item i) { string? code = _state.Code(i); b.Visibility = code != null ? Visibility.Visible : Visibility.Collapsed; if (code == null) return; string say = _app.Settings.NotifyText ? L.T("Copy {0}", code) : L.T("Copy the code"); ((TextBlock)b.Tag).Text = say; AutomationProperties.SetName(b, say); }
    private View Waiting()
    {
        var icon = Ui.Glyph("", 12); var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), icon, text), Fill = () => { bool quiet = _state.Quiet; int n = _state.Unread; Set(icon, quiet ? Hush : Bell); icon.Foreground = quiet ? Violet : Blue; Set(text, n > 0 ? Number(n) : ""); text.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; } };
    }
    private View WaitingOpen()
    {
        const double Long = 350; var icon = Ui.Glyph("", 14); icon.Margin = new Thickness(8, 0, 9, 0); var head = Line(13.5, 190); head.FontWeight = FontWeights.SemiBold; var many = Line(12, 130, "SubText"); many.Margin = new Thickness(8, 0, 0, 0); many.HorizontalAlignment = HorizontalAlignment.Left;
        var clear = Do("\uE74D", 12, "Clear", () => _state.News?.Seen()); var top = new DockPanel { Margin = new Thickness(0, 0, 0, 2) }; DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(clear, Dock.Right); DockPanel.SetDock(head, Dock.Left); top.Children.Add(icon); top.Children.Add(clear); top.Children.Add(head); top.Children.Add(many);
        var rows = new StackPanel(); var more = Ui.Label("", 12, "SubText"); var rest = Ui.Button(more, News.Centre, new Thickness(8, 5, 8, 5), 10); rest.HorizontalAlignment = HorizontalAlignment.Center; string had = "";
        return new View { Root = new StackPanel { Width = Long, Margin = new Thickness(12, 9, 12, 8), Children = { top, rows, rest } }, Fill = () =>
        {
            bool quiet = _state.Quiet; int n = _state.Unread; Set(icon, quiet ? Hush : Bell); icon.Foreground = quiet ? Violet : Blue; Set(head, L.T(quiet ? "Do Not Disturb" : "Notifications")); Set(many, n > 0 ? quiet ? L.T("{0} silent", n) : Number(n) : ""); clear.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            var all = _state.Waiting.Take(4).ToList(); string now = string.Join("|", all.Select(i => i.Id)); if (now != had) { had = now; rows.Children.Clear(); foreach (var i in all) rows.Children.Add(One(i)); }
            int left = _state.Waiting.Count - all.Count; rest.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed; Set(more, L.T("{0} more in Windows", left));
        } };
        UIElement One(News.Item i)
        {
            var face = Portrait(out var im, 24); face.Margin = new Thickness(0, 0, 11, 0); Face(im, i, _mon.Scale); var title = Line(13, 222); title.FontWeight = FontWeights.SemiBold; title.Text = i.Title; var from = Line(11.5, 222, "SubText"); from.Text = i.Name.Length > 0 ? $"{i.Name}  ·  {i.At:t}" : i.At.ToString("t");
            var words = new StackPanel { Children = { from, title } }; if (_app.Settings.NotifyText && i.Text.Length > 0) { var text = Line(12.5, 222); text.Text = i.Text; words.Children.Add(text); }
            var code = CodeButton(() => i); Offer(code, i); code.Margin = new Thickness(43, 0, 0, 5);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { face, words } }; var open = Ui.Button(line, () => _state.News?.Open(i), new Thickness(8, 6, 8, 6), 12); open.Width = Long - 66; open.HorizontalAlignment = HorizontalAlignment.Left; AutomationProperties.SetName(open, $"{i.Name}: {i.Title}"); open.MouseRightButtonUp += (_, e) => { e.Handled = true; Hushing(i); };
            var shut = Do("\uE711", 10, "Hide", () => _state.News?.Drop(i)); shut.HorizontalAlignment = HorizontalAlignment.Right; shut.VerticalAlignment = VerticalAlignment.Center; var hush = Do("\uE7ED", 12, "Mute this app…", () => Hushing(i)); hush.ToolTip = L.T("Mute this app…"); hush.HorizontalAlignment = HorizontalAlignment.Right; hush.VerticalAlignment = VerticalAlignment.Center; hush.Margin = new Thickness(0, 0, 32, 0); hush.Visibility = i.App.Length > 0 ? Visibility.Visible : Visibility.Hidden; var both = new Grid { Children = { open, hush, shut } }; return code.Visibility == Visibility.Visible ? new StackPanel { Children = { both, code } } : both;
        }
    }
    /// <summary>For how long an app is muted. The island stays open while the menu is.</summary>
    private void Hushing(News.Item i) { if (i.App.Length == 0) return; var m = _menu = new ContextMenu(); foreach (var x in Hushes(i)) m.Items.Add(x); Ui.Open(this, m); }
    private IEnumerable<MenuItem> Hushes(News.Item i)
    {
        void Do(DateTime until) { _state.Dismiss(); _state.News?.Mute(i, until); } string name = i.Name.Length > 0 ? i.Name : L.T("This app");
        yield return Ui.Item(L.T("Mute {0} for an hour", name), () => Do(DateTime.UtcNow.AddHours(1))); yield return Ui.Item(L.T("Mute {0} until tomorrow morning", name), () => Do(DateTime.Today.AddDays(1).AddHours(6).ToUniversalTime())); yield return Ui.Item(L.T("Always mute {0}", name), () => Do(DateTime.MaxValue));
    }
    private static readonly Brush Violet = Ink("#FF9D8CFF");
}
