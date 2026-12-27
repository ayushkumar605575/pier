using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Pier;

/// <summary>
/// Small live pictures of windows that stay above everything, such as a video, a call or a running job. Windows draws them, so Pier never sees what is in them,
/// and they cost Pier nothing while they stand still. The window itself has to stay open: Stage Manager leaves a pinned one alone (StageManager.Takes).
/// Which windows these are is known only while Pier runs.
/// </summary>
internal sealed class Pinned : IDisposable
{
    private readonly App _app; private readonly List<PinWindow> _all = new();
    public Pinned(App app) { _app = app; app.Tracker.Moved += Look; app.Tracker.Changed += Look; app.Tracker.MinimizedChanged += Look; }
    public bool Has(IntPtr h) => _all.Count > 0 && _all.Exists(p => p.Source.Handle == h);
    public int Count => _all.Count;
    internal IEnumerable<Native.RECT> Places(PinWindow but) => _all.Where(p => p != but).Select(p => p.At);

    public void ToggleActive() { if (_app.Tracker.Windows.FirstOrDefault(w => w.Handle == _app.Tracker.Foreground) is { Minimized: false } w) Toggle(w); else Osd.Message("\uE783", L.T("No window is active"), null); }
    public void Toggle(Win w)
    {
        if (_all.Find(p => p.Source.Handle == w.Handle) is { } there) { Remove(there); return; }
        if (_all.Count >= 6) { Osd.Message("\uE783", L.T("No more than six pictures can be pinned"), null); return; }
        var made = new PinWindow(_app, this, w); if (!made.Works) { made.Close(); Osd.Message("\uE783", L.T("Windows didn't allow this"), null); return; } _all.Add(made); made.Appear(); _app.UpdateStages();
        if (_app.Settings.PinThrough) Osd.Message("\uE840", L.T("Clicks go through the picture. The same key or menu removes it."), null);
    }
    public void Remove(PinWindow p) { if (!_all.Remove(p)) return; p.Close(); _app.UpdateStages(); _app.Used(); }
    public void Clear() { if (_all.Count == 0) return; foreach (var p in _all.ToList()) { _all.Remove(p); p.Close(); } _app.UpdateStages(); _app.Used(); }
    /// <summary>After the settings changed.</summary>
    public void Apply() { foreach (var p in _all) p.Through(_app.Settings.PinThrough); }
    /// <summary>A window may have been closed, or have another size now.</summary>
    private void Look() { if (_all.Count == 0) return; foreach (var p in _all.ToList()) if (!Native.IsWindow(p.Source.Handle) || !Native.IsWindowVisible(p.Source.Handle)) Remove(p); else p.Fit(); }
    /// <summary>The screens have changed.</summary>
    public void Screens() { foreach (var p in _all) p.InSight(); }
    public void Dispose() { _app.Tracker.Moved -= Look; _app.Tracker.Changed -= Look; _app.Tracker.MinimizedChanged -= Look; foreach (var p in _all) p.Close(); _all.Clear(); }
}

/// <summary>One of them. Drag it to move it, turn the wheel over it for its size, click it to go to the window.</summary>
internal sealed class PinWindow : Window
{
    private const double Head = 26, Least = 90;
    private readonly App _app; private readonly Pinned _owner; private readonly IntPtr _hwnd, _thumb; private IntPtr _mark; private readonly Border _head; private readonly TextBlock _title; private readonly Border _cutter;
    private Rect _cut = new(0, 0, 1, 1); private double _long; private bool _over, _through, _closed; private Native.SIZE _seen;
    public Win Source { get; }
    public bool Works => _thumb != IntPtr.Zero;
    public Native.RECT At { get { Native.GetWindowRect(_hwnd, out var r); return r; } }

