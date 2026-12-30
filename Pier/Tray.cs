using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pier;

/// <summary>An icon that a program put beside the clock of the Windows taskbar.</summary>
internal sealed class TrayItem
{
    public IntPtr Window; public uint Id, Callback, Version; public Guid Guid; public bool Hidden, Shell; public BitmapSource? Picture; public AppEntry? App; public string Tip = "";
    /// <summary>What a choice for this icon is kept under: its app, or for one of Windows' own the icon itself.</summary>
    public string Key => Shell ? "tray:" + (Guid != Guid.Empty ? Guid.ToString() : Id.ToString()) : App?.Id ?? "";
    public string Name => Shell && Tip.Length > 0 || App == null ? Tip.Split('\n')[0].Trim() : App.Name;
    public bool Visible => !Hidden && Picture != null;
    /// <summary>Until when it is news, and whether the pointer is on it just now.</summary>
    public long Until; public bool Pointed;
}

/// <summary>
/// The icons beside the clock of the Windows taskbar, for the top bar while Pier hides the taskbar. A program sends its icon to the first window with the
/// taskbar's class name, so an unseen window of that name stands in front of the real one here. It passes everything on, so the taskbar stays complete and
/// nothing has to be put back when Pier ends, however it ends. Nothing is asked repeatedly and nothing enters another program. What the icons say is
/// the user's private matter: only in memory, never in a file or a log.
/// </summary>
internal sealed class TrayIcons : IDisposable
{
    private const string Class = "Shell_TrayWnd", Band = "TaskbandHWND"; private const int Most = 100, Pause = 500, Full = 8 + 952;
    /// <summary>Windows' own icons for things the top bar shows itself: volume, network, battery, location and microphone.</summary>
    private static readonly HashSet<Guid> Shown = new[] { "73", "74", "75", "77", "82" }.Select(n => new Guid($"7820ae{n}-23e3-4229-82c1-e41cb67d5b9c")).ToHashSet();
    private static ushort _class; private static readonly Native.WindowProc Proc = (h, m, w, l) => _now is { } t && (t._own == h || t._own == IntPtr.Zero) ? t.Got(h, m, w, l) : Native.DefWindowProcW(h, m, w, l); private static TrayIcons? _now; // the class stays registered, and with it this function
    /// <summary>The window that stands in for the taskbar, or zero.</summary>
    public static IntPtr Own => _now?._own ?? IntPtr.Zero;

