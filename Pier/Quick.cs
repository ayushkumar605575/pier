using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace Pier;

/// <summary>What the quick settings hold: Pier's own switches in the order of the user, and actions and apps that the user added. Wi-Fi, Bluetooth and the sliders stay above them.</summary>
internal static class Quick
{
    internal static readonly (string Key, string Name, string Glyph)[] All =
    {
        ("dark", "Dark", "\uE793"), ("stage", "Stage Manager", "\uE7C4"), ("awake", "Keep the PC awake", Awake.Glyph), ("layouts", "Window layouts", Layouts.Glyph), ("night", "Night light", "\uF08C"), ("focus", "Focus", "\uE708"),
        ("airplane", "Airplane mode", "\uE709"), ("second", "Second screen", "\uEBC6"), ("hotspot", "Hotspot", Switches.Shared),
    };
    /// <summary>In front of an action that the user added.</summary>
    internal const string Own = "do:"; private const int Most = 24; private static readonly string[] Standard = All.Select(a => a.Key).ToArray();

    internal static List<string> Of(IEnumerable<string> saved) => BarSymbols.Of(saved, Standard, k => k.StartsWith(Own, StringComparison.Ordinal) && Actions.Exists(k[Own.Length..]));
    internal static List<string> Kept(IEnumerable<string> order) { var o = Of(order).Take(Standard.Length + Most).ToList(); return o.SequenceEqual(Standard) ? new() : o; }
    /// <summary>Those that show, without what belongs to a layout or scene that is gone.</summary>
    internal static List<string> Shown(Settings s, IEnumerable<string> order, ICollection<string> hidden) => order.Where(k => !hidden.Contains(k) && !Gone(s, k)).ToList();
    internal static bool Gone(Settings s, string key) => key.StartsWith(Own, StringComparison.Ordinal) && key[Own.Length..] is var a && (a.StartsWith(Layouts.Key) ? Layouts.Find(s, a) == null : a.StartsWith(Scenes.Key) ? Scenes.Find(s, a) == null : a.StartsWith(StageSets.Key) ? StageSets.Find(s, a) == null : a.StartsWith(OwnPlaces.Key) && OwnPlaces.Find(s, a) == null);

    internal static string Name(Settings s, string key) => key.StartsWith(Own, StringComparison.Ordinal) ? Actions.NameOf(s, key[Own.Length..]) : L.T(All.First(a => a.Key == key).Name);
    private static string Glyph(string key)
    {
        if (!key.StartsWith(Own, StringComparison.Ordinal)) return All.First(a => a.Key == key).Glyph; string a = key[Own.Length..];
        return a.StartsWith(Layouts.Key) ? Layouts.Glyph : a.StartsWith(Scenes.Key) ? Scenes.Glyph : a.StartsWith("snap:") || a.StartsWith(OwnPlaces.Key) ? "\uE737" : a switch
        {
            "mute" => "\uE74F", "volup" or "voldown" => "\uE767", "output" => "\uE7F5", "micmute" => "\uE720", "lock" => "\uE72E", "screenoff" => "\uE7E8", "clipboard" => "\uF0E3", "focus" or "stopwatch" => "\uE916", "bedtime" => "\uE708", "dim" or "brightup" or "brightdown" => "\uE706",
            "launchpad" => "\uF0E2", "awake" => Awake.Glyph, "todo" => "\uE73E", "mirror" => "\uE722", "calendar" => "\uE787", "clock" => "\uE823", "island" => "\uEC11", "dock" or "taskbar" => "\uE75B", "desktop" or "desktophere" => "\uE7F4", "profile" => "\uE77B", _ => "\uE945"
        };
    }
    /// <summary>Its symbol, or the picture of an app.</summary>
    internal static FrameworkElement Icon(string key, double size)
    {
        if (!key.StartsWith(Own + Actions.AppKey, StringComparison.Ordinal) || Catalog.Find(key[(Own + Actions.AppKey).Length..]) is not { } app) return Ui.Glyph(Glyph(key), size);
        var im = new Image { Width = size + 5, Height = size + 5 }; Fill(); return im;
        async void Fill() => im.Source = await Icons.GetAsync(app.ShellPath, app.Name, 48);
    }

