using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The dock with the keyboard. A shortcut key gives the dock the keyboard, like any other window, until an icon is chosen or the user goes elsewhere;
/// so no key is watched while it isn't in use. The chosen icon is magnified as if the pointer were on it, and has a frame.
/// </summary>
public sealed partial class DockWindow
{
    private bool _keys, _unhid; private Slot? _chosen; private double _aim; private IntPtr _before; private Border? _frame; private Native.POINT _rested;
    /// <summary>Does the dock have the keyboard now?</summary>
    internal bool HasKeys => _keys;

    /// <summary>Takes the keyboard, or gives it back if the dock has it.</summary>
    internal void TakeKeys()
    {
        if (_keys) { LeaveKeys(true); return; }
        if (_slots.Find(x => x.Kind == Kind.App) is not { } first) return; _unhid = _forced; if (_forced) ToggleByUser(); // hidden with a key: it is shown for as long as this takes
        _before = Native.GetForegroundWindow(); _keys = true; Native.GetCursorPos(out _rested); _app.Preview.Dismiss(); _showTimer.Stop(); _hideTimer.Stop(); _saver = Power.Read().Saver; Fade(true); if (_hidden) Slide(false);
        _app.BindKeys("dockkeys"); // the arrow keys may belong to other shortcuts, and the keys held for this one may still be down; those wait
        if (!_over) _mouse = double.NaN; Choose(first); Native.TakeKeyboard(_hwnd); if (Native.GetForegroundWindow() != _hwnd) { LeaveKeys(false); return; } Activate(); _chosen?.Stop?.Focus();
    }
    /// <param name="back">Give the keyboard to the window that had it before. Not if the user already went to another one.</param>
    private void LeaveKeys(bool back)
    {
        if (!_keys) return; _keys = false; _chosen = null; if (_art?.Frame is { } ring) ring.V.IsVisible = false; if (_frame != null) _frame.Visibility = Visibility.Collapsed; _app.BindKeys(); if (_closed) return;
        if (back) Native.SetForegroundWindow(Native.IsWindow(_before) && Native.IsWindowVisible(_before) && !Native.IsIconic(_before) ? _before : Native.FindWindowW("Progman", null));
        _over = IsMouseOver; if (_over) _mouse = Along(Mouse.GetPosition(_stage)); else { SetHover(null); Fade(false); } if (_unhid) { _unhid = false; if (!_forced) ToggleByUser(); }
        Wake(); Evaluate();
    }
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); if (e.Cancel) return; Ui.CloseOwned(_hwnd); LeaveKeys(true); } // docks are made anew, for example when a screen comes: while it is still open, or Windows chooses which window comes next
    protected override void OnDeactivated(EventArgs e) { base.OnDeactivated(e); LeaveKeys(false); }
    /// <summary>The mouse takes over once it is really moved. Icons that move under a resting pointer are reported as a movement too.</summary>
    private bool Rests() { if (!_keys) return false; Native.GetCursorPos(out var p); if (Math.Abs(p.X - _rested.X) + Math.Abs(p.Y - _rested.Y) < 6) return true; LeaveKeys(true); return false; }

    private void Choose(Slot x)
    {
        _chosen = x; _aim = x.RestX + x.RestW / 2; if (double.IsNaN(_mouse)) _mouse = _aim;
        if (_frame == null) _frame = new Border { BorderThickness = new Thickness(2), IsHitTestVisible = false }.Themed(Border.CornerRadiusProperty, "R12").Themed(Border.BorderBrushProperty, "Accent").Themed(Border.BackgroundProperty, "Hover");
        if (_art == null && _frame.Parent == null) _stage.Children.Insert(_stage.Children.IndexOf(_mirrors) + 1, _frame); _frame.Visibility = Visibility.Visible;
        SetHover(x); _hoverTimer.Stop(); _tipText.Text = x.Label; _tip.Visibility = Visibility.Visible; _tip.UpdateLayout(); if (Native.GetForegroundWindow() == _hwnd) x.Stop?.Focus(); Wake(); // the name also when names are turned off: there is no pointer to tell what it is
    }
    /// <summary>The icons are new ones, because an app was opened or closed: the same one stays chosen, or the one that took its place.</summary>
    private void ChooseAgain(Slot? was, int at)
    {
        var all = Stops(); if (all.Count == 0) { LeaveKeys(true); return; }
        Choose(all.Find(x => x == was) ?? all.Find(x => was?.App != null && x.App?.Id == was.App.Id) ?? all[Math.Clamp(at, 0, all.Count - 1)]);
    }
    private List<Slot> Stops() => _slots.Where(x => x.Kind != Kind.Separator).ToList();
    private void Step(int by) { var all = Stops(); if (_chosen != null && all.Count > 0) Choose(all[((all.IndexOf(_chosen) + by) % all.Count + all.Count) % all.Count]); }
    /// <summary>Glides to the chosen icon. True while it isn't there yet.</summary>
    private bool Glide(double dt) { if (!_keys || _mouse == _aim) return false; double d = _aim - _mouse; _mouse = Math.Abs(d) < 0.4 ? _aim : _mouse + d * (1 - Math.Exp(-dt / 0.045)); return true; }
    private void PlaceFrame(double floor)
    {
        if (!_keys || _chosen is not { } x || _frame == null) return; double size = _unit * x.S + 6; var p = Map(x.X + _gap / 2 - 3, floor - 3, size); if (_art?.Frame is { } ring) { double k = _mon.Scale; ring.V.IsVisible = true; ring.Put(p.X * k, p.Y * k, size * k, size * k, Looks.R(12).TopLeft * k); return; } _frame.Width = _frame.Height = size; Canvas.SetLeft(_frame, p.X); Canvas.SetTop(_frame, p.Y);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e); if (!_keys || _menuOpen || _chosen is not { } now) return; var k = e.Key == Key.System ? e.SystemKey : e.Key; e.Handled = true;
        var (back, on, menu) = _edge switch { "left" => (Key.Up, Key.Down, Key.Right), "right" => (Key.Up, Key.Down, Key.Left), _ => (Key.Left, Key.Right, Key.Up) };
        if (k == back) Step(-1); else if (k == on) Step(1); else if (k == menu || k == Key.Apps || k == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) ShowMenu(BuildMenu(now, null), now);
        else if (k == Key.Tab) Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
        else if (k is Key.Home or Key.End) { var all = Stops(); Choose(k == Key.Home ? all[0] : all[^1]); }
        else if (k is Key.Enter or Key.Space) { _app.Along.ByKey(); Press(now); }
        else if (k == Key.Escape) LeaveKeys(true);
        else if ((k is >= Key.D1 and <= Key.D9 ? k - Key.D1 : k is >= Key.NumPad1 and <= Key.NumPad9 ? k - Key.NumPad1 : -1) is var n and >= 0) { if (_slots.Where(x => x.Kind == Kind.App).ElementAtOrDefault(n) is { } x) { _app.Along.ByKey(); Press(x); } }
        else e.Handled = false;
    }
    /// <summary>A letter goes to the next icon whose name begins with it.</summary>
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e); if (!_keys || _menuOpen || _chosen == null || e.Text.Length == 0 || !char.IsLetter(e.Text[0])) return; e.Handled = true; var all = Stops(); int at = all.IndexOf(_chosen);
        if (Enumerable.Range(1, all.Count).Select(i => all[(at + i) % all.Count]).FirstOrDefault(x => x.Label.StartsWith(e.Text, StringComparison.CurrentCultureIgnoreCase)) is { } next) Choose(next);
    }

    /// <summary>The same as a click, with Ctrl and Shift as there. The contents of a folder open as a menu, which the arrow keys can use.</summary>
    private async void Press(Slot x)
    {
        if (x.App is { IsFolder: true } f && _app.Settings.FolderView.GetValueOrDefault(f.Id, "grid") is "grid" or "list") { Choose(x); if (_reading) return; _reading = true; string path = f.ShellPath, sort = _app.Settings.FolderSort.GetValueOrDefault(f.Id, "name"); var files = await System.Threading.Tasks.Task.Run(() => FolderWindow.Files(path, sort)); _reading = false; if (!_closed && _keys && _chosen == x) ShowMenu(FolderMenu(path, files), x); return; }
        var held = Keyboard.Modifiers; LeaveKeys(true); _ctrl = held == ModifierKeys.Control; _shift = held == ModifierKeys.Shift; Click(x); _ctrl = _shift = false; // first back to the window in use, because what is chosen may act on it
    }
    private void ShowMenu(ContextMenu m, Slot x)
    {
        var p = Map(x.X + _gap / 2, _edgeGap + Pad + DotRoom, _unit * x.S); _tip.Visibility = Visibility.Collapsed; _menuOpen = true;
        m.PlacementTarget = _stage; m.PlacementRectangle = new Rect(p.X, p.Y, _unit * x.S, _unit * x.S); m.Placement = _edge switch { "left" => PlacementMode.Right, "right" => PlacementMode.Left, _ => PlacementMode.Top };
        m.Opened += (_, _) => m.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); // opened with a key: so the first entry is chosen, and Narrator reads it
        m.Closed += (_, _) => { _menuOpen = false; if (_keys && Native.GetForegroundWindow() != _hwnd) LeaveKeys(false); else if (_keys && _chosen != null) Choose(_chosen); Evaluate(); }; m.IsOpen = true;
    }

    // ---- what Narrator is told -----------------------------------------------------------------------------

    private DockStop StopFor(Slot x) => new(() => Says(x), () => { var p = Map(x.X + _gap / 2, _edgeGap + Pad + DotRoom, _unit * x.S); return new Rect(p.X, p.Y, _unit * x.S, _unit * x.S); }, () => { var all = Stops(); return (all.IndexOf(x) + 1, all.Count); }, () => { if (_keys) Press(x); else Click(x); }, _stage);
    /// <summary>For example "Chrome, running, 3 windows".</summary>
    private string Says(Slot x)
    {
        if (x.Kind == Kind.Window) return x.Label + ", " + L.T("minimized"); if (x.App == null) return x.Label; int n = Of(x).Count;
        return Caption(x) + (x.One != null ? ", " + x.Label : "") + (n == 0 ? "" : ", " + L.T("running")) + (n > 1 ? ", " + L.T("{0} windows", n) : "") + (_alerts.Contains(x.App.Id) ? ", " + L.T("needs attention") : "");
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    /// <summary>Tells helpers only about the icons, not about the pictures and shapes they are drawn with.</summary>
    private sealed class Peer : WindowAutomationPeer
    {
        public Peer(DockWindow w) : base(w) { }
        protected override string GetNameCore() => L.T("Dock");
        protected override List<AutomationPeer> GetChildrenCore() => ((DockWindow)Owner)._slots.Where(x => x.Stop != null).Select(x => UIElementAutomationPeer.CreatePeerForElement(x.Stop!)).ToList();
    }
}