    private readonly App _app; private IntPtr _own, _real; private long _shown; private readonly List<TrayItem> _items = new(); private TrayItem? _pressed; private Native.POINT _at;
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(Pause) }, _over = new();
    public event Action? Changed;

    public TrayIcons(App app)
    {
        _app = app; _wait.Tick += (_, _) => Tell(); _over.Tick += (_, _) => { Last(); Tell(); }; _now = this; _real = Taskbar.Real();
        if (_class == 0) { var c = new Native.WNDCLASS { Proc = Marshal.GetFunctionPointerForDelegate(Proc), Name = Class }; _class = Native.RegisterClassW(ref c); }
        // Layered and never given a content, so it stays unseen even if some program shows "the taskbar".
        _own = Native.CreateWindowExW((uint)(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) | 0x80000, Class, "", 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); if (_own == IntPtr.Zero) return;
        if (_real != IntPtr.Zero && Native.GetWindowRect(_real, out var r)) Native.SetWindowPos(_own, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER); // some programs open beside the taskbar
        Join(); Call();
    }
    /// <summary>Says to all programs what Explorer says when it has restarted, so they send their icons again.</summary>
    private void Call() { if (_own != IntPtr.Zero) Native.PostMessageW(new IntPtr(0xFFFF), Native.RegisterWindowMessageW("TaskbarCreated"), _own, IntPtr.Zero); }
    private bool _renewing;
    /// <summary>Explorer restarted. Its new taskbar stood in front at first, so icons that came just then are missing here.</summary>
    public async void Renew() { if (_renewing) return; _renewing = true; await System.Threading.Tasks.Task.Delay(3000); _renewing = false; if (_own == IntPtr.Zero) return; Join(); Call(); }
    /// <summary>The taskbar has just come up.</summary>
    public static void Ahead() => _now?.First();
    /// <summary>Was it this class that said so, and not Explorer?</summary>
    public bool Said(IntPtr w) => w == _own && w != IntPtr.Zero;

    /// <summary>Stands before the real taskbar, which comes to the front now and then, and names the same window for progress and badges as that one does.</summary>
    public void Join() { First(); Clean(); if (!Native.IsWindow(_real)) _real = Taskbar.Real(); var band = _real == IntPtr.Zero ? IntPtr.Zero : Native.GetPropW(_real, Band); if (band != IntPtr.Zero && band != Native.GetPropW(_own, Band)) Native.SetPropW(_own, Band, band); }
    public void First() { if (_own != IntPtr.Zero && Native.FindWindowW(Class, null) != _own) Native.SetWindowPos(_own, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE); }

    public IEnumerable<TrayItem> Items => _items.Where(x => x.Visible).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase);
    /// <summary>Where the user wants an icon: "bar", "news" for the bar while it has something new, or "" for the list only. Icons without a choice of their own follow the one for all others.</summary>
    public string Where(TrayItem x) => _app.Settings.TrayInBar.Contains(x.Key) ? "bar" : _app.Settings.TrayPlaces.TryGetValue(x.Key, out var own) ? own : _app.Settings.TrayOthers;
    public void Choose(TrayItem x, string where) { var s = _app.Settings; s.TrayInBar.Remove(x.Key); s.TrayPlaces.Remove(x.Key); if (where == "bar") s.TrayInBar.Add(x.Key); else if (where != s.TrayOthers) s.TrayPlaces[x.Key] = where; x.Until = 0; s.Save(); Tell(); }
    /// <summary>Those in the bar. The ones that are there only for a while come first: the bar grows to the left, so nothing else moves.</summary>
    public List<TrayItem> InBar() { var all = Items.ToList(); long now = Environment.TickCount64; return all.Where(x => (x.Pointed || x.Until > now) && Where(x) == "news").Concat(all.Where(x => Where(x) == "bar")).ToList(); }
    private const int Stays = 20000;
    /// <summary>An icon has something new. It stays in the bar for twenty seconds after the last change. One timer waits for the next of them to go.</summary>
    private void News(TrayItem x) { x.Until = Environment.TickCount64 + Stays; if (!_over.IsEnabled) Last(); }
    private void Last() { _over.Stop(); long now = Environment.TickCount64; if (_items.Where(x => x.Until > now).Select(x => x.Until).DefaultIfEmpty(0).Min() is > 0 and var next) { _over.Interval = TimeSpan.FromMilliseconds(next - now + 20); _over.Start(); } }
    /// <summary>The pointer came to an icon in the bar, or left it: it doesn't go away under it.</summary>
    public void Point(TrayItem x, bool on) { if (x.Pointed == on) return; x.Pointed = on; if (!on && x.Until > 0) { x.Until = Math.Max(x.Until, Environment.TickCount64 + 2000); Last(); } }
    /// <summary>Many programs send the same picture again and again.</summary>
    internal static bool Same(BitmapSource? a, BitmapSource? b)
    {
        if (a == null || b == null) return a == b; if (a.PixelWidth != b.PixelWidth || a.PixelHeight != b.PixelHeight || a.Format != b.Format) return false; int row = (a.PixelWidth * a.Format.BitsPerPixel + 7) / 8; byte[] x = new byte[row * a.PixelHeight], y = new byte[x.Length]; a.CopyPixels(x, row, 0); b.CopyPixels(y, row, 0); return x.AsSpan().SequenceEqual(y);
    }
    /// <summary>Forgets icons whose program has ended without taking them away.</summary>
    public void Clean() { if (_items.RemoveAll(x => !Native.IsWindow(x.Window)) > 0) Tell(); }
    private void Tell() { _wait.Stop(); _shown = Environment.TickCount64; Changed?.Invoke(); }
    /// <summary>However often a program changes its icon, the bar is drawn at most twice a second.</summary>
    private void Soon() { if (!_wait.IsEnabled) { long gone = Environment.TickCount64 - _shown; _wait.Interval = TimeSpan.FromMilliseconds(Math.Clamp(Pause - gone, 20, Pause)); _wait.Start(); } }

    // ---- what programs send --------------------------------------------------------------------------------

    private IntPtr Got(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        bool data = m == 0x4A && l != IntPtr.Zero; if (!data && m is not (0x111 or 0x112 or >= 0x400 and < 0xC000)) return Native.DefWindowProcW(h, m, w, l); // registered messages go to all windows, so the taskbar gets them itself
        var c = data ? Marshal.PtrToStructure<Native.COPYDATA>(l) : default; long kind = (long)c.Kind;
        if (data && kind == 3 && Place(c) is { } at) return at;
        if (!Native.IsWindow(_real)) _real = Taskbar.Real(); IntPtr r = IntPtr.Zero; if (data && kind == 0 && Ours(c, w, l) is { } done) return done; if (_real != IntPtr.Zero) Native.SendMessageTimeoutW(_real, m, w, l, 2, 2000, out r);
        return data && kind == 1 && c.Size >= Full && c.Data != IntPtr.Zero && Read(c.Data) ? new IntPtr(1) : r;
    }
    /// <summary>
    /// Pier itself asks the taskbar to keep room free (SHAppBarMessage). To a window of its own program Windows sends a plain address instead of shared memory, which Explorer can't read,
    /// so the room would never be kept. Here it goes on as shared memory made for Explorer, and the answer comes back the same way. Requests of other programs are shared already.
    /// </summary>
    private IntPtr? Ours(Native.COPYDATA c, IntPtr w, IntPtr l)
    {
        const int Shared = 48, Owner = 56, Size = 40; if (c.Size < 64 || c.Data == IntPtr.Zero || _real == IntPtr.Zero) return null; var mine = Marshal.ReadIntPtr(c.Data, Shared); if (mine == IntPtr.Zero) return null;
        Native.GetWindowThreadProcessId(new IntPtr(Marshal.ReadInt32(c.Data, 4)), out var asks); if (asks != Environment.ProcessId) return null; // the window that wants the room
        int me = Marshal.ReadInt32(c.Data, Owner); Native.GetWindowThreadProcessId(_real, out var shell); var from = Native.SHLockShared(mine, (uint)me); if (from == IntPtr.Zero) return null;
        var theirs = Native.SHAllocShared(from, Size, shell); if (theirs == IntPtr.Zero) { Native.SHUnlockShared(from); return null; }
        try
        {
            Marshal.WriteIntPtr(c.Data, Shared, theirs); Marshal.WriteInt32(c.Data, Owner, (int)shell); Native.SendMessageTimeoutW(_real, 0x4A, w, l, 2, 2000, out var r);
            var back = Native.SHLockShared(theirs, shell); if (back != IntPtr.Zero) { for (int i = 0; i < Size; i += 4) Marshal.WriteInt32(from, i, Marshal.ReadInt32(back, i)); Native.SHUnlockShared(back); }
            return r;
        }
        finally { Marshal.WriteIntPtr(c.Data, Shared, mine); Marshal.WriteInt32(c.Data, Owner, me); Native.SHFreeShared(theirs, shell); Native.SHUnlockShared(from); }
    }
    /// <summary>Takes note of an icon. True if it was new here: the taskbar may say no, because it knows it from before.</summary>
    private bool Read(IntPtr d)
    {
        int what = Marshal.ReadInt32(d, 4); if (what is not (0 or 1 or 2 or 4)) return false; var n = d + 8; int I(int at) => Marshal.ReadInt32(n, at);
        var window = new IntPtr(I(4)); uint id = (uint)I(8), flags = (uint)I(12); var guid = (flags & 0x20) != 0 ? Marshal.PtrToStructure<Guid>(n + 936) : Guid.Empty; if (Shown.Contains(guid)) return false;
        var x = _items.Find(i => guid != Guid.Empty ? i.Guid == guid : i.Guid == Guid.Empty && i.Window == window && i.Id == id);
        if (what == 2) { if (x != null) { _items.Remove(x); Soon(); } return false; }
        if (what == 4) { if (x != null) x.Version = (uint)I(800); return false; }
        bool fresh = x == null; if (x == null)
        {
            if (_items.Count >= Most) Clean(); if (_items.Count >= Most || !Native.IsWindow(window)) return false; Native.GetWindowThreadProcessId(window, out var pid); // an icon that is only changed counts too: its program may not have heard the call, because it runs as administrator
            var exe = Native.ExePath(pid); _items.Add(x = new TrayItem { Id = id, Guid = guid, Shell = Path.GetFileName(exe ?? "").Equals("explorer.exe", StringComparison.OrdinalIgnoreCase), App = Catalog.Match(Native.PackagedId(pid), exe) });
        }
        bool seen = x.Visible, news = false; if (window != IntPtr.Zero) x.Window = window; if (fresh || guid != Guid.Empty) x.Id = id;
        if ((flags & 1) != 0) x.Callback = (uint)I(16);
        bool waits = !fresh && Where(x) == "news";
        if ((flags & 2) != 0) { var had = x.Picture; x.Picture = Badges.Picture(new IntPtr(I(20)), 256); news = true; if (waits && !Same(had, x.Picture)) News(x); } // read now: the program may delete it afterwards
        if ((flags & 4) != 0 && Text(n + 24, 128) is var tip && tip != x.Tip) { x.Tip = tip; news = true; }
        if ((flags & 8) != 0 && (I(284) & 1) != 0) x.Hidden = (I(280) & 1) != 0;
        if (waits && ((flags & 0x10) != 0 && Marshal.ReadInt16(n, 288) != 0 || !seen && x.Visible)) { News(x); news = true; } // a message of its own, or it was hidden until now
        if (seen != x.Visible || news && x.Visible) Soon(); return fresh && what == 0;
    }
    private static string Text(IntPtr at, int most) { string s = Marshal.PtrToStringUni(at, most); int end = s.IndexOf('\0'); return (end < 0 ? s : s[..end]).Replace("\r", "").Trim(); }
    /// <summary>A program asks where its icon is, to open something beside it: there where it was clicked. The answer comes in two halves, the corner and the size.</summary>
    private IntPtr? Place(Native.COPYDATA c)
    {
        if (_pressed is not { } x || c.Size < 36 || c.Data == IntPtr.Zero) return null; int from = c.Size >= 40 ? 16 : 12; // after the size, 64-bit programs leave a gap
        var guid = Marshal.PtrToStructure<Guid>(c.Data + from + 8); if (guid != Guid.Empty ? guid != x.Guid : new IntPtr(Marshal.ReadInt32(c.Data, from)) != x.Window || (uint)Marshal.ReadInt32(c.Data, from + 4) != x.Id) return null;
        return Marshal.ReadInt32(c.Data, 4) == 1 ? Pair(_at.X - 12, _at.Y - 12) : Pair(24, 24);
    }
    private static IntPtr Pair(int low, int high) => new(unchecked((int)((uint)(ushort)low | (uint)(ushort)high << 16)));

    // ---- what the user does --------------------------------------------------------------------------------

    public enum Click { Left, Double, Right, Middle, Key, MenuKey }
    /// <summary>Tells the program about a click, in the way it asked for. It then opens its window or its menu itself.</summary>
    public void Press(TrayItem x, Click how)
    {
        if (!Native.IsWindow(x.Window)) { Clean(); return; } if (x.Callback == 0 || !Native.Reachable(x.Window)) { Taskbar.Peek(); return; } // it runs as administrator: only the taskbar itself reaches it
        Native.GetCursorPos(out _at); _pressed = x; Native.GetWindowThreadProcessId(x.Window, out var pid); Native.AllowSetForegroundWindow(pid); // otherwise its menu wouldn't close again
        bool modern = x.Version >= 3; void Send(params int[] all) { foreach (int m in all) if (x.Version >= 4) Native.PostMessageW(x.Window, x.Callback, Pair(_at.X, _at.Y), Pair(m, (int)x.Id)); else Native.PostMessageW(x.Window, x.Callback, new IntPtr(x.Id), new IntPtr(m)); }
        Send(0x200); switch (how)
        {
            case Click.Left: Send(0x201, 0x202); if (modern) Send(0x400); break;
            case Click.Double: Send(0x203, 0x202); break;
            case Click.Middle: Send(0x207, 0x208); break;
            case Click.Key: if (modern) Send(0x401); else Send(0x201, 0x202, 0x203, 0x202); break; // older ones often answer only a double click
            default: if (modern && how == Click.MenuKey) Send(0x7B); else { Send(0x204, 0x205); if (modern) Send(0x7B); } break;
        }
    }

    public void Dispose() { _wait.Stop(); _over.Stop(); if (_own != IntPtr.Zero) Native.DestroyWindow(_own); _own = IntPtr.Zero; if (_now == this) _now = null; _items.Clear(); }
}