    /// <summary>All of them, as tiles or, in the plain look, as lines. Also the picture in Settings, where nothing can be clicked.</summary>
    internal static UIElement Draw(App app, List<string> keys, Action<string> press)
    {
        var s = app.Settings; bool? On(string key) => key switch { "dark" => Theme.SystemIsDark(), "stage" => s.Stage, "awake" => app.Awake.On, _ => null };
        if (Looks.On) return Looks.Rows(4, keys.Select(k => { var at = new Border { Child = Tile(k, On(k)) }; if (k == "hotspot") Later(async () => { if (await Switches.Sharing() == true) at.Child = Tile(k, true); }); return (UIElement)at; }).ToArray());
        var p = new StackPanel(); foreach (var k in keys) { if (k == "second") { Second(); continue; } var at = new Border { Child = Line(k, On(k)) }; p.Children.Add(at); if (k == "hotspot") Later(async () => at.Child = Line(k, await Switches.Sharing())); } return p;
        Border Tile(string k, bool? on) => Looks.Small(Icon(k, 17), Name(s, k), on, () => press(k));
        Border Line(string k, bool? on)
        {
            string name = k switch { "dark" => L.T(on == true ? "Switch Windows to light" : "Switch Windows to dark"), "stage" => L.T(on == true ? "Turn off Stage Manager" : "Turn on Stage Manager"), "awake" when on == true => Name(s, k) + ": " + app.Awake.Text, "hotspot" when on != null => Name(s, k) + ": " + L.T(on == true ? "On" : "Off"), _ => Name(s, k) };
            var icon = Icon(k, 14); icon.HorizontalAlignment = HorizontalAlignment.Left; var text = Ui.Label("", 13); text.Text = name; text.TextTrimming = TextTrimming.CharacterEllipsis; text.Margin = new Thickness(26, 0, 0, 0); var b = Ui.Button(new Grid { Children = { icon, text } }, () => press(k), new Thickness(7, 6, 7, 6)); AutomationProperties.SetName(b, name); return b;
        }
        void Second()
        {
            var label = Ui.Label("Second screen", 12, "SubText"); label.Margin = new Thickness(7, 8, 0, 2); p.Children.Add(label); var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var (_, t, how) in Search.Projection) row.Children.Add(Ui.Button(Ui.Label(t, 12), () => press("second " + how))); p.Children.Add(row);
        }
        static async void Later(Func<Task> then) => await then();
    }
}

/// <summary>
/// Bluetooth and the hotspot, on and off. Windows is asked only while the quick settings are open and when one is pressed. The hotspot never goes on without a question, because it shares
/// the connection with others, and Bluetooth doesn't go off without one while a device is connected: it may be the mouse. The name and the password of the hotspot stay with Windows.
/// </summary>
internal static class Switches
{
    internal const string Shared = "\uE88A"; private static bool _busy;

    private static async Task<Radio?> Find()
    {
        try { return await Task.Run(async () => (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth)); } catch (Exception e) when (Player.Odd(e)) { return null; }
    }
    /// <summary>Null on a PC without Bluetooth.</summary>
    internal static async Task<bool?> Bluetooth() => await Find() is { } r ? r.State == RadioState.On : null;
    /// <summary>Null if this PC can't share its connection now.</summary>
    internal static Task<bool?> Sharing() => Task.Run(() => { try { return Manager() is { } m ? m.TetheringOperationalState is TetheringOperationalState.On or TetheringOperationalState.InTransition : (bool?)null; } catch (Exception e) when (Player.Odd(e)) { return null; } });
    private static NetworkOperatorTetheringManager? Manager() =>
        NetworkInformation.GetInternetConnectionProfile() is { } p && NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(p) == TetheringCapability.Enabled ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(p) : null;