    public PinWindow(App app, Pinned owner, Win w)
    {
        _app = app; _owner = owner; Source = w; _long = app.Settings.PinSize; Title = "Pier Pin"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; SetResourceReference(BackgroundProperty, "Panel");
        _title = Ui.Label("", 12); _title.VerticalAlignment = VerticalAlignment.Center; _title.Margin = new Thickness(8, 0, 4, 0);
        _cutter = Ui.Button(Ui.Glyph("\uE7A8", 11), () => { if (_cutting) Cut(false); else if (Whole) Cut(true); else Set(new Rect(0, 0, 1, 1)); }, new Thickness(6, 4, 6, 4)); var close = Ui.Button(Ui.Glyph("\uE711", 10), () => { if (_cutting) Cut(false); else _owner.Remove(this); }, new Thickness(6, 5, 6, 5));
        System.Windows.Automation.AutomationProperties.SetName(close, L.T("Remove")); var row = new DockPanel { Height = Head }; DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(_cutter, Dock.Right); row.Children.Add(close); row.Children.Add(_cutter); row.Children.Add(_title);
        _head = new Border { Child = row, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden }.Themed(Border.BackgroundProperty, "Panel"); Content = new Grid { Background = Brushes.Transparent, Children = { _head } };
        System.Windows.Automation.AutomationProperties.SetName(this, L.T("Pinned picture: {0}", w.App.Name));
        _hwnd = Ui.Handle(this); Native.MakeOverlay(_hwnd); int round = 2; Native.DwmSetWindowAttribute(_hwnd, 33, ref round, 4); // rounded corners on Windows 11
        HwndSource.FromHwnd(_hwnd).AddHook(Hook); if (Native.DwmRegisterThumbnail(_hwnd, w.Handle, out var t) == 0) _thumb = t; Told();
    }
    private void Told() { System.Windows.Automation.AutomationProperties.SetName(_cutter, L.T(_cutting ? "Cancel" : Whole ? "Cut to a part…" : "Show all of it")); _cutter.ToolTip = L.T(Whole ? "Cut to a part…" : "Show all of it"); _title.Text = _cutting ? L.T("Draw a frame around the part you need") : Source.Title; }
    private bool Whole => _cut.Width > 0.999 && _cut.Height > 0.999;

    // ---- its place and size -----------------------------------------------------------------------------------

    private static double Scale(IntPtr h) => Native.GetDpiForWindow(h) / 96.0;
    private static Native.MonitorInfo Screen(IntPtr h) { var at = Native.MonitorFromWindow(h, 2); var all = Native.Monitors(); return all.Find(m => m.Handle == at) ?? all[0]; }
    private Native.SIZE Size() { Native.DwmQueryThumbnailSourceSize(_thumb, out var s); return s.W > 0 && s.H > 0 ? s : new Native.SIZE { W = 16, H = 10 }; }
    private int _left, _top;
    /// <summary>Windows gives the size without the invisible border of a window, but counts the places in the picture from the outer edge of that border.</summary>
    private void Edge() { var h = Source.Handle; if (Native.IsIconic(h) || !Native.GetWindowRect(h, out var r)) return; var f = Snapper.Frame(h); bool without = Size().W <= f.Width + 1; _left = without ? Math.Max(0, f.Left - r.Left) : 0; _top = without ? Math.Max(0, f.Top - r.Top) : 0; }
    /// <summary>The pixels it takes, with the longer side as chosen, but never more than most of its screen.</summary>
    private (int W, int H) Pixels(double k, Native.RECT work)
    {
        var s = Size(); double w = s.W * _cut.Width, h = s.H * _cut.Height, by = _long * k / Math.Max(w, h); by = Math.Min(by, Math.Min(work.Width * 0.85 / w, work.Height * 0.85 / h)); by = Math.Max(by, 40 * k / Math.Min(w, h)); return ((int)Math.Round(Math.Min(w * by, work.Width)), (int)Math.Round(Math.Min(h * by, work.Height)));
    }
    /// <summary>First in a lower corner of the window's screen, where no strip of Stage Manager is, the next ones above.</summary>
    public void Appear()
    {
        var m = Screen(Source.Handle); var (w, h) = Pixels(m.Scale, m.Work); int gap = (int)(16 * m.Scale); bool left = _app.Settings.Stage && _app.StageSide(m, Native.Monitors()) == StageSides.Right; var others = _owner.Places(this).ToList();
        int x = left ? m.Work.Left + gap : m.Work.Right - gap - w, y = m.Work.Bottom - gap - h; bool Free(int yy) => others.All(o => x >= o.Right || x + w <= o.Left || yy >= o.Bottom || yy + h <= o.Top);
        while (!Free(y) && y > m.Work.Top) y = others.Where(o => o.Top < y + h && o.Bottom > y).Select(o => o.Top).DefaultIfEmpty(y).Min() - gap - h; if (y < m.Work.Top + gap) y = m.Work.Bottom - gap - h; // no room: on top of the first
        Ui.Put(_hwnd, x, y, w, h); Show(); Ui.Put(_hwnd, x, y, w, h); _seen = Size(); Draw(); Through(_app.Settings.PinThrough); if (Motion.Simple || !SystemParameters.ClientAreaAnimation) return;
        byte step = 0; Pacer pace = null!; pace = new Pacer(() => { step = (byte)Math.Min(255, step + 32); _fade = step; if (step == 255 || _closed) pace.Stop(); if (!_closed) Draw(); }) { Limit = Motion.Rate() }; _fade = 0; Draw(); pace.Start();
    }
    private byte _fade = 255;
    /// <summary>The window has another shape now, or its title has changed.</summary>
    public void Fit() { if (_closed || _cutting) return; if (_over) _title.Text = Source.Title; var s = Size(); if (s.W == _seen.W && s.H == _seen.H) return; _seen = s; Resize(); }
    /// <summary>Takes the size that counts now. The corner nearest to a corner of the screen stays where it is.</summary>
    private void Resize()
    {
        var m = Screen(_hwnd); var r = At; var (w, h) = Pixels(m.Scale, m.Work); bool right = r.Left + r.Right > m.Work.Left + m.Work.Right, low = r.Top + r.Bottom > m.Work.Top + m.Work.Bottom; int x = right ? r.Right - w : r.Left, y = low ? r.Bottom - h : r.Top;
        Ui.Put(_hwnd, Math.Clamp(x, m.Work.Left, Math.Max(m.Work.Left, m.Work.Right - w)), Math.Clamp(y, m.Work.Top, Math.Max(m.Work.Top, m.Work.Bottom - h)), w, h); Draw();
    }
    public void InSight() { if (!_closed && !_cutting) Resize(); }
    protected override void OnDpiChanged(DpiScale before, DpiScale now) { base.OnDpiChanged(before, now); if (_closed || _cutting) return; Dispatcher.BeginInvoke(() => { if (!_closed && !_cutting && !_moved) Resize(); else Draw(); }); }