/// <summary>One tray icon to click, in the bar or as a line of the list.</summary>
internal sealed class TraySpot : Border
{
    private bool _twice; private readonly Action<TrayIcons.Click> _press;
    public TraySpot(string name, Action<TrayIcons.Click> press)
    {
        _press = press; Background = Brushes.Transparent; CornerRadius = new CornerRadius(5); AutomationProperties.SetName(this, name); FocusVisualStyle = null;
        void Mark() { if (IsMouseOver || IsKeyboardFocused) SetResourceReference(BackgroundProperty, "Hover"); else Background = Brushes.Transparent; }
        MouseEnter += (_, _) => Mark(); MouseLeave += (_, _) => Mark(); IsKeyboardFocusedChanged += (_, _) => Mark();
    }
    protected override void OnMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) _twice = e.ClickCount == 2; e.Handled = true; }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.Handled) return; e.Handled = true; if (e.ChangedButton == MouseButton.Left) { bool twice = _twice; _twice = false; _press(twice ? TrayIcons.Click.Double : TrayIcons.Click.Left); } else if (e.ChangedButton == MouseButton.Right) _press(TrayIcons.Click.Right); else if (e.ChangedButton == MouseButton.Middle) _press(TrayIcons.Click.Middle);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true;
        if (key is Key.Enter or Key.Space) _press(TrayIcons.Click.Key); else if (key == Key.Apps || key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) _press(TrayIcons.Click.MenuKey);
        else if (key is Key.Down or Key.Up) MoveFocus(new TraversalRequest(key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous)); else e.Handled = false;
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public Peer(TraySpot s) : base(s) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() => Owner.Dispatcher.BeginInvoke(() => ((TraySpot)Owner)._press(TrayIcons.Click.Left));
    }
}