    internal static async void FlipBluetooth(App app)
    {
        if (_busy) return; _busy = true;
        try
        {
            if (await Find() is not { } r) { Shell.Open("ms-settings:bluetooth"); return; } bool on = r.State != RadioState.On;
            if (!on && await Pier.Bluetooth.ReadAsync() is { Count: > 0 } all && !Frozen.Sure(app, L.T("Turn off Bluetooth?") + "\n\n" + L.T("Connected now: {0}. A Bluetooth mouse or keyboard stops working until you turn it on again.", string.Join(", ", all.Select(d => d.Name))))) return;
            bool done = false; try { done = await Task.Run(async () => await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed && await r.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed); } catch (Exception e) when (Player.Odd(e)) { }
            if (done) Osd.Message("\uE702", L.T(on ? "Bluetooth is on" : "Bluetooth is off"), null); else Osd.Message("\uE783", L.T("Windows didn't allow this"), () => Shell.Open("ms-settings:bluetooth"));
        }
        finally { _busy = false; }
    }
    internal static async void FlipHotspot(App app)
    {
        const string Page = "ms-settings:network-mobilehotspot"; if (_busy) return; _busy = true;
        try
        {
            if (await Sharing() is not { } was) { Shell.Open(Page); return; }
            if (!was && !Frozen.Sure(app, L.T("Turn on the hotspot?") + "\n\n" + L.T("Devices nearby that know its password can then use the internet connection of this PC."))) return;
            bool done = false; try { done = await Task.Run(async () => Manager() is { } m && (await (was ? m.StopTetheringAsync() : m.StartTetheringAsync())).Status == TetheringOperationStatus.Success); } catch (Exception e) when (Player.Odd(e)) { }
            if (done) Osd.Message(Shared, L.T(was ? "The hotspot is off" : "The hotspot is on. Click for its name and password."), was ? null : () => Shell.Open(Page)); else Osd.Message("\uE783", L.T("Windows didn't allow this"), () => Shell.Open(Page));
        }
        finally { _busy = false; }
    }
}

public sealed partial class TopBarWindow
{
    /// <summary>One of the quick settings was chosen.</summary>
    private void Press(string key)
    {
        void Shut() => Ui.CloseOwned(_hwnd); ContextMenu m;
        switch (key)
        {
            case "awake": AwakeMenu(null); return;
            case "layouts": m = new ContextMenu(); Layouts.Fill(m, _app); Ui.Open(this, m, null); return;
            case "second": m = new ContextMenu(); foreach (var (_, t, how) in Search.Projection) m.Items.Add(Ui.Item(t, () => Search.Project(how))); Ui.Open(this, m, null); return;
        }
        Shut();
        switch (key)
        {
            case "dark": Actions.ToggleDark(); break; case "stage": Actions.Run("stage"); break; case "hotspot": Switches.FlipHotspot(_app); break;
            case "night": Shell.Open("ms-settings:nightlight"); break; case "focus": Shell.Open("ms-settings:quiethours"); break; case "airplane": Shell.Open("ms-settings:network-airplanemode"); break;
            default: if (key.StartsWith("second ")) Search.Project(key[7..]); else Later(key[Quick.Own.Length..]); break;
        }
        static async void Later(string action) { await Task.Delay(120); Actions.Run(action); } // the window in use has the keyboard again by then
    }
    private UIElement QuickOnes() { var s = _app.Settings; return Quick.Draw(_app, Quick.Shown(s, Quick.Of(s.QuickOrder), s.QuickHidden), Press); }
}