/// <summary>Stands for one icon of the dock where the keyboard and Narrator are concerned. It draws nothing.</summary>
internal sealed class DockStop : FrameworkElement
{
    private readonly Func<string> _says; private readonly Func<Rect> _where; private readonly Func<(int At, int Of)> _number; private readonly Action _press; private readonly Visual _in;
    public DockStop(Func<string> says, Func<Rect> where, Func<(int, int)> number, Action press, Visual inside) { _says = says; _where = where; _number = number; _press = press; _in = inside; Focusable = true; FocusVisualStyle = null; IsHitTestVisible = false; }
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer : FrameworkElementAutomationPeer, IInvokeProvider
    {
        private readonly DockStop _of; public Peer(DockStop of) : base(of) => _of = of;
        protected override string GetNameCore() => _of._says();
        protected override string GetClassNameCore() => "DockIcon";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override int GetPositionInSetCore() => _of._number().At;
        protected override int GetSizeOfSetCore() => _of._number().Of;
        protected override bool IsOffscreenCore() => !_of.IsVisible;
        protected override Rect GetBoundingRectangleCore() { if (PresentationSource.FromVisual(_of._in) == null) return Rect.Empty; var r = _of._where(); return new Rect(_of._in.PointToScreen(r.TopLeft), _of._in.PointToScreen(r.BottomRight)); }
        public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
        void IInvokeProvider.Invoke() => _of.Dispatcher.BeginInvoke(DispatcherPriority.Input, _of._press);
    }
}