public sealed partial class TopBarWindow
{
    private readonly StackPanel _pinned = new() { Orientation = Orientation.Horizontal }; private readonly List<(TrayItem Item, Image Picture, TraySpot Spot)> _spots = new(); private Border? _arrow;
    private System.Windows.Controls.Primitives.Popup? _trayList; private Action? _fillList;

    /// <summary>The arrow, and before it the icons that the user wants in the bar itself.</summary>
    private void AddTray()
    {
        if (!_app.Settings.HideTaskbar) return; Put("tray", _pinned); // otherwise they are on the taskbar
        Put("tray", _arrow = Named(Ui.Button(Ui.Glyph("\uE70E", 10), () => { if (_app.Tray == null) Taskbar.Peek(); else TrayList(false); }), L.T("Show the tray icons"))); if (_app.Tray != null) ((TextBlock)_arrow.Child).Text = "\uE70D"; ShowTray();
    }
    private static Image TrayPicture(double size) { var p = new Image { Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center }; RenderOptions.SetBitmapScalingMode(p, BitmapScalingMode.HighQuality); return p; }
    private static void Say(FrameworkElement at, TrayItem x) { string tip = x.Tip.Length > 0 ? x.Tip : x.Name; if (at.ToolTip as string != tip) at.ToolTip = tip; }
    internal void ShowTray()
    {
        var want = _app.Tray?.InBar() ?? new List<TrayItem>();
        if (!want.SequenceEqual(_spots.Select(s => s.Item)))
        {
            foreach (var (gone, _, _) in _spots) if (!want.Contains(gone)) gone.Pointed = false; _spots.Clear(); _pinned.Children.Clear();
            foreach (var x in want) { var pic = TrayPicture(16); var spot = new TraySpot(x.Name, how => _app.Tray?.Press(x, how)) { Child = pic, Padding = new Thickness(6, 2, 6, 2) }; spot.MouseEnter += (_, _) => _app.Tray?.Point(x, true); spot.MouseLeave += (_, _) => _app.Tray?.Point(x, false); _pinned.Children.Add(spot); _spots.Add((x, pic, spot)); }
        }
        foreach (var (x, pic, spot) in _spots) { if (pic.Source != x.Picture) pic.Source = x.Picture; Say(spot, x); }
        _fillList?.Invoke();
    }