public sealed partial class SettingsWindow
{
    private (List<string> Order, HashSet<string> Hidden)? _quick; // changed in the list, but not applied yet
    /// <summary>The quick settings, to be put in order, hidden and added to, with a picture of them beside the list. They follow only with "Apply".</summary>
    private void QuickList()
    {
        if (_listing) foreach (var a in Quick.All) Listed(a.Name); var page = _page; var (order, hidden) = _quick ?? (Quick.Of(S.QuickOrder), S.QuickHidden.ToHashSet()); order.RemoveAll(k => Quick.Gone(S, k)); Button apply = null!, reset = null!;
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 4), Background = Brushes.Transparent }; var picture = new Border { Width = 312, Padding = new Thickness(8), LayoutTransform = new ScaleTransform(0.52, 0.52), IsHitTestVisible = false }.Themed(Border.BackgroundProperty, "Panel").Themed(Border.CornerRadiusProperty, "R14");
        void Tell()
        {
            bool news = !Quick.Kept(order).SequenceEqual(Quick.Kept(S.QuickOrder)) || !hidden.SetEquals(S.QuickHidden); _quick = news ? (order, hidden) : null; apply.IsEnabled = news; reset.IsEnabled = Quick.Kept(order).Count > 0 || hidden.Count > 0;
            if (!_listing) picture.Child = Quick.Draw(_app, Quick.Shown(S, order, hidden), _ => { });
        }
        void Fill() => Lines(list, order, k => (Quick.Name(S, k), Quick.Icon(k, 14)), null, Tell, k =>
        {
            string said = Quick.Name(S, k); var shows = new CheckBox { IsChecked = !hidden.Contains(k), Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(shows, said); Ui.Switched(shows, on => { Touch(said); if (on) hidden.Remove(k); else hidden.Add(k); Tell(); });
            if (!k.StartsWith(Quick.Own)) return new[] { shows }; var off = Ui.Button(Ui.Glyph("\uE711", 10), () => { order.Remove(k); hidden.Remove(k); Fill(); Tell(); }, new Thickness(8, 6, 8, 6)); off.ToolTip = L.T("Remove"); AutomationProperties.SetName(off, L.T("Remove") + ": " + said); return new FrameworkElement[] { off, shows };
        });
        apply = Choice("Apply", () => { S.QuickOrder = Quick.Kept(order); S.QuickHidden = Quick.Of(order).Where(hidden.Contains).ToList(); S.Save(); Tell(); }); reset = Choice("Standard order", () => { order.Clear(); order.AddRange(Quick.Of(Array.Empty<string>())); hidden.Clear(); Fill(); Tell(); });
        Fill(); var says = Ui.Label("This is how it will look", 11.5, "SubText"); says.HorizontalAlignment = HorizontalAlignment.Center; says.Margin = new Thickness(0, 6, 0, 0); var side = new StackPanel { Margin = new Thickness(2, 10, 12, 10), Children = { picture, says } };
        DockPanel.SetDock(side, Dock.Right); Line(new DockPanel { Children = { side, list } }); void Add(string key) { if (!order.Contains(key)) order.Add(key); _quick = (order, hidden); Again(page, BarPage); }
        AddApp("Add an action", order.Where(k => k.StartsWith(Quick.Own)).Select(k => k[Quick.Own.Length..]), a => Add(Quick.Own + a), () => Actions.Names.Keys.Where(a => Actions.On(S, a)).Concat(S.Scenes.Select(x => x.Id)).Concat(S.Layouts.Select(x => x.Id)).Select(a => (a, Actions.NameOf(S, a))).OrderBy(a => a.Item2, StringComparer.CurrentCultureIgnoreCase).ToList());
        AddApp("Add an app", order.Where(k => k.StartsWith(Quick.Own + Actions.AppKey)).Select(k => k[(Quick.Own + Actions.AppKey).Length..]), id => Add(Quick.Own + Actions.AppKey + id), () => Catalog.Apps.Select(a => (a.Id, a.Name)).ToList());
        Line(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 14, 8), Children = { reset, apply } }); Tell();
    }
    private static Button Choice(string t, Action click) { var b = new Button { Content = L.T(t), MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) }; b.Click += (_, _) => click(); return b; }
}
