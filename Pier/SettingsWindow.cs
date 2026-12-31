using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Pier;

public sealed partial class SettingsWindow : Window
{
    public static readonly (string, string)[] DockModes = { ("overlay", "Float over windows"), ("smart", "Hide when a window covers it"), ("autohide", "Hide until I point at the edge"), ("desktop", "Show only on the desktop"), ("reserve", "Keep windows clear of it") };
    private readonly App _app; private bool _ready; private StackPanel _page = null!; private StackPanel? _card; private readonly ScrollViewer _scroll; private readonly TextBlock _title = Ui.Label("", 22); private readonly List<(string Name, RadioButton Tab, StackPanel Page, Action Fill)> _pages = new();
    private Settings S => _pretend ?? _app.Settings; // _pretend: only while the words for the search are gathered (SettingsSearch.cs)

    public SettingsWindow(App app)
    {
        _app = app; Title = L.T("Pier settings"); Width = 800; Height = 640; MinWidth = 640; MinHeight = 420; Ui.Centre(this); SetResourceReference(BackgroundProperty, "Page");
        var tabs = new StackPanel { Width = 176, Margin = new Thickness(12, 14, 12, 12), Children = { FindBox() } }; var side = new Border { Child = new ScrollViewer { Content = tabs, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } /* for a low window */, BorderThickness = new Thickness(0, 0, 1, 0) }.Themed(Border.BorderBrushProperty, "Line").Themed(Border.BackgroundProperty, "Card");
        _title.FontWeight = FontWeights.SemiBold; _title.Margin = new Thickness(30, 20, 30, 12); _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var root = new DockPanel(); DockPanel.SetDock(side, Dock.Left); var top = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(_steps, Dock.Right); top.Children.Add(_steps); top.Children.Add(_title); root.Children.Add(side); root.Children.Add(top); root.Children.Add(_scroll); Content = root;
        void Page(string name, string glyph, Action fill)
        {
            var page = new StackPanel { Margin = new Thickness(28, 0, 24, 24), MaxWidth = 720 }; int i = _pages.Count;
            var tab = new RadioButton { Content = L.T(name), Tag = glyph, GroupName = "pages", FontSize = 13, Style = (Style)FindResource("Nav") }; tab.Checked += (_, _) => Open(i); tab.Click += (_, _) => { if (_find.Text.Length > 0) _find.Text = ""; /* back from the results, also to the page that was open */ }; tabs.Children.Add(tab); _pages.Add((name, tab, page, fill));
        }
        Page("Dock", "\uE75B", DockPage); Page("Windows", "\uE737", WindowsPage); Page("Stage Manager", "\uE7C4", StagePage); Page("Top bar", "\uE8FD", BarPage); Page("Island", "\uEC11", IslandPage); Page("Launchpad", "\uF0E2", LaunchpadPage); Page("Clipboard", "\uF0E3", ClipPage); Page("Look", "\uE790", LookPage); Page("Shortcuts", "\uE765", ShortcutsPage); Page("Screen time", "\uE9D9", ScreenTimePage); Page("Wellbeing", Wellbeing.Glyph, WellbeingPage); Page("Scenes", Scenes.Glyph, ScenesPage); Page("Profiles", "\uE77B", ProfilesPage); Page("General", "\uE713", GeneralPage);
        SourceInitialized += (_, _) => Frame(); Activated += (_, _) => Frame(); Closed += (_, _) => _app.ChooseKeys(false); Steps(); Open(0);
    }
    /// <summary>Windows draws the title bar; this only tells it dark or light.</summary>
    private void Frame() { int dark = Theme.Dark ? 1 : 0; Native.DwmSetWindowAttribute(Ui.Handle(this), 20, ref dark, 4); }
    internal void Open(string name) => Open(_pages.FindIndex(p => p.Name == name));
    internal int PageCount => _pages.Count;
    /// <summary>A page is made when it is first opened.</summary>
    internal void Open(int i)
    {
        if (_pages[i].Tab.IsChecked != true) { _pages[i].Tab.IsChecked = true; return; } // comes back here
        _open = i; ShowPage();
    }
    private void ShowPage()
    {
        int i = _open; var page = _pages[i].Page; bool times = _pages[i].Fill == ScreenTimePage; if (_scroll.Content == page && !times) return; if (times) page.Children.Clear(); // what it shows has gone on since
        if (page.Children.Count == 0) { _ready = false; Again(page, _pages[i].Fill); _ready = true; }
        _scroll.Content = page; _scroll.ScrollToTop(); _title.Text = L.T(_pages[i].Name);
    }

    // ---- controls ------------------------------------------------------------------------------------------