    /// <summary>The list of all tray icons. Called again, it closes.</summary>
    internal void TrayList(bool byKey)
    {
        if (_trayList?.IsOpen == true) { _trayList.IsOpen = false; return; } if (_app.Tray is not { } tray || _arrow == null) return; tray.Clean();
        var rows = new StackPanel(); var lines = new Dictionary<TrayItem, (Image Picture, TextBlock Name, TextBlock Tip, TraySpot Spot)>(); List<TrayItem> now = new();
        var body = new StackPanel { Width = 290, Focusable = true, FocusVisualStyle = null, Background = Brushes.Transparent }; void Shut() { if (_trayList != null) _trayList.IsOpen = false; }
        async void Press(TrayItem x, TrayIcons.Click how)
        {
            if (how is TrayIcons.Click.Left) { tray.Press(x, how); var mine = _trayList; await System.Threading.Tasks.Task.Delay(450); if (_trayList == mine) Shut(); return; } // a second click may follow: some programs want two
            Shut(); tray.Press(x, how);
        }
        void Fill()
        {
            var all = tray.Items.ToList(); var at = lines.FirstOrDefault(x => x.Value.Spot.IsKeyboardFocused).Key; bool inside = rows.IsKeyboardFocusWithin;
            if (!all.SequenceEqual(now) || rows.Children.Count == 0)
            {
                now = all; rows.Children.Clear(); lines.Clear(); if (all.Count == 0) { var none = Ui.Label("No app shows an icon now", 12, "SubText"); none.Margin = new Thickness(7, 5, 7, 5); rows.Children.Add(none); }
                foreach (var x in all)
                {
                    var pic = TrayPicture(18); pic.Margin = new Thickness(0, 0, 10, 0); var name = Ui.Label("", 13); name.Text = x.Name; var tip = Ui.Label("", 11, "SubText"); var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, tip } };
                    var (sign, does, next) = tray.Where(x) switch { "bar" => ("\uEA8F", "Show in the top bar only when it changes", "news"), "news" => ("\uE77A", "Take out of the top bar", ""), _ => ("\uE718", "Keep in the top bar", "bar") }; // the button shows what a click does
                    var glyph = Ui.Glyph(sign, 12); if (next != "bar") glyph.Themed(TextBlock.ForegroundProperty, "Accent"); var pin = Named(Ui.Button(glyph, () => { now = new(); tray.Choose(x, next); }, new Thickness(7, 5, 7, 5)), L.T(does) + ": " + x.Name); pin.ToolTip = L.T(does);
                    var row = new DockPanel(); DockPanel.SetDock(pin, Dock.Right); DockPanel.SetDock(pic, Dock.Left); row.Children.Add(pin); row.Children.Add(pic); row.Children.Add(text);
                    var spot = new TraySpot(x.Name, how => Press(x, how)) { Child = row, Padding = new Thickness(7, 4, 3, 4), MinHeight = 34, Focusable = true }; rows.Children.Add(spot); lines[x] = (pic, name, tip, spot);
                }
                if (inside) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(at != null && lines.TryGetValue(at, out var line) ? line.Spot : body)); // the line that had the keyboard is a new one now
            }
            foreach (var (x, line) in lines)
            {
                if (line.Picture.Source != x.Picture) line.Picture.Source = x.Picture; string more = x.Tip.Replace('\n', ' '); if (more.Equals(x.Name, StringComparison.CurrentCultureIgnoreCase)) more = "";
                Set(line.Tip, more); line.Tip.Visibility = more.Length > 0 ? Visibility.Visible : Visibility.Collapsed; line.Tip.ToolTip = more.Length > 36 ? x.Tip : null; // what doesn't fit
            }
        }
        Fill(); _fillList = Fill; var icon = Ui.Glyph("\uE75B", 13); icon.Width = 28;
        var bar = new TraySpot(L.T("Show the Windows taskbar"), _ => { Shut(); Taskbar.Peek(); }) { Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, Ui.Label("Show the Windows taskbar") } }, Padding = new Thickness(7, 6, 7, 6), Focusable = true };
        foreach (var part in new UIElement[] { new ScrollViewer { Content = rows, MaxHeight = Math.Max(200, _mon.Work.Height / _mon.Scale * 0.6), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6) }.Themed(Border.BackgroundProperty, "Line"), bar }) body.Children.Add(part);
        KeyboardNavigation.SetDirectionalNavigation(body, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetTabNavigation(body, KeyboardNavigationMode.Cycle); body.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Shut(); } };
        var pop = Popup(_arrow, body); if (pop == null) { _fillList = null; return; } _trayList = pop; pop.Closed += (_, _) => { if (_trayList == pop) { _trayList = null; _fillList = null; } };
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(!byKey ? body : now.Count > 0 && lines.TryGetValue(now[0], out var first) ? first.Spot : bar)); // Esc works after a click, too
    }
}
