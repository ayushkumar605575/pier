using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

internal static class Ui
{
    public static readonly FontFamily Glyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>The window's handle, made if needed. Windows gives a window without a size a large one, and WPF reserves a picture of that size (about 10 MB) even if it is never shown;
    /// so such a window starts with one pixel, and its owner sets the real size with SetWindowPos.</summary>
    public static IntPtr Handle(Window w)
    {
        var h = new WindowInteropHelper(w);
        if (h.Handle == IntPtr.Zero && w.SizeToContent == SizeToContent.Manual && double.IsNaN(w.Width) && double.IsNaN(w.Height)) w.Width = w.Height = 1;
        return h.EnsureHandle();
    }

    /// <summary>Opens an ordinary window in the middle of the screen with the pointer. WPF finds the middle with the main screen's scale: on a screen with another one, the title bar could be above the top edge.</summary>
    public static void Centre(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Loaded += (_, _) => Middle(); w.ContentRendered += (_, _) => Middle(); // the second one only for a change of scale that came late
        void Middle()
        {
            var h = Live(w); var at = Native.MonitorFromWindow(h, 2); if (Native.Monitors().Find(m => m.Handle == at) is not { } mon) return;
            for (int i = 0; i < 3 && Native.GetWindowRect(h, out var r); i++)
            {
                int x = mon.Work.Left + (mon.Work.Width - r.Width) / 2, y = mon.Work.Top + Math.Max(0, (mon.Work.Height - r.Height) / 2); if (r.Left == x && r.Top == y) return;
                Native.SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE | Native.SWP_NOZORDER);
            }
        }
    }

    /// <summary>A press beside a slider's thumb moves the thumb there, and from then on it follows the pointer. WPF by itself does only the first. Called once, at the start.</summary>
    public static void DragSliders() => EventManager.RegisterClassHandler(typeof(Slider), System.Windows.Input.Mouse.PreviewMouseDownEvent, new System.Windows.Input.MouseButtonEventHandler((o, e) =>
    {
        if (e.ChangedButton != System.Windows.Input.MouseButton.Left || o is not Slider { IsMoveToPointEnabled: true } s || s.Template?.FindName("PART_Track", s) is not Track { Thumb: { IsMouseOver: false } thumb }) return;
        s.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () => // once the slider has moved the thumb
        {
            if (e.MouseDevice.LeftButton != System.Windows.Input.MouseButtonState.Pressed || thumb.IsDragging) return;
            s.UpdateLayout(); thumb.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(e.MouseDevice, e.Timestamp, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        });
    }), true);

    /// <summary>Puts one of Pier's own windows in its place, topmost. On the way to a screen with another scale WPF resizes it once more, to half or double, so there it is placed again.</summary>
    public static void Put(IntPtr h, int x, int y, int w, int high, uint flags = Native.SWP_NOACTIVATE, IntPtr? after = null)
    {
        for (int i = 0; i < 2; i++) { Native.SetWindowPos(h, after ?? Native.HWND_TOPMOST, x, y, w, high, flags); if (!Native.GetWindowRect(h, out var r) || r.Left == x && r.Top == y && r.Width == w && r.Height == high) return; }
    }

    /// <summary>Draws a window that was just made as small as one pixel a few times, so that the graphics driver frees its large drawing surface before it is closed (LaunchpadWindow.Finish).</summary>
    public static async System.Threading.Tasks.Task Drain(Window w) { for (int i = 0; i < 5; i++) { w.Background = new SolidColorBrush(Color.FromRgb(0, 0, (byte)(i % 2 * 8))); await System.Threading.Tasks.Task.Delay(16); } }

    /// <summary>The held keys, with the Windows key: Keyboard.Modifiers never tells that one.</summary>
    public static System.Windows.Input.ModifierKeys Held => System.Windows.Input.Keyboard.Modifiers | (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.LWin) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.RWin) ? System.Windows.Input.ModifierKeys.Windows : 0);
    /// <summary>The window's handle, or zero once it has been closed: Handle would throw then.</summary>
    public static IntPtr Live(Window w) => new WindowInteropHelper(w).Handle;

    /// <summary>Is the pointer really within this window? WPF isn't always told that it left, for example while a pop-up closes, and IsMouseOver then stays true until the pointer comes back.</summary>
    internal static bool Pointed(IntPtr h) => Native.GetCursorPos(out var p) && Native.GetWindowRect(h, out var r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    /// <summary>True if the click being handled came from a finger or pen. Windows marks such clicks, also when it passes them on as mouse input.</summary>
    public static bool ByTouch(System.Windows.Input.MouseEventArgs e) => e.StylusDevice != null || ((long)Native.GetMessageExtraInfo() & 0xFFFFFF00) == 0xFF515700;

    public static T Themed<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }

    public static TextBlock Label(string text, double size = 13, string color = "Text") =>
        new TextBlock { Text = L.T(text), FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }.Themed(TextBlock.ForegroundProperty, color);

    public static TextBlock Glyph(string g, double size = 14) { var t = Label(g, size); t.FontFamily = Glyphs; return t; }

    /// <summary>For switches and choices. The Click event isn't enough: Narrator and other helpers change them without a click.</summary>
    public static void Switched(System.Windows.Controls.Primitives.ToggleButton b, Action<bool> act) { b.Checked += (_, _) => act(true); b.Unchecked += (_, _) => act(false); }
    public static MenuItem Item(string text, Action click, bool enabled = true, bool check = false)
    {
        var m = new MenuItem { Header = L.T(text).Replace("_", "__"), IsEnabled = enabled, IsChecked = check };
        m.Click += (_, _) => click();
        return m;
    }

    private static UIElement? _button; private static System.Func<bool>? _isOpen; private static long _shutAt;
    /// <summary>A click on the button of an open menu closes the menu on the way down. This remembers the menu, so that the way up doesn't open it again.</summary>
    public static void Opened(UIElement? button, System.Func<bool> isOpen) { _button = button; _isOpen = isOpen; _shutAt = 0; }
    public static void Shut(UIElement? button)
    {
        if (button == null || button != _button) return;
        bool over = button.IsVisible && Native.GetCursorPos(out var p) && new Rect(button.RenderSize).Contains(button.PointFromScreen(new Point(p.X, p.Y))); if (over) _shutAt = System.Environment.TickCount64; else _button = null;
    }
    public static bool JustShut(UIElement? button)
    {
        bool yes = button != null && button == _button && _isOpen?.Invoke() == false && (_shutAt == 0 /* closed, but not reported yet */ || System.Environment.TickCount64 - _shutAt < 500);
        if (yes) { _button = null; _isOpen = null; } return yes;
    }

    private static System.IntPtr _used; private static int _turn, _menus; private static readonly System.Collections.Generic.HashSet<System.IntPtr> _lent = new();
    /// <summary>
    /// The dock, the bar and the strip take the keyboard only for a menu or pop-up. The function that comes back is called when that closes, and gives the keyboard to the
    /// window that had it, unless something else has it by then. After a choice it waits: what was chosen may be bringing another window to the front.
    /// </summary>
    public static System.Action<System.Func<bool>?> Borrow(System.IntPtr own)
    {
        var now = Native.GetForegroundWindow(); if (now != own && !_lent.Contains(now)) _used = now; _lent.Add(own); int turn = ++_turn; _menus++; var used = _used; Native.SetForegroundWindow(own);
        return async chosen =>
        {
            _menus--; await Dispatcher.Yield(DispatcherPriority.Background); if (chosen?.Invoke() == true) await System.Threading.Tasks.Task.Delay(700); // a choice is reported only after the menu has closed
            if (turn != _turn || _menus > 0 || Native.GetForegroundWindow() != own || !Native.IsWindow(used) || !Native.IsWindowVisible(used) || Native.IsIconic(used) || used == Native.FindWindowW("Progman", null)) return; // the desktop would take it for a click
            Native.SetForegroundWindow(used);
        };
    }
    /// <summary>A menu or pop-up of the dock, the bar or the strip is open.</summary>
    internal static bool MenuOpen => _menus > 0;
    private static readonly System.Collections.Generic.Dictionary<System.IntPtr, System.Action> _owned = new();
    /// <summary>Notes how to close what is open on a window of Pier. WPF doesn't report a menu or pop-up as closed if its window is closed first; its timers would go on, and the keyboard would never be given back again.</summary>
    public static void Owned(System.IntPtr own, System.Action close) => _owned[own] = close;
    /// <summary>To be called before such a window closes.</summary>
    public static void CloseOwned(System.IntPtr own) { if (_owned.Remove(own, out var close)) close(); }
    /// <summary>
    /// The place of a button within its window. A pop-up opens below this and not below the button itself: WPF places it again whenever its content changes size, and by then
    /// the button may have moved, or gone to the island. Null if the button can't be seen.
    /// </summary>
    public static (UIElement Root, Rect Spot)? Place(UIElement button) =>
        button.IsVisible && Window.GetWindow(button)?.Content is UIElement root && root.IsAncestorOf(button) ? (root, button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize))) : null;
    /// <summary>For a menu that opens at the pointer. It must belong to a window on that screen: without one WPF draws it with the scale of the main screen, twice as large on a screen with 100% beside one with 200%.</summary>
    public static void AtPointer(ContextMenu m, Window owner) { m.PlacementTarget = owner.Content as UIElement; m.Placement = PlacementMode.MousePoint; }
    /// <summary>Opens a menu from a window that never takes focus, so that a click elsewhere still closes it.</summary>
    public static void Open(Window owner, ContextMenu m, UIElement? below = null)
    {
        if (JustShut(below)) return; m.Closed += (_, _) => Shut(below);
        var back = Borrow(Handle(owner)); bool chosen = false; m.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) => chosen = true), true); m.Closed += (_, _) => back(() => chosen);
        if (below != null && Place(below) is var (root, spot)) { m.PlacementTarget = root; m.PlacementRectangle = spot; m.Placement = PlacementMode.Bottom; } else AtPointer(m, owner);
        bool springs = Looks.On && Looks.Springs(((App)Application.Current).Settings); if (springs) m.Opacity = 0; /* before it opens, or it shows for a frame */ m.IsOpen = true; if (springs && m.IsOpen) Looks.Spring(() => m.IsOpen, m, Above(m)); Opened(below, () => m.IsOpen); Owned(Handle(owner), () => m.IsOpen = false);
    }

    /// <summary>It opened upwards, as over the dock.</summary>
    private static bool Above(ContextMenu m) => PresentationSource.FromVisual(m) is System.Windows.Interop.HwndSource s && Native.GetWindowRect(s.Handle, out var r) && Native.GetCursorPos(out var p) && r.Bottom <= p.Y + 2;

    /// <summary>A flat clickable area with a hover tint.</summary>
    public static Border Button(UIElement child, Action click, Thickness? pad = null, double radius = 5)
    {
        var b = new Knob(click) { Child = child, Padding = pad ?? new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(radius == 5 && Looks.On ? 8 : radius), Background = Brushes.Transparent };
        b.MouseEnter += (_, _) => { if (b.Filled) b.Opacity = 0.85; else b.SetResourceReference(Border.BackgroundProperty, "Hover"); };
        b.MouseLeave += (_, _) => { if (b.Filled) b.Opacity = 1; else b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}

/// <summary>What Ui.Button makes. A plain Border doesn't exist for Narrator; this one is a button there, with a name and a press. It costs nothing until something asks for it.</summary>
internal sealed class Knob : Border
{
    /// <summary>It has a ground of its own, which stays.</summary>
    public bool Filled;
    private readonly Action _click;
    public Knob(Action click) => _click = click;
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    /// <summary>The first words shown inside, without symbols.</summary>
    private static string Words(DependencyObject at)
    {
        if (at is TextBlock { Text.Length: > 0 } t && t.Text[0] is < '\uE000' or > '\uF8FF') return t.Text;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) if (Words(VisualTreeHelper.GetChild(at, i)) is { Length: > 0 } s) return s; return "";
    }
    private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        public Peer(Knob k) : base(k) { }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } s ? s : ((Knob)Owner).ToolTip as string ?? Words(Owner);
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        public void Invoke() { if (!IsEnabled()) throw new ElementNotEnabledException(); Owner.Dispatcher.BeginInvoke(((Knob)Owner)._click); }
    }
}