    private void Changed() { if (_ready) _app.ApplySettings(); }
    /// <summary>Adds a line to the current card, starting a card if there is none.</summary>
    private void Line(FrameworkElement e)
    {
        if (_card == null) { _card = new StackPanel(); _page.Children.Add(new Border { Child = _card, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6) }.Themed(Border.CornerRadiusProperty, "R10").Themed(Border.BackgroundProperty, "Card").Themed(Border.BorderBrushProperty, "Line")); }
        else _card.Children.Add(new Border { Height = 1, Margin = new Thickness(16, 0, 0, 0) }.Themed(Border.BackgroundProperty, "Line"));
        _card.Children.Add(e);
    }
    private string _under0 = ""; // the last heading on the page that is being filled
    private void Head(string t) { _under0 = L.T(t); Listed(t, head: true); _card = null; var l = Ui.Label(t, 13.5); l.FontWeight = FontWeights.SemiBold; l.Margin = new Thickness(4, _page.Children.Count == 0 ? 0 : 16, 0, 8); _page.Children.Add(l); }
    private void Note(string t) { Listed(t, isLong: true); _card = null; var l = Ui.Label(t, 12, "SubText"); l.TextWrapping = TextWrapping.Wrap; l.Margin = new Thickness(6, 2, 6, 8); _page.Children.Add(l); }
    private void Row(string t, FrameworkElement c, string more = "", FrameworkElement? back = null)
    {
        Listed(t, more); c.PreviewMouseDown += (_, _) => Touch(L.T(t)); c.GotKeyboardFocus += (_, _) => Touch(L.T(t));
        var l = Ui.Label(t); l.TextWrapping = TextWrapping.Wrap; l.Margin = new Thickness(0, 0, 16, 0); c.VerticalAlignment = VerticalAlignment.Center; var g = new DockPanel { Margin = new Thickness(16, 8, 14, 8), MinHeight = 28 }; System.Windows.Automation.AutomationProperties.SetName(c, L.T(t));
        DockPanel.SetDock(c, Dock.Right); g.Children.Add(c); if (back != null) { DockPanel.SetDock(back, Dock.Right); g.Children.Add(back); } g.Children.Add(l); Line(g);
    }
    // "from" is what the page wrote for the value, so that its standard is found (Past.cs).
    /// <param name="film">A moving picture that shows it (Films.cs).</param>
    private void Check(string t, bool v, Action<bool> set, Action? then = null, string film = "", [CallerArgumentExpression(nameof(v))] string from = "")
    {
        var c = new CheckBox { IsChecked = v }; Action look = () => { }; var back = Standard(from) is bool std ? Back(t, L.T(std ? "On" : "Off"), () => c.IsChecked == std, () => c.IsChecked = std, out look) : null;
        Ui.Switched(c, on => { Touch(L.T(t)); look(); set(on); (then ?? Changed)(); }); if (film.Length > 0 && !_listing) { var both = new StackPanel { Orientation = Orientation.Horizontal, Children = { FilmSign(film, t) } }; if (back != null) both.Children.Add(back); back = both; } Row(t, c, "", back);
    }
    private void Slide(string t, double min, double max, double step, double v, Action<double> set, Action? then = null, [CallerArgumentExpression(nameof(v))] string from = "")
    {
        string Show(double x) => step < 1 ? x.ToString("0.0#") : x.ToString("0"); var c = new Slider { Width = 180, Minimum = min, Maximum = max, TickFrequency = step, SmallChange = step, LargeChange = step, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true, Value = v }; var n = Ui.Label(Show(v), 12, "SubText"); n.Width = 40; n.TextAlignment = TextAlignment.Right;
        Action look = () => { }; double? std = Standard(from) switch { double d => d, int i => i, _ => null }; var back = std is { } s ? Back(t, Show(s), () => Math.Abs(c.Value - s) < step / 2, () => c.Value = s, out look) : null;
        c.ValueChanged += (_, _) => { Touch(L.T(t)); look(); set(c.Value); n.Text = Show(c.Value); (then ?? Changed)(); }; System.Windows.Automation.AutomationProperties.SetName(c, L.T(t)); Row(t, new StackPanel { Orientation = Orientation.Horizontal, Children = { c, n } }, "", back);
    }
    private void Pick(string t, (string Key, string Name)[] all, string v, Action<string> set, Action? then = null, string? standard = null, [CallerArgumentExpression(nameof(v))] string from = "")
    {
        var c = new ComboBox { MinWidth = 230, MaxWidth = 330, ItemsSource = all.Select(a => L.T(a.Name)).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(all, a => a.Key == v)) };
        Action look = () => { }; int std = (standard ?? Standard(from) as string) is { } key ? Array.FindIndex(all, a => a.Key == key) : -1; var back = std >= 0 ? Back(t, L.T(all[std].Name), () => c.SelectedIndex == std, () => c.SelectedIndex = std, out look) : null;
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) { Touch(L.T(t)); look(); set(all[c.SelectedIndex].Key); (then ?? Changed)(); } }; Row(t, c, _listing ? string.Join(" ", all.Select(a => L.T(a.Name))) : "", back);
    }
    private void Colours(string t, (string Key, string Name)[] all, string v, Action<string> set)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, name) in all)
        {
            var b = new RadioButton { GroupName = "colour", Style = (Style)FindResource("Swatch"), IsChecked = key == v, ToolTip = L.T(name), Tag = key == "windows" ? "\uE7F4" : key == Looks.Wall ? "\uEB9F" : "", Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key.StartsWith('#') ? key : key is "windows" or Looks.Wall ? "#FF6B7078" : Looks.On ? Looks.Built(Theme.Dark) : Theme.Dark ? "#FF4C9BFF" : "#FF0A66D8")) };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T(name)); Ui.Switched(b, on => { if (!on) return; set(key); Changed(); }); row.Children.Add(b);
        }
        Row(t, row);
    }
    private void Text(string t, string v, Action<string> set, [CallerArgumentExpression(nameof(v))] string from = "")
    {
        var c = new TextBox { Width = 230, Text = v }; Action look = () => { }; void Take() { if (c.Text != v) { Touch(L.T(t)); v = c.Text; look(); set(v); Changed(); } } var back = Standard(from) is string std ? Back(t, std.Length > 0 ? std : L.T("Empty"), () => v == std, () => { c.Text = std; Take(); }, out look) : null; c.LostFocus += (_, _) => Take(); Row(t, c, "", back);
    }
    private Button Push(string t, Action a) { Listed(t); var b = new Button { Content = L.T(t), Style = (Style)FindResource("RowButton") }; b.Click += (_, _) => { Touch(L.T(t)); a(); }; Line(b); return b; }

    // ---- pages ---------------------------------------------------------------------------------------------

    private static readonly (string, string)[] Where = { ("main", "The main screen"), ("all", "Every screen"), ("used", "The screen in use") };
    private const string Along = "With \"The screen in use\" it goes along with you: to the screen of the window you work in, or where you click the empty desktop. It waits while you use it, and never covers a full-screen app. Windows says nothing of a click on the desktop if that was in front already.";
    private void DockPage()
    {
        Pick("Behaviour", DockModes, S.DockMode, v => S.DockMode = v); Check("Hide the dock and Stage Manager while the active window is maximized", S.HideMaximized, v => S.HideMaximized = v);
        Pick("Position", new[] { ("bottom", "Bottom"), ("left", "Left"), ("right", "Right") }, S.DockEdge, v => S.DockEdge = v);
        Check("Hide the Windows taskbar while Pier runs", S.HideTaskbar, v => S.HideTaskbar = v); Check("Put the taskbar back even if Pier is ended by force", S.Guard, v => S.Guard = v); Note("For this, a tiny second program sleeps beside Pier. It takes about 6 MB of memory and no processor time, and ends together with Pier.");
        Slide("Wait before a hidden dock appears", 0, 1000, 100, S.ShowDelay, v => S.ShowDelay = v); Check("Show minimized windows as pictures in the dock", S.MinimizedInDock, v => S.MinimizedInDock = v);
        Head("Icons");
        Slide("Icon size", 24, 96, 4, S.IconSize, v => S.IconSize = v); Slide("Magnification", 1, 2.2, 0.1, S.Magnify, v => S.Magnify = v); Slide("Space between icons", 0, 30, 2, S.Spacing, v => S.Spacing = v); Slide("Distance from the screen edge", 0, 40, 2, S.EdgeGap, v => S.EdgeGap = v);
        Check("Lock icons in place", S.LockIcons, v => S.LockIcons = v); Check("Show names", S.Labels, v => S.Labels = v); Check("Show a dot under running apps", S.Dots, v => S.Dots = v); Check("A paler dot for apps that still run without a window", S.DotsBehind, v => S.DotsBehind = v); Note("Many apps go on after their window is closed, for example to receive messages. A right-click on the icon then offers \"Stop running\", and Pier asks first. It knows only apps of which it has seen a window, and one that isn't pinned leaves the dock as before."); Check("Show running apps that aren't pinned", S.ShowRunning, v => S.ShowRunning = v);
        Check("Show the progress and badges of programs on their icons", S.TaskBadges, v => S.TaskBadges = v); Note("Works while Pier hides the Windows taskbar. Programs that were open before Pier show them after their next start.");
        Check("Say when an app doesn't respond, and offer to end it", S.HangNotices, v => S.HangNotices = v); Check("Question mark on an app whose dialog waits behind other windows", S.DialogSigns, v => S.DialogSigns = v); Note("A right-click on the icon of a frozen app then offers \"End this app\". Pier asks every time before it ends one, because unsaved work in it is lost. A click on an icon with a question mark brings the dialog to the front.");
        Check("Bounce icons when apps open or need attention", S.Bounce, v => S.Bounce = v); Check("List recent files in right-click menus", S.RecentFiles, v => S.RecentFiles = v);
        if (S.HiddenApps.Count > 0) { Button b = null!; b = Push(L.T("Show {0} hidden apps again", S.HiddenApps.Count), () => { S.HiddenApps.Clear(); b.IsEnabled = false; Changed(); }); }
        Check("One icon for each window instead of one for each app", S.DockEach, v => S.DockEach = v);
        if (Native.Monitors().Count > 1 || S.DockWhere != "main" || S.DockOwn)
        {
            var page = _page; void Then() { Changed(); Again(page, DockPage); } Head("Several screens"); Pick("Show the dock on", Where, S.DockWhere, v => S.DockWhere = v, Then);
            if (S.DockWhere == "all")
            {
                Check("Each dock shows only the windows of its own screen", S.DockOwn, v => S.DockOwn = v, Then);
                if (S.DockOwn) { Pick("An app that is open only on another screen", new[] { ("go", "Go to its window"), ("new", "Open a new window here") }, S.DockElsewhere, v => S.DockElsewhere = v); Note("This is about a click on its icon. Shift+click always opens a new window."); }
            }
            else if (S.DockWhere == "used") Note(Along);
        }
        Pick("Middle-click on an icon", new[] { ("", "Open a new window"), ("close", "Close the window used last"), ("minimize", "Minimize its windows") }, S.IconMiddle, v => S.IconMiddle = v, S.Save); Note("Shift with a middle-click always opens a new window. An app that isn't open is started.");
        Head("Empty part of the dock"); Check("Turn the mouse wheel there for the volume", S.DockWheel, v => S.DockWheel = v); Pick("Double-click", Acts(), S.DockDouble, v => S.DockDouble = v); Pick("Middle-click", Acts(), S.DockMiddle, v => S.DockMiddle = v); Note("The empty part is both ends of the dock and the space around separators.");
        Head("Appearance");
        Check("Blur what is behind the dock and top bar", S.Glass, v => S.Glass = v); Check("Put every icon on a matching tile", S.Tiles, v => S.Tiles = v); Slide("Background strength", 0.05, 1, 0.05, S.DockOpacity, v => S.DockOpacity = v); Check("Reflect icons in the dock (bottom position)", S.Reflection, v => S.Reflection = v); Check("Fade the dock when not in use", S.IdleFade, v => S.IdleFade = v);
        Note("Right-click an empty part of the dock to add folders, files, separators, a calendar and more. You can also drag files onto it.");
    }
    private static string ScreenName(Display d) => d.BuiltIn ? L.T("Built-in screen") : d.Name.Length > 0 ? d.Name : L.T("External monitor");
    /// <summary>Where the windows of single apps open. A rule counts from the next window on, so nothing has to be drawn again.</summary>
    private void AppRules()
    {
        var page = _page; void Redo() { S.Save(); Again(page, WindowsPage); } Head("Rules for single apps");
        Note("A rule counts from the app's next window on, however you start the app, and comes before the choice above. Windows that are already open stay where they are.");
        var mons = Native.Monitors().OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList(); var screens = mons.Select((m, i) => (Display: Monitors.All.Find(d => d.Device == m.Device), At: i + 1)).Where(x => x.Display != null).Select(x => (x.Display!.Key, L.T("Screen {0}", x.At) + ": " + ScreenName(x.Display))).ToList();
        foreach (var (id, r) in S.AppRules.OrderBy(x => Wellbeing.NameOf(x.Key), StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            _card = null; AppRow(id, null, () => { S.AppRules.Remove(id); Redo(); });
            if (mons.Count > 1 || r.Screen.Length > 0) Pick("Screen", screens.Prepend(("", "As chosen above")).Concat(r.Screen.Length > 0 && !screens.Exists(x => x.Key == r.Screen) ? new[] { (r.Screen, "A screen that isn't connected") } : Array.Empty<(string, string)>()).ToArray(), r.Screen, v => r.Screen = v, S.Save);
            Pick("Place", new[] { ("", "Where the app wants"), ("max", "Maximized"), ("center", "In the middle") }.Concat(S.OwnPlaces.Select(p => (p.Id, p.Name))).Concat(Snapper.Places.Where(p => S.SnapFine || !Snapper.Fine(p.Key) || p.Key == r.Place).Select(p => (p.Key, p.Value.Name))).ToArray(), r.Place, v => r.Place = v, S.Save);
            Check("Keep on top", r.Top, v => r.Top = v, S.Save); Check("Also further windows, while one is open", r.All, v => r.All = v, S.Save);
        }
        _card = null; AddApp("Add an app", S.AppRules.Keys, id => { S.AppRules[id] = new AppRule(); Redo(); }, () => Catalog.Apps.Concat(_app.Tracker.Windows.Select(w => w.App).Where(a => a.IsProgram)).DistinctBy(a => a.Id).Select(a => (a.Id, a.Name)).ToList());
    }
    private void WindowsPage()
    {
        Pick("Minimize animation", new[] { ("genie", "Genie"), ("scale", "Scale"), ("windows", "Windows default") }, S.Minimize, v => S.Minimize = v); Slide("Animation speed", 0.4, 2.4, 0.2, S.AnimationSpeed, v => S.AnimationSpeed = v);
        if (S.NoAnimation.Count > 0) { Button b = null!; b = Push(L.T("Animate {0} apps again", S.NoAnimation.Count), () => { S.NoAnimation.Clear(); b.IsEnabled = false; Changed(); }); }
        Head("Where apps open"); Pick("Apps I open with Pier appear on", new[] { ("click", "The screen where I clicked"), ("work", "The screen I'm working on"), ("", "Leave it to the app") }, S.OpenOn, v => S.OpenOn = v);
        Note("For apps that you start from the dock, from Launchpad or with a key. With a key nothing was clicked, so the screen you are working on counts. Windows of programs running as administrator can't be moved.");
        AppRules();
        Head("Calm screen"); Pick("Cover the screens when nobody uses the PC", new[] { ("0", "Never"), ("5", "After 5 minutes"), ("10", "After 10 minutes"), ("15", "After 15 minutes"), ("30", "After 30 minutes") }, S.CalmAfter.ToString(System.Globalization.CultureInfo.InvariantCulture), v => S.CalmAfter = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture), standard: "0"); if (S.CalmAfter > 0) Push("Show it now", () => _app.Calm?.Show(true));
        Note("A soft picture of your wallpaper then lies over everything, with a clock that moves a little each minute. Any key or movement brings everything back. It doesn't come while something plays, during a call or over a full-screen app. It is no lock: to keep others out, lock the PC.");
        Head("Desktop icons"); Pick("Hide them when I don't use them", new[] { ("0", "Never"), ("5", "After 5 seconds"), ("15", "After 15 seconds"), ("60", "After 1 minute"), ("300", "After 5 minutes") }, S.IconsAway.ToString(System.Globalization.CultureInfo.InvariantCulture), v => S.IconsAway = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture), standard: "0");
        Note("A click on the desktop brings them back. While the desktop is in front, moving the mouse is enough. This works also if the icons are turned off in Windows, and when Pier closes they are as Windows has them.");
        Head("After a restart"); Check("Open each app where it was last", S.ReturnApps, v => S.ReturnApps = v); Note("The first window of each app goes back to its screen and place. After that, Pier leaves the app alone. Only apps and places are remembered, not titles or documents.");
        Head("When a screen comes back"); Check("Put open windows back by themselves", S.ReturnWindows, v => S.ReturnWindows = v); Note("After a screen was connected or removed, and after sleep, windows that Windows put somewhere else go back to where they were with the same screens. No app is started. If you'd rather be asked, leave this off and turn on suggestions in Top bar.");
        Head("Snapping"); Pick("Dragging a window to a screen edge", new[] { ("", "Windows places it"), ("pier", "Pier places it") }, S.SnapDrag ? "pier" : "", v => S.SnapDrag = v == "pier"); Slide("Space around placed windows", 0, 24, 2, S.SnapGap, v => S.SnapGap = v);
        Check("Then choose a window for the other half", S.SnapAsk, v => S.SnapAsk = v, S.Save, "halves"); Note("After you placed a window in a half with Pier's keys, menu or by dragging, the free half shows the other windows of that screen. Click one, or choose with the arrow keys and Enter. Esc closes it.");
        Check("When I resize one of two windows side by side, the other fills the rest", S.SnapPairs, v => S.SnapPairs = v, S.Save, "pairs"); Check("Two windows side by side come to the front together", S.SnapFront, v => S.SnapFront = v, S.Save); Note("This is about two windows that Pier placed in the two parts of a screen. The other one changes once, when you let go. Move one of them away and they are single windows again.");
        Note("With Pier: sides give halves, corners quarters, the top fills the screen and the bottom gives thirds. Windows' own edge snapping is off while Pier runs; Win+arrow keys still work. Shortcut keys are in Shortcuts.");
        var page = _page; void Redo() => Again(page, WindowsPage);
        Head("Your own places"); Note("Put a window where you like it and save that place. Its key then brings any window there, on the screen where the window is. Also for rules above, and in Launchpad.");
        foreach (var p in S.OwnPlaces.ToList()) { var pic = OwnPlaces.Sketch(p); pic.Margin = new Thickness(0, 0, 10, 0); NamedRow(p.Name, new StackPanel { Orientation = Orientation.Horizontal, Children = { pic, KeyBox(p.Id) } }, () => { OwnPlaces.Remove(_app, p.Id); Redo(); }); }
        Push("Save the place of the window I used last…", () => OwnPlaces.Ask(_app, Redo)); Check("Offer sixths and ninths of the screen, for large screens", S.SnapFine, v => S.SnapFine = v, () => { Keys(); _pages.First(x => x.Name == "Shortcuts").Page.Children.Clear(); Redo(); });
        Head("Move windows from anywhere"); Check("Drag a window from anywhere in it while a key is held", S.Grab, v => S.Grab = v, () => { S.Save(); _app.Grabbing(); Redo(); }, "grab");
        if (S.Grab)
        {
            void Hold() { S.Save(); _app.Grabbing(); } Check("With the right button, change its size", S.GrabSize, v => S.GrabSize = v, Hold, "size"); Check("Let edges click into line with other windows and the screen", S.GrabAlign, v => S.GrabAlign = v, Hold, "align"); Pick("Key to hold", Pier.Grab.Keys.Select(k => (k.Key, k.Name)).ToArray(), S.GrabKey, v => S.GrabKey = v, Hold);
            foreach (var id in S.GrabSkip.ToList()) AppRow(id, null, () => { S.GrabSkip.Remove(id); Hold(); Redo(); }); AddApp("Never in this app", S.GrabSkip, id => { S.GrabSkip.Add(id); Hold(); Redo(); }, () => Catalog.Apps.Concat(_app.Tracker.Windows.Select(w => w.App).Where(a => a.IsProgram)).DistinctBy(a => a.Id).Select(a => (a.Id, a.Name)).ToList());
        }
        if (S.Grab) Note("Leave out apps that use such a drag themselves, such as Photoshop. Windows of programs running as administrator can't be moved. Windows' own snapping doesn't notice this way of moving: choose \"Pier places it\" above if you want to snap too. With the right button, the edge or corner nearest to the pointer moves.");
        Note("For this, Windows shows Pier every movement and click of the mouse. Pier passes them on at once and notes nothing; only a click with the key held can move a window. It never sees what you type.");
        Head("From window to window"); foreach (var a in new[] { "goleft", "goright", "goup", "godown", "only" }) Row(Actions.Names[a], KeyBox(a)); Note("The first four go to the nearest window in that direction, also on another screen. Only windows that can be seen count, so none at the side of Stage Manager. The last one leaves pinned windows and those that stay; press it again to bring the others back.");
        Head("Pinned pictures"); Row("Pin a small picture of the active window", KeyBox("pin")); Slide("Size of a new picture", 160, 900, 20, S.PinSize, v => S.PinSize = v, S.Save); Check("Let clicks go through the pictures", S.PinThrough, v => S.PinThrough = v, () => { S.Save(); _app.Pinned.Apply(); }); Row("Remove all pinned pictures", KeyBox("pinsaway"));
        Note("A live picture of a window that stays above everything, for example a video, a call or a running job. Drag it to move it, turn the mouse wheel over it for its size, click it to go to the window, and right-click it to cut it to a part. Leave the window itself open: while it is minimized the picture stands still. Stage Manager lets a pinned window stay open.");
        Head("Window layouts"); Note("Opens a set of apps and puts each window in its place. Other windows are minimized. Click a box to choose a shortcut key.");
        foreach (var l in S.Layouts.ToList()) { var open = new Button { Content = L.T("Open"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) }; AutomationProperties.SetName(open, L.T("Open") + ": " + l.Name); open.Click += (_, _) => Layouts.Open(_app, l); NamedRow(l.Name, new StackPanel { Orientation = Orientation.Horizontal, Children = { open, KeyBox(l.Id) } }, () => { Layouts.Remove(_app, l.Id); Redo(); }); }
        Push("Save the windows open now…", () => Layouts.Ask(_app, Redo));
        void Keys() { S.Save(); _app.BindKeys(); }
        if (Native.Monitors().Count > 1 || S.PointerFollows)
        {
            Head("From screen to screen"); Check("Swap the screens, or bring all windows to one", S.SwapScreens, v => S.SwapScreens = v, () => { Keys(); Redo(); });
            if (S.SwapScreens) { Row("Swap the two screens", KeyBox("swapscreens")); Row("Bring all windows to this screen", KeyBox("gather")); Check("Also windows that I minimized", S.SwapMinimized, v => S.SwapMinimized = v, S.Save); Note("Each window takes the same part of the other screen, and windows at the side of Stage Manager move too. Press the key again to send them back. A full-screen window stays where it is."); }
            Check("Take the pointer along when I switch by key", S.PointerFollows, v => S.PointerFollows = v, S.Save); Row("Move the pointer to the other screen", KeyBox("pointer")); Note("After you switched to a window on another screen with one of Pier's keys, the pointer is in the middle of it. Pier doesn't hear of Windows' own Alt+Tab. If you move the mouse meanwhile, it stays with you.");
        }
        Head("Side by side"); Check("Place the windows of a screen side by side, once", S.Tidy, v => S.Tidy = v, () => { Keys(); Redo(); });
        if (S.Tidy)
        {
            Row("Place this screen's windows side by side", KeyBox("tidy")); Row("Put the windows placed side by side back", KeyBox("tidyback")); Check("The window in use gets half of the screen", S.TidyMain, v => S.TidyMain = v, S.Save); Slide("How many windows at most", 2, 9, 1, S.TidyMost, v => S.TidyMost = v, S.Save); Check("With Stage Manager, also those at the side", S.TidyStage, v => S.TidyStage = v, S.Save);
            Note("Those used last come first. Pressing the first key again also puts them back, and windows from the side return there. Nothing is sorted by itself.");
        }
        Head("Drop-down app"); void Dropped() { Keys(); _app.Dropping(); } Check("Slide an app over my work with a key", S.Drop, v => S.Drop = v, () => { Dropped(); Redo(); }, "drop");
        if (S.Drop)
        {
            if (S.DropApp.Length > 0) AppRow(S.DropApp, null, () => { S.DropApp = ""; Dropped(); Redo(); }); else AddApp("App", Array.Empty<string>(), id => { S.DropApp = id; Dropped(); Redo(); }, () => Catalog.Apps.Concat(_app.Tracker.Windows.Select(w => w.App).Where(a => a.IsProgram)).DistinctBy(a => a.Id).Select(a => (a.Id, a.Name)).ToList());
            Row("Shortcut key", KeyBox("drop")); Pick("Comes from", DropDown.Edges, S.DropEdge, v => S.DropEdge = v, S.Save); Slide("How far it reaches in, in percent", 20, 100, 5, S.DropSize, v => S.DropSize = v, S.Save); Slide("How much of the edge it covers, in percent", 30, 100, 5, S.DropLong, v => S.DropLong = v, S.Save);
            Check("Keep it on top until I send it away", S.DropTop, v => S.DropTop = v, S.Save); Check("Send it away when I use another window", S.DropAway, v => S.DropAway = v, S.Save); Check("Let it slide", S.DropSlide, v => S.DropSlide = v, S.Save);
            Note("For example a terminal, notes or music. The key brings it to the screen you are using and sends it away again; the stage of Stage Manager doesn't change. While it is away it is minimized. Its window goes back to its own place when you turn this off or close Pier. A hot corner can do the same.");
        }
        Head("Overview of all windows"); Row("Shortcut key", KeyBox("tasks")); if (Native.Monitors().Count > 1) Check("Show each window on its own screen", S.OverviewApart, v => S.OverviewApart = v, S.Save); Check("Show minimized windows too", S.OverviewSmall, v => S.OverviewSmall = v, S.Save);
        Note("The key spreads out all open windows as live pictures; press it again to go back. Click a window to go to it, or type a part of its name. A hot corner, Launchpad and the dock can open this too. Settings > Shortcuts has keys for only this screen and for only one app. Windows at the side of Stage Manager are always included.");
        Head("Window switcher"); Check("Type to find a window", S.SwitchFind, v => S.SwitchFind = v, S.Save); Check("W closes the chosen window, M minimizes it", S.SwitchActs, v => S.SwitchActs = v, S.Save);
        Note("Also in the switcher of Stage Manager. Once you have typed, you can let go of the keys: choose with the arrow keys and Enter. From then on it is Ctrl+W and Ctrl+M. F, or Ctrl+F, starts an empty search.");
        Head("Previews"); Check("Show previews when pointing at an app", S.Previews, v => S.Previews = v); Slide("Preview size", 120, 400, 20, S.PreviewSize, v => S.PreviewSize = v); Slide("Delay before showing", 100, 1500, 100, S.PreviewDelay, v => S.PreviewDelay = v);
        if (Glass.Works)
        {
            void Soft() { S.Save(); _app.Focus.Apply(); } Head("Only the window in use"); Check("Darken everything but the window in use", S.Dim, v => S.Dim = v, Soft); Check("The other screens too", S.DimScreens, v => S.DimScreens = v, Soft); Slide("How dark, in percent", 10, 80, 5, Math.Round(S.DimStrength * 100), v => S.DimStrength = v / 100, Soft);
            Note("The dock, the top bar and windows kept on top stay bright, and so does a screen that a full-screen app fills. The focus timer can also do this only while it runs, with the same darkness.");
        }
        Head("Hot corners"); var all = new[] { ("", "Nothing") }.Concat(Actions.CornerActions.Select(n => (n, Actions.Names[n]))).ToArray();
        foreach (var (key, name) in new[] { ("top-left", "Top left"), ("top-right", "Top right"), ("bottom-left", "Bottom left"), ("bottom-right", "Bottom right") }) Pick(name, all, S.Corners.GetValueOrDefault(key, ""), v => { if (v.Length == 0) S.Corners.Remove(key); else S.Corners[key] = v; }, null, "");
        if (Native.Monitors().Count > 1 || S.AllMonitors) Check("Hot corners and round corners on every screen", S.AllMonitors, v => S.AllMonitors = v);
    }
    private void StagePage()
    {
        var page = _page; Check("One app at a time, the others at the side", S.Stage, v => S.Stage = v, film: "stage");
        Pick("Side strip", new[] { ("auto", "Slide away when a window needs room"), ("always", "Always show") }, S.StageStrip, v => S.StageStrip = v, () => { Changed(); Again(page, StagePage); }); if (S.StageStrip != "always") Check("Hide the strip while all windows are minimized", S.StageHideEmpty, v => S.StageHideEmpty = v);
        Sides(page); Check("Clicking the desktop puts the front app aside", S.StageDesktop, v => S.StageDesktop = v); Check("Always open apps beside the current one", S.StageBeside, v => S.StageBeside = v); Slide("Picture size", 120, 280, 20, S.StageSize, v => S.StageSize = v);
        Note("Ctrl+click an app in the dock or in Launchpad to open it beside the current one. They share the screen until you bring in another app.");
        if (S.StageExcluded.Count > 0) { Button b = null!; b = Push(L.T("Include {0} apps again", S.StageExcluded.Count), () => { S.StageExcluded.Clear(); b.IsEnabled = false; Changed(); }); }
        Head("Keys for the pictures"); async void Keys() { Changed(); await System.Threading.Tasks.Task.Delay(700); if (IsLoaded) Again(page, StagePage); } // by then Windows has told which keys are free
        Pick("Bring a picture to the front with", StageKeys.All.Select(k => (k, k.Length == 0 ? "Off" : k + "+1…9")).ToArray(), S.StageKeys, v => { string was = S.StageKeys; PictureKeys(() => S.StageKeys = v, () => S.StageKeys = was); }, Keys);
        if (S.StageKeys.Length > 0)
        {
            Check("Ctrl+Alt+Shift with the number: beside those in front", S.StageKeysBeside, v => PictureKeys(() => S.StageKeysBeside = v, () => S.StageKeysBeside = !v), Keys); Check("Show the numbers on the pictures", S.StageNumbers, v => S.StageNumbers = v); Check("Pictures keep their numbers", S.StageSteady, v => S.StageSteady = v);
            Note("The window that goes to the side then takes the place of the one that comes, so the same key brings it back. When this is off, the window used last is number 1.");
            if (S.Stage && StageKeys.Taken.Count > 0) Note(L.T("Already used by another shortcut or app: {0}", string.Join(", ", StageKeys.Taken)));
        }
        else Note("The keys work on the screen you are using. While they are on, other programs don't get them. On some keyboards Ctrl+Alt with a number types a character; choose other keys there.");
        Head("Windows that stay"); Check("Keep the space of such a window free", S.StayFree, v => S.StayFree = v); Note("Right-click an app in the dock and choose \"Keep in every stage\", for example for a call or notes. The window then stays while the stages change. If it stands at the left or right edge, maximized windows end beside it.");
        Head("Named sets"); Note("Brings several open apps to the front together, in place of the others on that screen. Other screens stay as they are. Click a box to choose a shortcut key.");
        foreach (var x in S.StageSets.ToList()) { var open = new Button { Content = L.T("Open"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), ToolTip = string.Join(", ", x.Apps.Select(Wellbeing.NameOf)) }; AutomationProperties.SetName(open, L.T("Open") + ": " + x.Name); open.Click += (_, _) => StageSets.Bring(_app, x); NamedRow(x.Name, new StackPanel { Orientation = Orientation.Horizontal, Children = { open, KeyBox(x.Id) } }, () => { StageSets.Remove(_app, x.Id); Again(page, StagePage); }); }
        if (S.Stage) Push("Save the apps in front as a named set…", () => { if (_app.StageOn(_app.Pointed().Handle) is { } here) StageSets.Ask(_app, here.FrontApps(), () => Again(page, StagePage)); else Osd.Message("\uE7C4", L.T("Stage Manager is off on this screen."), null); });
        Head("Groups"); Note("Drag one picture onto another to keep those apps together. Drag a picture towards the middle of the screen to add it to the apps in front. Right-click a group to split it.");
        if (S.StageGroups.Count > 0) { Button u = null!; u = Push("Split all groups", () => { S.StageGroups.Clear(); u.IsEnabled = false; Changed(); }); }
    }
    /// <summary>The side of the strip. With several screens there is one choice for all of them, a picture of how they stand, and a choice for each.</summary>
    private void Sides(StackPanel page)
    {
        var mons = Native.Monitors().OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList(); var screens = Monitors.All; var both = new[] { (StageSides.Left, "Left"), (StageSides.Right, "Right") };
        string? Key(Native.MonitorInfo m) => screens.Find(d => d.Device == m.Device)?.Key; void Then() { Changed(); Again(page, StagePage); }
        bool several = mons.Count > 1, own = mons.Any(m => Key(m) is { } k && S.StageScreens.ContainsKey(k));
        Pick("Side", several || S.StageSide == StageSides.Outer ? both.Append((StageSides.Outer, "Outer edges")).ToArray() : both, S.StageSide, v => S.StageSide = v, Then); if (!several && !own) return;
        if (several) Line(ScreenMap(mons, (m, side) => { if (Key(m) is not { } k) return; S.StageScreens[k] = _app.StageSide(m, mons) == side ? StageSides.Off : side; Then(); }));
        for (int i = 0; i < mons.Count; i++)
        {
            if (screens.Find(d => d.Device == mons[i].Device) is not { } on) continue; string name = ScreenName(on);
            Pick(several ? L.T("Screen {0}", i + 1) + ": " + name : name, new[] { ("", "As chosen above") }.Concat(both).Append((StageSides.Off, "Not on this screen")).ToArray(), S.StageScreens.GetValueOrDefault(on.Key, ""), v => { if (v.Length == 0) S.StageScreens.Remove(on.Key); else S.StageScreens[on.Key] = v; }, Then);
        }
        if (several) Note("Click an edge of a screen in the picture to put Stage Manager there, and click it again to leave that screen out. \"Outer edges\" uses the side where no other screen follows, and leaves out a screen between two others. Without Stage Manager, windows on a screen stay as in Windows itself.");
    }
    /// <summary>The screens as they stand in Windows, each with its two edges to click. The lists below do the same with the keyboard.</summary>
    private FrameworkElement ScreenMap(List<Native.MonitorInfo> mons, Action<Native.MonitorInfo, string> click)
    {
        double l = mons.Min(m => m.Bounds.Left), t = mons.Min(m => m.Bounds.Top), wide = mons.Max(m => m.Bounds.Right) - l, high = mons.Max(m => m.Bounds.Bottom) - t, f = Math.Min(430 / wide, 190 / high);
        var map = new Canvas { Width = wide * f, Height = high * f, Margin = new Thickness(16, 14, 16, 14), HorizontalAlignment = HorizontalAlignment.Center };
        for (int i = 0; i < mons.Count; i++)
        {
            var m = mons[i]; string now = _app.StageSide(m, mons); double w = Math.Max(24, m.Bounds.Width * f - 4), h = Math.Max(16, m.Bounds.Height * f - 4), hit = Math.Min(34, w * 0.36);
            var number = Ui.Label((i + 1).ToString(), Math.Min(18, h * 0.5), now == StageSides.Off ? "SubText" : "Text"); number.HorizontalAlignment = HorizontalAlignment.Center; number.VerticalAlignment = VerticalAlignment.Center; var inside = new Grid { Children = { number } };
            foreach (var side in new[] { StageSides.Left, StageSides.Right })
            {
                bool on = now == side; var bar = new Border { Width = Math.Min(6, w * 0.12), Height = h * 0.56, CornerRadius = new CornerRadius(3), HorizontalAlignment = side == StageSides.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right }.Themed(Border.BackgroundProperty, on ? "Accent" : "Track");
                var edge = Ui.Button(bar, () => click(m, side), new Thickness(Math.Min(5, w * 0.08), 0, Math.Min(5, w * 0.08), 0), 5); edge.Width = hit; edge.HorizontalAlignment = bar.HorizontalAlignment; edge.Cursor = Cursors.Hand; edge.ToolTip = L.T(side == StageSides.Left ? "Left" : "Right"); inside.Children.Add(edge);
            }
            var box = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = inside }.Themed(Border.BackgroundProperty, "Page").Themed(Border.BorderBrushProperty, "Off"); Canvas.SetLeft(box, (m.Bounds.Left - l) * f + 2); Canvas.SetTop(box, (m.Bounds.Top - t) * f + 2); map.Children.Add(box);
        }
        return map;
    }
    private static (string, string)[] Acts() => new[] { ("", "Nothing") }.Concat(Actions.BarActions.Select(n => (n, Actions.Names[n]))).ToArray();
    private void BarPage()
    {
        Check("Show the top bar", S.TopBar, v => S.TopBar = v); Check("Hide it until I point at the top edge", S.TopBarAutoHide, v => S.TopBarAutoHide = v); Check("Hide it while a window is maximized", S.TopBarHideMaximized, v => S.TopBarHideMaximized = v); Check("Match the colour of a maximized window", S.TopBarTint, v => S.TopBarTint = v);
        if (Native.Monitors().Count > 1 || S.BarWhere != "main") { var page = _page; Head("Several screens"); Pick("Show the top bar on", Where, S.BarWhere, v => S.BarWhere = v, () => { Changed(); Again(page, BarPage); }); if (S.BarWhere == "used") { Note(Along); Note("The top bar gives its room back on the screen it leaves, so maximized windows there grow, and those on the other one shrink."); } }
        Head("Empty part of the bar"); Check("Turn the mouse wheel there for the volume", S.BarWheel, v => S.BarWheel = v); Pick("Double-click", Acts(), S.BarDouble, v => S.BarDouble = v); Pick("Middle-click", Acts(), S.BarMiddle, v => S.BarMiddle = v);
        var here = _page;
        Head("What I'm doing now"); Check("One line of my own in the top bar", S.NowLine, v => S.NowLine = v, () => { Changed(); Again(here, BarPage); });
        if (S.NowLine) { Row("Shortcut key", KeyBox("now")); Check("Show how long it has been there", S.NowTime, v => S.NowTime = v); Push("Write it now…", NowLine.Ask); Note("Or type it in Launchpad, for example: now Finish the report. It stays in the top bar until you tick it off, also after a restart. It is kept in a file of its own on this PC, never in a profile or a backup."); }
        void When(string name, string key, bool shown, Action<bool> show, Action? then = null, bool usual = true) => Pick(name, new[] { ("on", "Always"), ("needed", "Only when needed"), ("", "Never") }, !shown ? "" : S.BarNeeded.Contains(key) ? "needed" : "on", v => { show(v.Length > 0); S.BarNeeded.Remove(key); if (v == "needed") S.BarNeeded.Add(key); }, then, usual ? "on" : "");
        if (S.HideTaskbar) { Head("Tray icons"); Check("List the tray icons of other apps", S.TrayIcons, v => S.TrayIcons = v); Note("These are the icons that apps put beside the clock of the Windows taskbar, which Pier hides. The arrow in the top bar opens the list; the pin there keeps an icon in the bar itself. If this is off, the arrow shows the taskbar for a moment."); if (S.TrayIcons) { Pick("Icons without a choice of their own", new[] { ("", "In the list"), ("news", "In the top bar when they change"), ("bar", "Always in the top bar") }, S.TrayOthers, v => S.TrayOthers = v); Note("This also counts for the icons of new apps. An icon that changes, or has a message, then stays in the top bar for 20 seconds. The button beside an icon in the list chooses for that one. Launchpad finds these icons by name."); } }
        Head("Show"); When("Battery", "battery", S.ShowBattery, v => S.ShowBattery = v, () => { Changed(); Again(here, BarPage); }); When("Batteries of Bluetooth devices", "devices", S.ShowDevices, v => S.ShowDevices = v, () => { Changed(); Again(here, BarPage); }, usual: false); if (S.ShowBattery && S.BarNeeded.Contains("battery") || S.ShowDevices && S.BarNeeded.Contains("devices")) Slide("Low battery, in percent", 10, 80, 5, S.LowBattery, v => S.LowBattery = v);
        When("Network", "network", S.ShowNetwork, v => S.ShowNetwork = v); When("Volume", "volume", S.ShowVolume, v => S.ShowVolume = v); When("CPU and memory use", "meters", S.ShowMeters, v => S.ShowMeters = v); When("Network speed", "speed", S.ShowNetSpeed, v => S.ShowNetSpeed = v, usual: false);
        Pick("Focus timer", new[] { ("on", "Always"), ("", "Only while it runs") }, S.ShowFocus ? "on" : "", v => S.ShowFocus = v.Length > 0);
        Pick("Workspaces", new[] { ("dots", "Dots"), ("numbers", "Numbers"), ("", "Never") }, S.BarSpaces, v => S.BarSpaces = v); Note("Workspaces are Windows' virtual desktops. They show once there is more than one; click one to go there. Pier then presses Windows' own shortcut for it, Ctrl+Win with an arrow key.");
        Note("Needed means: the battery is low, there is no connection, the sound is off, the processor or memory is very busy, or at least 1 MB a second is being transferred.");
        Check("Keyboard language", S.ShowKeyboard, v => S.ShowKeyboard = v); Check("Microphone, camera or location in use", S.ShowInUse, v => S.ShowInUse = v, () => { Changed(); Again(here, BarPage); }); if (S.ShowInUse) { Check("Microphone as a lamp: green while it is on, red while it is off", S.MicLamp, v => S.MicLamp = v, () => { Changed(); Again(here, BarPage); }); if (S.MicLamp) { Check("Show how long the call lasts", S.MicTime, v => S.MicTime = v); Note("The lamp is there while an app uses a microphone, in the island or the top bar. A click turns all microphones off or on in Windows. The button in Teams or Zoom is separate, and Pier can't see it. Pier never listens."); } } Check("Battery time left", S.ShowBatteryTime, v => S.ShowBatteryTime = v);
        Head("Order of the symbols"); OrderList(); Note("From left to right in the bar, on every screen. Drag a line or use its arrows, then click \"Apply\". What isn't in the bar now keeps its place for later.");
        Head("Quick settings"); QuickList(); Note("The switches behind the symbol with the sliders. Drag a line or use its arrows, turn off what you don't need, and add actions and apps of your own, then click \"Apply\". Wi-Fi, Bluetooth and the sliders stay above them.");
        if (S.Island) { Check("Make room for the island", S.BarGivesWay, v => S.BarGivesWay = v, film: "room"); Note("Symbols that the island would cover go to the other side of the bar until it is smaller again. Without room there, they fade out meanwhile."); }
        Head("Pop-ups"); Check("Show Pier's volume and brightness pop-up instead of Windows'", S.Popups, v => S.Popups = v); Check("Tell me when a disk is connected or removed", S.DiskNotices, v => S.DiskNotices = v); Check("Tell me when a Bluetooth device connects or leaves", S.BluetoothNotices, v => S.BluetoothNotices = v); Check("Tell me when headphones, a mouse or another Bluetooth device runs low", S.DeviceBattery, v => S.DeviceBattery = v);
        Head("Clock"); Text("Date format", S.DateFormat, v => S.DateFormat = v); Text("Time format", S.TimeFormat, v => S.TimeFormat = v);
        Pick("First day of the week", new[] { ("", "Match Windows"), ("1", "Monday"), ("0", "Sunday"), ("6", "Saturday") }, S.WeekStart, v => S.WeekStart = v); Check("Show week numbers in the calendar", S.WeekNumbers, v => S.WeekNumbers = v);
        Note("Examples: ddd d MMM, yyyy-MM-dd, H:mm, h:mm tt, HH:mm:ss. Leave the time empty to follow Windows. Showing seconds uses a little more power.");
        Head("World clocks"); WorldClockList(); Note("They are shown under the calendar, when you click the clock.");
    }
    private void IslandPage()
    {
        var page = _page; void Redo() { Changed(); Again(page, IslandPage); }
        Check("Show the island", S.Island, v => S.Island = v); Note("A pill at the top of the main screen. It shows music and the focus timer, and takes the place of Pier's pop-ups. Point at it or click it to open it; it closes when the pointer leaves.");
        Head("Design"); Pictures("design", IslandWindow.Forms, S.IslandShape, v => S.IslandShape = v, IslandWindow.Sketch); Note("This is how the symbols beside the music look, and a symbol that is alone. With \"Circle, music too\", the music is free of the screen edge as well. Everything works the same in each design.");
        Head("While nothing is going on"); Pictures("idle", IslandWindow.Idles, S.IslandIdle, v => S.IslandIdle = v, IslandWindow.SketchIdle); Note("With \"Nothing\", the island is gone until something happens. The others only mark its place at the top of the screen.");
        Head("Behaviour"); Check("Always in front, except in full screen", S.IslandTop, v => S.IslandTop = v); Check("With several screens, follow the one in use", S.IslandFollows, v => S.IslandFollows = v); Check("Up to five things side by side, music in the middle", S.IslandSides, v => S.IslandSides = v);
        Pick("Opens", new[] { ("point", "When I point at it"), ("slow", "When I rest on it for a moment"), ("click", "Only on a click") }, S.IslandOpens, v => S.IslandOpens = v); Check("Messages and notifications spring in", S.IslandLively, v => S.IslandLively = v);
        Note("Drop files on the island or the top bar to put them on the shelf. Swipe sideways on it to change the song.");
        Head("Apps in which the island steps aside"); foreach (var id in S.IslandAway.ToList()) AppRow(id, null, () => { S.IslandAway.Remove(id); Redo(); }); AddApp("Step aside in", S.IslandAway, id => { S.IslandAway.Add(id); Redo(); });
        Note("While you use one of these apps, the island shows only what is new, for a moment. What it otherwise shows is then in the top bar. You can also right-click the island in an app and choose \"Hide it while I use\".");
        Head("Show"); Check("Music", S.IslandMusic, v => S.IslandMusic = v); Check("Focus timer", S.IslandTimer, v => S.IslandTimer = v); Check("Downloads", S.IslandDownloads, v => S.IslandDownloads = v); Check("Progress of other programs, such as copying in Explorer", S.IslandWork, v => S.IslandWork = v); Check("Next reminder, 30 minutes before", S.IslandNext, v => S.IslandNext = v);
        Check("Shuffle, repeat and 15 seconds back and forward beside the song", S.MusicMore, v => S.MusicMore = v); Note("Each button shows only if the player can do it. A click on the cover opens the player, and a right-click on the song offers to never show that player."); Unheard(Redo);
        if (!S.HideTaskbar) Note("Progress of other programs needs the Windows taskbar to be hidden (Settings > Dock).");
        Check("Tell me when Wi-Fi or a VPN connects or drops", S.IslandNetwork, v => S.IslandNetwork = v); Check("Focus at set times and bedtime mode", S.IslandCalm, v => S.IslandCalm = v);
        Check("Messages from your scripts and programs", S.IslandSignals, v => S.IslandSignals = v); Note("Any program on this PC can then leave a short message or its progress in a folder, and the island shows it. Pier never runs anything from there. The README has examples, also for Claude Code and how much of its plan is used.");
        Check("Let the bars beside a song follow the sound", S.IslandBeat, v => S.IslandBeat = v); Note("While music plays and the bars are in sight, Pier listens to what the speakers play, never to the microphone. It makes four numbers of it, 20 times a second, and keeps nothing. This uses a little more power; it stops on battery saver.");
        Head("File shelf"); Check("Files dropped on the island stay at hand", S.IslandShelf, v => S.IslandShelf = v, Redo);
        if (S.IslandShelf)
        {
            Check("Put copied files and pictures on the shelf", S.ShelfCopies ?? S.ClipHistory, v => S.ShelfCopies = v, Redo); if (S.Shelves && !(S.ClipHistory && S.IslandClips)) Check("Show each copy for a moment", S.IslandClipNews, v => S.IslandClipNews = v);
            if (S.Shelves) Check("Take a copy off the shelf when I drag it out, unless it is kept", S.ShelfOnce, v => S.ShelfOnce = v);
            Note("The newest six copies are then there by themselves, in memory only, until Pier closes. The pin on one keeps it for good. With the clipboard history on, its cards in the island show only text.");
            Check("Put a new screenshot on the shelf, ready to drag out", S.IslandShots, v => S.IslandShots = v, Redo); Note("It works with every tool that saves to your Screenshots folder. If the tool also copies the picture, it is there only once. The file itself stays where it is.");
            Check("Drop a file on the right half to see what is using it", S.WhoUses, v => S.WhoUses = v); Check("Right-click a file for small jobs", S.ShelfJobs, v => S.ShelfJobs = v); Note("Save a picture as JPG, make it smaller, remove its place and camera data, make a ZIP or copy a checksum. The file itself is never changed; the result is a new one beside it. Without this, a right-click takes the file off the shelf at once."); Note("Pier then asks Windows which programs have this file or folder open, for example when it can't be deleted. In Launchpad, right-click a file or type: who uses. A USB stick that is still in use says so when you eject it from the top bar.");
        }
        Head("To-do list"); Check("To-do list in the island", S.IslandTodo, v => S.IslandTodo = v, Redo);
        if (S.IslandTodo) { Row("Shortcut key", KeyBox("todo")); Push("Add something…", Todo.Ask); if (!S.Island) Note("This needs the island, which is off."); }
        Note("Type it in Launchpad, for example: todo Buy milk. The resting island shows only how many there are. Open it and click a line to tick it off; click it again to take that back. When the island closes, what is ticked off is gone. The list is kept in a file of its own on this PC, never in a profile or a backup.");
        Head("Appointments"); Check("Next appointment in the island", S.IslandMeet, v => S.IslandMeet = v); Push("Import a calendar file…", () => ImportCalendar(page));
        foreach (var (name, count) in Appointments.Files) NamedRow(name, Ui.Label(count == 1 ? L.T("1 appointment") : L.T("{0} appointments", count), 12, "SubText"), () => { if (Appointments.Remove(name)) Again(page, IslandPage); });
        Note("Export your calendar from Outlook, Google Calendar or another program as an .ics file and choose it here. Pier keeps a copy on this PC and asks nobody for changes, so import the file again when your appointments have changed. A file with the same name replaces the old one.");
        Note("The appointment comes 30 minutes before it begins. \"Join\" appears only for links to known meeting services, shows where it leads, and opens it in your browser when you click it. The appointments are also in the calendar under the clock.");
        Head("Teleprompter"); Check("Teleprompter in the island", S.IslandPrompt, v => S.IslandPrompt = v, Redo);
        if (S.IslandPrompt) { Row("Shortcut key", KeyBox("prompter")); Push("Write the text…", () => ScriptWindow.Open(_app)); Slide("Text size", 14, 48, 1, S.PromptSize, v => S.PromptSize = v); Slide("Words a minute", 60, 260, 10, S.PromptPace, v => S.PromptPace = (int)v); Check("Leave it out of shared and recorded screens", S.PromptHide, v => S.PromptHide = v); if (!S.Island) Note("This needs the island, which is off."); }
        Note("Your own text scrolls slowly at the top of the screen, near the camera. Click it to pause, and turn the mouse wheel to move it. The text is kept in a file of its own on this PC, never in a profile or a backup.");
        Head("Camera mirror"); Check("Camera mirror in the island", S.IslandMirror, v => S.IslandMirror = v, Redo);
        if (S.IslandMirror) { Row("Shortcut key", KeyBox("mirror")); if (S.Island) Push("Open the mirror", () => Actions.Run("mirror")); else Note("This needs the island, which is off."); }
        if (S.IslandMirror) { Check("Read QR codes and barcodes", S.MirrorCodes, v => S.MirrorCodes = v); Note("Hold a code in front of the camera while the mirror is open: its text is copied at once. A link is never opened by itself; look at its address before you click \"Open\". Hold barcodes with many stripes closer."); }
        Note("For a look at yourself before a call. The camera runs only while the mirror is open, for three minutes at most. Nothing is recorded, saved or sent, and the microphone stays off.");
        Head("Notifications in the island"); Check("Show notifications from all apps", S.IslandNotify, v => S.IslandNotify = v, Redo);
        Note("Pier then reads the notifications that apps give Windows. They stay on this PC: they are kept in memory until you have seen them, never saved, and never sent anywhere.");
        if (S.IslandNotify)
        {
            if (!_listing && !News.Allowed) { Note("Windows doesn't let Pier read notifications. You can allow it in Windows' privacy settings."); Push("Notification access, in Windows' settings", () => Shell.Open("ms-settings:privacy-notifications")); }
            Check("Show their text, not only the title", S.NotifyText, v => S.NotifyText = v); Check("A button that copies a sign-in code", S.NotifyCodes, v => S.NotifyCodes = v); Check("Keep Windows' own pop-ups away", S.NotifyAlone, v => S.NotifyAlone = v); Check("Show when Do Not Disturb is on, and count silent notifications", S.NotifyQuiet, v => S.NotifyQuiet = v);
            Note("Pier finds the code on this PC, keeps it nowhere, and marks it as secret when you copy it, so no clipboard history shows it.");
            Note("Buttons such as Reply or Answer are only in Windows' own pop-up and notification centre. Turn an app off below to keep its Windows pop-up instead.");
            if (!_listing) foreach (var a in Banners.Apps().OrderByDescending(a => a.At).Select(a => (Id: a.App, Entry: Catalog.Match(a.App, null))).Where(a => a.Entry != null).DistinctBy(a => a.Entry!.Id).Take(20)) Check(a.Entry!.Name, !S.NotifySkip.Contains(a.Id), v => { S.NotifySkip.Remove(a.Id); if (!v) S.NotifySkip.Add(a.Id); });
        }
        if (S.IslandNotify && !_listing && S.NotifyMuted.Count > 0) { Head("Muted apps"); foreach (var (id, until) in S.NotifyMuted.ToList()) NamedRow(Catalog.Match(id, null)?.Name ?? id, Ui.Label(until.Year == 9999 ? L.T("Always") : L.T("Until {0}", until.ToLocalTime().ToString("g")), 12, "SubText"), () => { S.NotifyMuted.Remove(id); Redo(); }); }
        if (S.IslandNotify) Note("To mute an app for an hour, until tomorrow or for good, right-click its notification in the island. Nothing of it comes up then, not even from Windows; it only waits in Windows' notification centre.");
        Head("Suggestions"); Check("Suggest what fits the moment", S.Hints, v => S.Hints = v, Redo);
        Note("The island then asks, for example, whether to pause the music when a call begins. It follows a few fixed rules and learns nothing. Say \"Not now\" three times in a row, or \"Never again\" once, and that one stops coming.");
        if (S.Hints) { foreach (var (kind, name) in Hints.Kinds) Check(name, !S.HintsOff.Contains(kind), v => { S.HintsOff.Remove(kind); S.HintNos.Remove(kind); if (!v) S.HintsOff.Add(kind); }); Note("At most five a day, and none in full screen, Do Not Disturb, focus or bedtime mode. Finished downloads don't count; they need \"Downloads\" in the island."); }
        Head("What fits the app in front"); Check("Offer it in the island", S.Offers, v => S.Offers = v, Redo);
        Note("Copy something and go to an app for writing: the island offers to paste it. Open a music player: it offers to play. After five seconds only a small symbol is left; point at it to open it again. In a browser there is only the symbol.");
        if (S.Offers)
        {
            if (!S.Island) Note("This needs the island, which is off."); foreach (var (kind, name) in Offers.Kinds) if (kind != "shelf" || !S.Shelves) Check(name, !S.OffersOff.Contains(kind), v => { S.OffersOff.Remove(kind); if (!v) S.OffersOff.Add(kind); });
            Check("Show the copied text itself", S.OfferText, v => S.OfferText = v); Note("Pier remembers only the last thing you copied, in memory, for ten minutes. Whatever a password manager marks as secret is never offered. When you click \"Paste\", Pier presses Ctrl+V for you; it sends no other keys.");
            if (S.OfferSkip.Count > 0) { Head("Apps in which pasting isn't offered"); foreach (var id in S.OfferSkip.ToList()) AppRow(id, null, () => { S.OfferSkip.Remove(id); Redo(); }); }
        }
    }
    /// <summary>A choice between small pictures of the island in the top bar.</summary>
    private void Pictures(string group, (string Key, string Name)[] choices, string now, Action<string> set, Func<string, FrameworkElement> sketch)
    {
        string head = _under0;
        var all = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(8) };
        foreach (var (key, name) in choices)
        {
            var bar = new Border { Height = 25, CornerRadius = new CornerRadius(4), Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x74, 0x8C), Color.FromRgb(0x8A, 0x6F, 0x86), 0), Child = sketch(key) }; var text = Ui.Label(name, 12.5); text.HorizontalAlignment = HorizontalAlignment.Center; text.Margin = new Thickness(0, 8, 0, 0);
            var b = new RadioButton { GroupName = group, Style = (Style)FindResource("Choice"), IsChecked = key == now, Margin = new Thickness(4), Content = new StackPanel { Children = { bar, text } } };
            AutomationProperties.SetName(b, L.T(name)); Ui.Switched(b, on => { if (!on) return; Touch(head); set(key); Changed(); }); all.Children.Add(b);
        }
        Line(all);
    }
    private async void ImportCalendar(StackPanel page)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Calendar files") + "|*.ics" }; if (d.ShowDialog(this) != true) return; var n = await Appointments.Import(d.FileName);
        Osd.Message(n == null ? "\uE783" : "\uE787", n == null ? L.T("This isn't a calendar file that Pier can read") : n == 1 ? L.T("1 appointment") : L.T("{0} appointments", n), null); if (n != null && IsLoaded) Again(page, IslandPage);
    }
    private void WorldClockList()
    {
        var list = new StackPanel(); var add = new ComboBox { MinWidth = 230, MaxWidth = 330, MaxDropDownHeight = 320 }; List<TimeZoneInfo> zones = new();
        void Fill()
        {
            list.Children.Clear(); add.IsEnabled = S.Clocks.Count < 6;
            foreach (var id in S.Clocks.ToList())
            {
                var name = Ui.Label("", 13); name.Text = WorldClocks.Find(id) is { } z ? WorldClocks.Place(z) : id; var off = Ui.Button(Ui.Glyph("\uE711", 10), () => { S.Clocks.Remove(id); Fill(); Changed(); }, new Thickness(8, 7, 8, 7)); System.Windows.Automation.AutomationProperties.SetName(off, L.T("Remove") + ": " + name.Text);
                var row = new DockPanel { Margin = new Thickness(16, 5, 14, 5) }; DockPanel.SetDock(off, Dock.Right); row.Children.Add(off); row.Children.Add(name); list.Children.Add(row);
            }
        }
        void Load() { if (zones.Count > 0) return; zones = TimeZoneInfo.GetSystemTimeZones().ToList(); add.ItemsSource = zones.Select(z => z.DisplayName).ToList(); } // only once it is needed
        add.DropDownOpened += (_, _) => Load(); add.GotKeyboardFocus += (_, _) => Load();
        add.DropDownClosed += (_, _) => { if (add.SelectedIndex < 0) return; string id = zones[add.SelectedIndex].Id; add.SelectedIndex = -1; if (S.Clocks.Contains(id)) return; S.Clocks.Add(id); Fill(); Changed(); };
        Fill(); Row("Add a time zone", add); Line(list);
    }
    /// <summary>The players that the user doesn't want to see, to take them back.</summary>
    private void Unheard(Action redo) { if (S.MusicSkip.Count == 0) return; Head("Players that aren't shown"); foreach (var id in S.MusicSkip.ToList()) AppRow(id, null, () => { S.MusicSkip.Remove(id); S.Save(); _app.Status.MediaAgain(); redo(); }); }
    private void SearchList(StackPanel page)
    {
        Head("Searches of my own"); Note("Type a word of yours and what you look for, for example: yt cats. Your browser opens that search. Pier itself sends nothing, but the site gets the words, as if you had typed them there.");
        foreach (var x in S.Searches.ToList()) NamedRow($"{x.Word}  ·  {x.Name}", Ui.Label(Searches.Page(x.Address, "x")?.Host ?? "", 12, "SubText"), () => { S.Searches.Remove(x); S.Save(); Again(page, LaunchpadPage); });
        TextBox Box(int most) => new() { Width = 230, MaxLength = most }; TextBox word = Box(12), name = Box(40), address = Box(2000); Row("Word to type", word); Row("Name of the site", name); Row("Address", address);
        Note("For the address, search for the word pier on the site, then copy the address from your browser and paste it here. Pier finds the place for your words by itself. You can also mark that place with {}.");
        Push("Add this search", () =>
        {
            string w = word.Text.Trim(), n = name.Text.Trim(), a = address.Text; void Say(string text, TextBox at) { MessageBox.Show(this, L.T(text), "Pier"); at.Focus(); }
            if (!Searches.Word(w)) { Say("Type one word of up to 12 letters and digits that isn't a command of Launchpad.", word); return; } if (S.Searches.Any(x => x.Word.Equals(w, StringComparison.CurrentCultureIgnoreCase))) { Say("You use this word already.", word); return; }
            if (Searches.Taken(a) is not { } good) { Say("This address has no place for your words. Search for the word pier on the site and copy the whole address.", address); return; } if (S.Searches.Count >= 40) return;
            S.Searches.Add(new WebSearch { Word = w, Name = n.Length > 0 ? n : Searches.Page(good, "x")!.Host, Address = good }); S.Save(); Again(page, LaunchpadPage);
        });
    }
    private void LaunchpadPage()
    {
        var page = _page; Check("Use Launchpad", S.Launchpad, v => S.Launchpad = v, () => { Changed(); Again(page, LaunchpadPage); }); if (!S.Launchpad) { Note("When it is off, its icon in the dock, the search button in the top bar and its menu entry are gone. Your folders and hidden apps are kept."); return; }
        Pick("Open it as", new[] { ("", "Full screen"), ("small", "Small search box") }, S.LaunchpadSmall ? "small" : "", v => S.LaunchpadSmall = v.Length > 0); Note("The small one grows with the results and leaves the rest of the screen as it is. Tab, or the button in it, opens the full screen with all apps.");
        Slide("Icon size", 40, 110, 6, S.LaunchpadIcon, v => S.LaunchpadIcon = v); Check("Search file names in my folders", S.SearchFiles, v => S.SearchFiles = v); Check("Search inside files", S.SearchInside, v => S.SearchInside = v); Note("Search looks in Desktop, Documents, Downloads, Pictures, Music and Videos. Nothing you type is stored. It also does sums, such as 15% of 240 or 5 km to miles."); Note("You can also type commands: timer 25, awake 60, stopwatch, dark, light, mute, volume 40, brightness 60, remind 14:30 Call the dentist, break, bedtime, limit chrome 45, extend, duplicate, main only, second only, now Finish the report."); Note("Drag one app onto another to make a folder. Right-click an app to hide it.");
        Note("Words inside files come from Windows' own search index on this PC. Which folders it covers is chosen in Windows' settings."); Push("Searching Windows, in Windows' settings", () => Shell.Open("ms-settings:cortana-windowssearch"));
        Head("Learning"); Check("Show what I use most first", S.LearnSearch, v => S.LearnSearch = v); Note("Pier counts how often you open each app, command and settings page from Launchpad. The counts stay on this PC. What you type and which files you open are never kept.");
        if (Learn.Any) { Button f = null!; f = Push("Forget what I used", () => { if (Learn.Forget()) f.IsEnabled = false; }); }
        Head("Suggested apps"); Check("Show apps that often come next", S.Suggested, v => S.Suggested = v, () => { S.Save(); Again(page, LaunchpadPage); }); Note("A line above your apps, from what you usually use at this time and after the app in front. It is worked out on this PC from Screen time, and nothing more is recorded."); if (S.Suggested && !W.Rules.Record) Note("This needs Screen time, which is off.");
        Head("Recently closed"); Check("Show the apps and folders I closed last", S.ReopenList, v => S.ReopenList = v); Note("Up to five, and only what isn't open again already. A click opens the app or folder again, not the document or the tabs that were in it. Pier keeps this in memory only, until it closes.");
        SearchList(page); Head("Short names"); Note("Right-click a search result in Launchpad to give it a short name, such as \"ff\" for Firefox.");
        foreach (var (key, text) in S.Aliases.OrderBy(a => a.Value, StringComparer.CurrentCultureIgnoreCase).ToList()) { string name = Search.Keyed(_app, key)?.Title ?? key; var edit = new Button { Content = text, MinWidth = 70, Padding = new Thickness(12, 4, 12, 4) }; AutomationProperties.SetName(edit, L.T("Short name") + ": " + text); edit.Click += (_, _) => LaunchpadWindow.AskShortName(_app, key, name, () => Again(page, LaunchpadPage)); NamedRow(name, edit, () => { S.Aliases.Remove(key); S.Save(); Again(page, LaunchpadPage); }); }
        if (S.LaunchpadHidden.Count > 0) { Button b = null!; b = Push(L.T("Show {0} hidden apps again", S.LaunchpadHidden.Count), () => { S.LaunchpadHidden.Clear(); b.IsEnabled = false; Changed(); }); }
    }
    private void ClipPage()
    {
        var page = _page; void Redo() => Again(page, ClipPage);
        Check("Remember what I copy", S.ClipHistory, v => S.ClipHistory = v, () => { Changed(); Redo(); });
        Note("Texts, links, files and pictures you copy. Click one in the list to copy it again. Everything stays on this PC, in memory only, and is gone when Pier closes. Whatever a password manager marks as secret is never kept. Turning this off deletes the list.");
        if (!S.ClipHistory) return;
        Row("Shortcut key", KeyBox("clipboard")); Push("Open the list", () => ClipWindow.Toggle(_app));
        Head("In the island"); if (!S.Island) Note("This needs the island, which is off."); Check("Show what I copied as cards", S.IslandClips, v => S.IslandClips = v, () => { Changed(); Redo(); });
        if (S.IslandClips) { Check("Show each copy for a moment", S.IslandClipNews, v => S.IslandClipNews = v); if (S.IslandClipNews) Check("Show the copied text itself", S.OfferText, v => S.OfferText = v); Check("The shortcut key opens the cards", S.IslandClipKey, v => S.IslandClipKey = v); if (S.Shelves) Note("Copied files and pictures are on the file shelf instead (Settings > Island). The whole list has everything."); }
        Note("Point at the island after copying something: click a card to copy it again, or \"Paste\" on it to put it into the app in use. With the shortcut key, choose with the arrow keys and Enter; press the key again for the whole list.");
        Head("What to keep"); Slide("How many", 10, 200, 10, S.ClipMost, v => S.ClipMost = v); Check("Pictures too", S.ClipPictures, v => S.ClipPictures = v);
        Check("Leave out what looks like a password or a key", S.ClipSecrets, v => S.ClipSecrets = v); Note("Also when the program it came from didn't mark it as secret. Pier knows the usual forms of access keys and random-looking passwords, but it can't recognise every password. You can still paste what was left out. Windows' own history (Win+V) decides for itself.");
        Check("Keep it after a restart", S.ClipKeep, v => S.ClipKeep = v); Note("Then the list is also saved in Pier's folder, encrypted so that only your Windows account can open it. Pictures are saved only if they are pinned.");
        Head("Apps to leave out"); foreach (var id in S.ClipSkip.ToList()) AppRow(id, null, () => { S.ClipSkip.Remove(id); Changed(); Redo(); });
        AddApp("Never keep anything from", S.ClipSkip, id => { S.ClipSkip.Add(id); Changed(); Redo(); }, () => Catalog.Apps.Select(a => (a.Id, a.Name)).ToList());
        Button b = null!; Head("Delete"); b = Push("Delete everything, also what is pinned", () => { _app.Clips?.Clear(true); b.IsEnabled = false; });
    }
    private void LookPage()
    {
        Pick("Appearance", new[] { ("system", "Match Windows"), ("light", "Light"), ("dark", "Dark") }, S.Appearance, v => S.Appearance = v);
        Pick("Look", new[] { ("", "Pier"), (Looks.Soft, "Soft") }, S.Look, v => S.Look = v); Note("Soft is rounder everywhere: the dock in separate parts, groups in the top bar, pop-ups and menus of glass, and an island that isn't black. All of it takes the highlight colour, which can be the one of your wallpaper."); Check("Let the pop-ups of the top bar spring open", S.PopSpring, v => S.PopSpring = v, S.Save); Check("Livelier movement in Soft: pop-ups, previews and folders grow out of their symbol, the light glides to the next window, the dock makes room, the top bar slides in parts, months and the clock roll over", S.Lively, v => S.Lively = v, S.Save);
        Colours("Highlight colour", new[] { ("", "Built in"), (Looks.Wall, "Colour of the wallpaper"), ("windows", "Match Windows"), ("#FF4C9BFF", "Blue"), ("#FF9B6BFF", "Purple"), ("#FFF0569B", "Pink"), ("#FFFF5A4F", "Red"), ("#FFFF9A3C", "Orange"), ("#FF3DBE6B", "Green"), ("#FF8E9299", "Grey") }, S.Accent, v => S.Accent = v);
        Pick("Theme", new[] { ("", "Built in") }.Concat(Theme.Available().Select(t => (t, t))).ToArray(), S.Theme, v => S.Theme = v); Slide("Rounded screen corners", 0, 40, 2, S.ScreenRadius, v => S.ScreenRadius = v);
        Head("Light and dark through the day"); var page = _page; Check("Switch between light and dark at set times", S.ThemeTimes, v => S.ThemeTimes = v, () => { Changed(); Again(page, LookPage); });
        if (S.ThemeTimes) { At("Dark from", S.DarkFrom, v => S.DarkFrom = v, Changed); At("Light from", S.LightFrom, v => S.LightFrom = v, Changed); }
        Note("Changes the theme of Windows and of the apps that follow it. A theme you choose yourself stays until the next change, and bedtime mode goes first. Your own theme comes back when you turn this off or close Pier.");
        Head("Warmer colours in the evening"); void Tint() { S.Save(); W.Theme(); } Check("Make all screens warmer at set times", S.Warm, v => S.Warm = v, () => { Tint(); Again(page, LookPage); });
        if (S.Warm) { At("From", S.WarmFrom, v => S.WarmFrom = v, Tint); At("Until", S.WarmTo, v => S.WarmTo = v, Tint); Slide("How warm, in percent", 10, 100, 5, Math.Round(S.WarmStrength * 100), v => S.WarmStrength = v / 100, Tint); }
        Note("The colours change slowly, over half an hour, and come back when Pier closes. Use either this or Windows' Night light. It doesn't work together with colour changes in Windows' Magnifier.");
        Head("Wallpaper through the day"); var path = Ui.Label(S.WallpaperFolder.Length > 0 ? S.WallpaperFolder : L.T("Off"), 12, "SubText"); path.MaxWidth = 320; Row("Folder of pictures", path);
        Push("Choose a folder of pictures…", () => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog() == true) { S.WallpaperFolder = path.Text = d.FolderName; Changed(); } });
        Push("Turn off and restore my wallpaper", () => { S.WallpaperFolder = ""; path.Text = L.T("Off"); Changed(); });
    }
    private void ShortcutsPage()
    {
        Note("Click a box and press the keys, for example Ctrl+Alt+Space. Press Delete to clear it. Windows tells Pier only about these combinations.");
        Push("Use the suggested keys", () => { Snapper.UseSuggested(S); Changed(); Retell(); });
        Note("Hold the keys for \"Switch windows\" or \"Switch apps in Stage Manager\", move with the arrow keys, and let go to switch.");
        var page = _page; Head("Apps"); Note("Opens the app, or brings it to the front. Press again for its next window, or to minimize the only one.");
        var apps = S.Hotkeys.Keys.Where(k => k.StartsWith(Actions.AppKey)).Union(_keyApps).OrderBy(k => Wellbeing.NameOf(k[Actions.AppKey.Length..]), StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var key in apps) AppRow(key[Actions.AppKey.Length..], KeyBox(key), () => { _keyApps.Remove(key); if (S.Hotkeys.Remove(key)) Changed(); Again(page, ShortcutsPage); });
        AddApp("Add an app", apps.Select(k => k[Actions.AppKey.Length..]), id => { _keyApps.Add(Actions.AppKey + id); Again(page, ShortcutsPage); }, () => Catalog.Apps.Select(a => (a.Id, a.Name)).ToList());
        Head("Commands");
        foreach (var (action, name) in Actions.Names.Where(n => n.Key is not ("calendar" or "clock") && (S.SnapFine || !n.Key.StartsWith("snap:") || !Snapper.Fine(n.Key[5..]))))
        {
            if (action == "snap:left") { Head("Place the active window"); Note("Press the same half again for two thirds, then one third."); }
            Row(name, KeyBox(action));
        }
    }
    private readonly HashSet<string> _keyApps = new(); // apps just added, which have no keys yet
    /// <summary>A box that takes the next key combination pressed in it.</summary>
    private TextBox KeyBox(string action)
    {
        string Now() => S.Hotkeys.GetValueOrDefault(action, ""); var box = new TextBox { Width = 230, IsReadOnly = true, Text = Now(), Tag = new KeyOf(action) };
        box.GotKeyboardFocus += (_, _) => _app.ChooseKeys(true); box.LostKeyboardFocus += (_, _) => { _app.ChooseKeys(false); box.Text = Now(); };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key; if (key == Key.Tab) return; e.Handled = true; var m = Ui.Held;
            if (key is Key.Delete or Key.Back && m == ModifierKeys.None) { if (S.Hotkeys.Remove(action)) Changed(); Retell(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
            string text = (m.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (m.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (m.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + (m.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + key;
            if (!Actions.Parse(text, out var mods, out uint code) || mods == 4) { box.Text = L.T("Add Ctrl, Alt or Win"); return; }
            if (Now() == text) { box.Text = text; if (!e.IsRepeat && Actions.On(S, action)) _app.PressKey(action); return; } // tried out at once
            if (!_app.KeyFree(mods, code)) { box.Text = L.T("Already used by another app"); return; }
            var others = Actions.UsedBy(S, mods, code, action); bool picture = StageKeys.Chosen(S).Any(k => k.Mods == mods && k.Key == code); string mine = Actions.NameOf(S, action);
            if (others.Count > 0 || picture)
            {
                string names = string.Join(", ", others.Select(o => Actions.NameOf(S, o)).Concat(picture ? new[] { L.T("Keys for the pictures") } : Array.Empty<string>()));
                if (!Sure(string.Format(L.T("{0} is already used for \"{1}\"."), text, names) + "\n\n" + string.Format(L.T("Use it for \"{0}\" instead? It then no longer works for \"{1}\"."), mine, names))) { box.Text = Now(); return; }
                Release(others);
            }
            S.Hotkeys[action] = text; Changed(); Retell();
        };
        return box;
    }
    private sealed record KeyOf(string Action);
    private bool Sure(string text) => MessageBox.Show(this, text, "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    /// <summary>Takes their keys away. An app keeps its line on the page, so that it can get another one.</summary>
    private void Release(IEnumerable<string> actions) { foreach (var a in actions) { S.Hotkeys.Remove(a); if (a.StartsWith(Actions.AppKey)) _keyApps.Add(a); } }
    /// <summary>The same shortcut can have a box on two pages, and one can lose its key to another.</summary>
    private void Retell()
    {
        void Look(DependencyObject o) { if (o is TextBox { Tag: KeyOf k } b) b.Text = S.Hotkeys.GetValueOrDefault(k.Action, ""); else foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) Look(c); }
        foreach (var p in _pages) Look(p.Page);
    }
    /// <summary>Changes the keys for the pictures of Stage Manager, unless they belong to something else and the user wants to leave it so.</summary>
    private void PictureKeys(Action set, Action back)
    {
        set(); var lost = StageKeys.Chosen(S).SelectMany(k => Actions.UsedBy(S, k.Mods, k.Key)).Distinct().ToList(); if (lost.Count == 0) return; back(); // nothing may be saved while the question is open
        if (Sure(L.T("Some of these keys are already used:") + "\n\n" + string.Join("\n", lost.Select(a => S.Hotkeys[a] + ": " + Actions.NameOf(S, a))) + "\n\n" + L.T("Use them for the pictures instead? They then no longer work for what is listed here."))) { set(); Release(lost); Retell(); }
    }
    private void ScenesPage()
    {
        var page = _page; void Redo() => Again(page, ScenesPage); void Keep() { S.Save(); _app.Cueing(); } Note("A scene sets several things at once, such as \"Work\" or \"Film\". Start it here, with a shortcut key or by its name in Launchpad. What you leave at \"Don't change\" stays as it is.");
        var name = new TextBox { Width = 230, MaxLength = 40 }; Row("Name for a new scene", name); Push("Make a scene", () => { if (Scenes.Add(_app, name.Text) != null) Redo(); else MessageBox.Show(this, L.T("Type a name that isn't used yet."), "Pier"); });
        var same = ("", "Don't change"); var outputs = S.Scenes.Count > 0 ? _app.Status.Audio.Devices().Select(d => (d.Id, d.Name)).ToList() : new();
        foreach (var x in S.Scenes.ToList())
        {
            Head(x.Name); var open = new Button { Content = L.T("Start"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) }; open.Click += (_, _) => Scenes.Run(_app, x); NamedRow(L.T("Shortcut key"), new StackPanel { Orientation = Orientation.Horizontal, Children = { open, KeyBox(x.Id) } }, () => { Scenes.Remove(_app, x.Id); Redo(); }); AutomationProperties.SetName(open, L.T("Start") + ": " + x.Name);
            Pick("Window layout", new[] { same }.Concat(S.Layouts.Select(l => (l.Id, l.Name))).ToArray(), x.Layout, v => x.Layout = v, Keep);
            var sound = new[] { same }.Concat(outputs).ToList(); if (x.Output.Length > 0 && outputs.All(o => o.Id != x.Output)) sound.Add((x.Output, x.OutputName)); Pick("Sound output", sound.ToArray(), x.Output, v => { x.Output = v; x.OutputName = sound.Find(o => o.Item1 == v).Item2 ?? ""; }, Keep);
            Pick("Power mode", PowerMode.Modes, x.Power, v => x.Power = v, Keep); Pick("Theme of Windows", new[] { same, ("light", "Light"), ("dark", "Dark") }, x.Theme, v => x.Theme = v, Keep);
            Slide("Focus timer, in minutes (0: don't start it)", 0, 120, 5, x.Focus, v => x.Focus = v, Keep);
            Pick("Start by itself", Cues.All, x.When, v => { x.Of = x.OfName = ""; if (Cues.Single(v)) foreach (var o in S.Scenes) if (o.When == v) o.When = ""; x.When = v; }, () => { Keep(); Redo(); });
            if (x.When == "time") { At("Time", x.At, v => x.At = v, Keep); Pick("Days", new[] { ("", "Every day"), ("work", "Monday to Friday"), ("end", "Saturday and Sunday") }, x.Days, v => x.Days = v, Keep); }
            else if (x.When is "app" or "gone") { if (x.Of.Length > 0) AppRow(x.Of, null, () => { x.Of = ""; Keep(); Redo(); }); else AddApp("Which app", Array.Empty<string>(), id => { x.Of = id; Keep(); Redo(); }, () => Catalog.Apps.Concat(_app.Tracker.Windows.Select(w => w.App).Where(a => a.IsProgram)).DistinctBy(a => a.Id).Select(a => (a.Id, a.Name)).ToList()); }
            else if (x.When == "device") { var known = new[] { ("", "Choose…") }.Concat(_app.Devices.Select(d => (d.Id, d.Name))).ToList(); if (x.Of.Length > 0 && known.All(d => d.Item1 != x.Of)) known.Add((x.Of, x.OfName)); Pick("Which device", known.ToArray(), x.Of, v => { x.Of = v; x.OfName = known.Find(d => d.Item1 == v).Item2; }, Keep); if (known.Count == 1) Note("Connect the device once, then open this page again to choose it."); }
        }
        if (S.Scenes.Count > 0) Note("A window layout also starts apps that aren't open, and minimizes the others. You make layouts on the page \"Windows\".");
        if (S.Scenes.Any(x => x.When.Length > 0)) Note("A scene starts by itself only while Pier runs, and says what started it. For half a minute after any scene, no app or device starts another one. While an app fills the screen, the window layout is left out.");
    }
    private void ProfilesPage()
    {
        var all = Profiles.All(); Note("Each profile keeps its own dock and settings, for example one for work and one for home. Language and shortcut keys are shared.");
        if (all.Count > 0)
        {
            var use = new ComboBox { MinWidth = 230, MaxWidth = 330, ItemsSource = all, SelectedIndex = all.FindIndex(n => n.Equals(S.Profile, StringComparison.OrdinalIgnoreCase)) }; use.SelectionChanged += (_, _) => { if (use.SelectedItem is string n) Dispatcher.BeginInvoke(() => Profiles.Switch(_app, n)); }; Row("In use now", use);
        }
        void Again() { Close(); _app.ShowSettings(); _app.OpenSettings("Profiles"); }
        var name = new TextBox { Width = 230, MaxLength = 40 }; Row("Name for a new profile", name);
        Push("Make a profile from the current settings", () => { if (Profiles.Create(_app, name.Text)) Again(); else MessageBox.Show(this, L.T("Type a name that isn't used yet."), "Pier"); });
        if (all.Count == 0) return;
        Head("Switch by itself"); var none = new[] { ("", "Don't change") }.Concat(all.Select(n => (n, n))).ToArray();
        Pick("With one screen", none, S.ProfileOne, v => S.ProfileOne = v); Pick("With more screens", none, S.ProfileMany, v => S.ProfileMany = v);
        var others = all.Where(n => !n.Equals(S.Profile, StringComparison.OrdinalIgnoreCase)).ToList(); if (others.Count == 0) return;
        Head("Delete"); foreach (var n in others) Push(L.T("Delete {0}", n), () => { if (MessageBox.Show(this, L.T("Delete the profile {0}?", n), "Pier", MessageBoxButton.OKCancel) == MessageBoxResult.OK) { Profiles.Delete(_app, n); Again(); } });
    }
    /// <summary>Asks before a file is loaded that could start programs or reach other computers: it may not be the user's own.</summary>
    private bool Trusted(Settings s)
    {
        var all = s.Reaches(S); if (all.Count == 0) return true; string list = string.Join("\n", all.Take(8).Select(x => "•  " + Signals.Plain(x))) + (all.Count > 8 ? "\n…" : "");
        return MessageBox.Show(L.T("This file can start programs or open places on the network:") + "\n\n" + list + "\n\n" + L.T("Load it only if it is yours or from someone you trust."), "Pier", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    }
    private void GeneralPage()
    {
        Check("Start when I sign in", Startup.Enabled, v => Startup.Enabled = v);
        Pick("Language", L.Choices(), S.Language, v => S.Language = v); Note("Reopen this window after changing the language.");
        Head("Animations and resources"); Pick("Mode", Motion.Modes, S.Mode, v => S.Mode = v); Pick("On battery", new[] { ("", "The same mode") }.Concat(Motion.Modes).ToArray(), S.ModeBattery, v => S.ModeBattery = v);
        Note("Balanced: every animation, with as little memory and processor use as possible. Performance: the graphics card draws everything, always at the full speed of the screen, also on battery; this needs more memory, but less of the processor while something moves. Efficient: short, simple movements, icons that light up instead of growing, no blur and no reflections, with the least use of processor, graphics card and memory. While Windows saves battery, nothing moves.");
        Head("Preview"); Check("Show a file large with the space bar", S.Peek, v => S.Peek = v); Note("In Launchpad after you chose a file with the arrow keys, in a folder of the dock, and on the file shelf while the pointer is on a file. It shows pictures, texts, PDF pages and what is in a folder. The space bar or Esc closes it.");
        Head("External monitors"); Check("Change the brightness of external monitors", S.MonitorBrightness, v => S.MonitorBrightness = v); Note("Adds a slider for each monitor to the quick settings. The brightness keys in Shortcuts then change the screen with the window in use. Not every monitor allows it, and a few react badly, so save your work before the first try. If Windows stops while a monitor is tried, Pier turns this off again.");
        var outputs = _app.Status.Audio.Devices();
        if (outputs.Count > 0) { Head("Sound outputs"); foreach (var d in outputs) Check(d.Name, !S.SkipOutputs.Contains(d.Id), on => { S.SkipOutputs.Remove(d.Id); if (!on) S.SkipOutputs.Add(d.Id); }); Note("The key for \"Next sound output\" in Shortcuts goes through the outputs that are on here. Only connected ones are listed."); }
        Head("Power mode"); Pick("When plugged in", PowerMode.Modes, S.PowerPlugged, v => S.PowerPlugged = v); Pick("On battery", PowerMode.Modes, S.PowerBattery, v => S.PowerBattery = v);
        var here = _page; void Redo() { Changed(); Again(here, GeneralPage); }
        Head("Keep the PC awake"); Check("While I wait for a job (\"Tell me when it's done\")", S.AwakeWaits, v => S.AwakeWaits = v); Check("While something plays", S.AwakePlays, v => S.AwakePlays = v); Check("While an app fills the screen", S.AwakeFull, v => S.AwakeFull = v);
        Check("At certain times", S.AwakeTimed, v => S.AwakeTimed = v, Redo); if (S.AwakeTimed) { At("From", S.AwakeFrom, v => S.AwakeFrom = v, Changed); At("Until", S.AwakeTo, v => S.AwakeTo = v, Changed); }
        foreach (var id in S.AwakeApps.ToList()) AppRow(id, null, () => { S.AwakeApps.Remove(id); Redo(); }); AddApp("While this app is open", S.AwakeApps, id => { S.AwakeApps.Add(id); Redo(); }); if (Power.Read().HasBattery || _listing) Check("Only with the charger", S.AwakePlugged, v => S.AwakePlugged = v);
        Note("The symbol in the top bar says why the PC stays awake, and turns it off. The screen may still go dark. For one time only, type in Launchpad, for example: awake while blender.");
        Push("Run the first setup again", () => { Close(); _app.ShowWelcome(); });
        Head("Backup");
        Push("Save my settings to a file…", () => { var d = new Microsoft.Win32.SaveFileDialog { FileName = "pier-settings.json", Filter = "Pier settings|*.json" }; if (d.ShowDialog() == true && !S.Export(d.FileName)) MessageBox.Show(L.T("Couldn't write that file."), "Pier"); });
        Push("Load settings from a file…", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Pier settings|*.json" }; if (d.ShowDialog() != true) return; if (Settings.Import(d.FileName) is { } s) { if (Trusted(s)) { _app.Replace(s); _app.Past.Look(L.T("Load settings from a file…").TrimEnd('…'), 0); Close(); } } else MessageBox.Show(L.T("That file isn't a Pier settings file."), "Pier"); });
        Push("Reset everything", () => { if (MessageBox.Show(L.T("Reset all Pier settings, including pinned apps?"), "Pier", MessageBoxButton.OKCancel) == MessageBoxResult.OK) { _app.Replace(new Settings()); _app.Past.Look(L.T("Reset everything"), 0); Close(); } });
        Head("Privacy"); Note("Pier never connects to the internet. Everything it saves is in this folder:"); Push("Open settings folder", () => { Directory.CreateDirectory(Settings.ThemesDir); Shell.Open(Settings.Dir); });
    }
}