    /// <summary>Windows puts the picture above everything that Pier draws in this window, so the line with the buttons gets its room by leaving out the upper edge of the picture. The rest stands still.</summary>
    private void Draw()
    {
        if (_closed) return; Edge(); var r = At; double k = Scale(_hwnd); var s = Size(); int head = _over || _cutting ? (int)Math.Round(Head * k) : 0; if (_cutting) { DrawCut(r, s, head); return; }
        double x = _left + _cut.X * s.W, y = _top + _cut.Y * s.H, w = _cut.Width * s.W, h = _cut.Height * s.H, up = r.Height > 0 ? h * head / r.Height : 0;
        var p = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Opacity = _fade, Visible = head < r.Height, Dest = new Native.RECT { Left = 0, Top = head, Right = r.Width, Bottom = r.Height }, Source = new Native.RECT { Left = (int)Math.Round(x), Top = (int)Math.Round(y + up), Right = (int)Math.Round(x + w), Bottom = (int)Math.Round(y + h) } }; Native.DwmUpdateThumbnailProperties(_thumb, ref p);
    }

    // ---- the pointer ------------------------------------------------------------------------------------------

    private Native.POINT _from; private Native.RECT _start; private Carried? _carried; private bool _down, _moved; private Native.POINT _press; // where in the window the button went down, from Windows' own message: the pointer may be further on by the time that is read
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Over(true); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (!_down) Over(false); }
    private void Over(bool on) { if (_over == on) return; _over = on; Told(); _head.Visibility = on || _cutting ? Visibility.Visible : Visibility.Hidden; Draw(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); if (e.Handled || Buttons(e)) return; _start = At; _from = new Native.POINT { X = _start.Left + _press.X, Y = _start.Top + _press.Y }; _down = true; _moved = false; _carried = null; _frame = Rect.Empty; CaptureMouse(); e.Handled = true;
    }
    private bool Buttons(MouseEventArgs e) { for (var o = e.OriginalSource as DependencyObject; o != null; o = VisualTreeHelper.GetParent(o)) if (o is Knob) return true; return false; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); if (!_down) return; Native.GetCursorPos(out var p); int dx = p.X - _from.X, dy = p.Y - _from.Y; if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 5) return; _moved = true; if (_cutting) { Frame(p); return; }
        (_carried ??= new Carried(_hwnd, _from, _start)).To(p, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE, false);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e); if (!_down) return; bool moved = _moved; _down = _moved = false; ReleaseMouseCapture(); if (!IsMouseOver) Over(false);
        if (_cutting) { if (moved) Take(); return; } if (moved) { Resize(); _app.Used(); } else Go();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (!_down) return; _down = _moved = false; if (!_cutting) Resize(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e); e.Handled = true; if (_cutting || _down) return; var m = Screen(_hwnd); var r = At; double now = Math.Max(r.Width, r.Height) / m.Scale; _long = Math.Clamp(now * Math.Pow(1.1, e.Delta / 120.0), Least, 2000); Resize(); _app.Used();
    }
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { base.OnMouseRightButtonUp(e); e.Handled = true; if (_cutting) Cut(false); else Menu(); }
    private void Go() { if (Native.IsWindow(Source.Handle)) _app.Restore(Source); }
    private void Menu()
    {
        var m = new ContextMenu(); m.Items.Add(Ui.Item("Go to the window", Go)); m.Items.Add(Ui.Item("Cut to a part…", () => Cut(true))); if (!Whole) m.Items.Add(Ui.Item("Show all of it", () => Set(new Rect(0, 0, 1, 1))));
        m.Items.Add(Ui.Item("Larger", () => { _long = Math.Min(2000, _long * 1.25); Resize(); })); m.Items.Add(Ui.Item("Smaller", () => { _long = Math.Max(Least, _long / 1.25); Resize(); }));
        m.Items.Add(Ui.Item("Let clicks go through the pictures", () => { _app.Settings.PinThrough = true; _app.Settings.Save(); _owner.Apply(); Osd.Message("\uE840", L.T("Clicks go through now. Turn that off in Settings > Windows."), _app.ShowSettings); }));
        m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Remove", () => _owner.Remove(this))); if (_owner.Count > 1) m.Items.Add(Ui.Item("Remove all pinned pictures", _owner.Clear)); Ui.Open(this, m);
    }

    // ---- cutting ----------------------------------------------------------------------------------------------

    private bool _cutting; private Rect _frame = Rect.Empty; private Native.RECT _before;
    /// <summary>Shows the whole window large, to draw a frame around a part of it. The part is a second picture of the same window, bright above the darker first one.</summary>
    private void Cut(bool on)
    {
        if (_cutting == on || _closed) return; _frame = Rect.Empty; if (on) { _before = At; var m = Screen(_hwnd); var s = Size(); int head = (int)Math.Round(Head * m.Scale); double by = Math.Min(1.0, Math.Min(m.Work.Width * 0.75 / s.W, (m.Work.Height * 0.8 - head) / s.H)); int w = Math.Max((int)(s.W * by), (int)(320 * m.Scale)), h = (int)(s.H * by) + head;
            _cutting = true; Native.DwmRegisterThumbnail(_hwnd, Source.Handle, out _mark); Cursor = Cursors.Cross; Ui.Put(_hwnd, m.Work.Left + (m.Work.Width - w) / 2, m.Work.Top + (m.Work.Height - h) / 2, w, h); }
        else { _cutting = false; if (_mark != IntPtr.Zero) Native.DwmUnregisterThumbnail(_mark); _mark = IntPtr.Zero; Cursor = null; _down = false; if (IsMouseCaptured) ReleaseMouseCapture(); Ui.Put(_hwnd, _before.Left, _before.Top, _before.Width, _before.Height); Resize(); /* its screen may be gone */ _over = Ui.Pointed(_hwnd); }
        _head.Visibility = _over || _cutting ? Visibility.Visible : Visibility.Hidden; Told(); Draw();
    }
    /// <summary>Where the picture is while it is being cut, in pixels of this window.</summary>
    private static Rect Picture(Native.RECT r, Native.SIZE s, int head) { double by = Math.Min((double)r.Width / s.W, (double)(r.Height - head) / s.H), w = s.W * by, h = s.H * by; return new Rect((r.Width - w) / 2, head, w, h); }
    private void Frame(Native.POINT p)
    {
        var r = At; var pic = Picture(r, Size(), (int)Math.Round(Head * Scale(_hwnd))); double X(int v) => Math.Clamp(v - r.Left, pic.Left, pic.Right); double Y(int v) => Math.Clamp(v - r.Top, pic.Top, pic.Bottom); _frame = new Rect(new Point(X(_from.X), Y(_from.Y)), new Point(X(p.X), Y(p.Y))); Draw();
    }
    private void DrawCut(Native.RECT r, Native.SIZE s, int head)
    {
        var pic = Picture(r, s, head); bool some = !_frame.IsEmpty && _frame.Width >= 1 && _frame.Height >= 1; static Native.RECT Px(Rect a) => new() { Left = (int)Math.Round(a.Left), Top = (int)Math.Round(a.Top), Right = (int)Math.Round(a.Right), Bottom = (int)Math.Round(a.Bottom) };
        var p = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Opacity = some ? (byte)90 : (byte)255, Visible = true, Dest = Px(pic), Source = new Native.RECT { Left = _left, Top = _top, Right = _left + s.W, Bottom = _top + s.H } }; Native.DwmUpdateThumbnailProperties(_thumb, ref p); if (_mark == IntPtr.Zero) return;
        var f = some ? Px(_frame) : default; double by = s.W / pic.Width; var q = new Native.THUMBPROPS { Flags = 1 | 2 | 4 | 8, Opacity = 255, Visible = some, Dest = f, Source = Px(new Rect(_left + (f.Left - pic.Left) * by, _top + (f.Top - pic.Top) * by, f.Width * by, f.Height * by)) }; Native.DwmUpdateThumbnailProperties(_mark, ref q);
    }
    /// <summary>The frame is drawn. One too small to be meant leaves things as they are.</summary>
    private void Take()
    {
        var pic = Picture(At, Size(), (int)Math.Round(Head * Scale(_hwnd))); var f = _frame; if (f.IsEmpty || f.Width < 16 || f.Height < 16) { _frame = Rect.Empty; Draw(); return; } Cut(false); Set(new Rect((f.Left - pic.Left) / pic.Width, (f.Top - pic.Top) / pic.Height, f.Width / pic.Width, f.Height / pic.Height));
    }
    private void Set(Rect cut) { _cut = cut; Told(); Resize(); _app.Used(); }

    // ---- clicks that go through -------------------------------------------------------------------------------

    /// <summary>That takes two styles together, and WPF removes one of them from a window it doesn't blend itself (as Layer.ClickThrough says).</summary>
    private const long Styles = 0x80020;
    public void Through(bool on)
    {
        if (_through == on || _closed) return; if (on && _cutting) Cut(false); _through = on; if (on) Over(false); long now = (long)Native.GetWindowLongPtrW(_hwnd, Native.GWL_EXSTYLE); Native.SetWindowLongPtrW(_hwnd, Native.GWL_EXSTYLE, new IntPtr(on ? now | Styles : now & ~Styles)); if (on) Native.SetLayeredWindowAttributes(_hwnd, 0, 255, 2); Draw();
    }
    private IntPtr Hook(IntPtr h, int m, IntPtr w, IntPtr l, ref bool done)
    {
        if (m == 0x201) _press = new Native.POINT { X = (short)((long)l & 0xFFFF), Y = (short)((long)l >> 16 & 0xFFFF) };
        if (m == 0x7C /* WM_STYLECHANGING */ && (int)(long)w == Native.GWL_EXSTYLE && _through) { System.Runtime.InteropServices.Marshal.WriteInt32(l, 4, System.Runtime.InteropServices.Marshal.ReadInt32(l, 4) | (int)Styles); done = true; } return IntPtr.Zero;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { base.OnClosing(e); if (!e.Cancel) Ui.CloseOwned(_hwnd); }
    protected override void OnClosed(EventArgs e) { _closed = true; if (_thumb != IntPtr.Zero) Native.DwmUnregisterThumbnail(_thumb); if (_mark != IntPtr.Zero) Native.DwmUnregisterThumbnail(_mark); base.OnClosed(e); }
}
