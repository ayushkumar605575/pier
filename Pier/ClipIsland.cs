using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// The clipboard history in the island (ClipIsland.cs). A copy shows for a moment what it is; for ten minutes a small sign is left; the open island has the
/// recent ones as cards in a row. It holds nothing itself: everything is asked of Clips, and goes with it.
/// </summary>
internal sealed partial class IslandState
{
    private DispatcherTimer? _recent; private DateTime _copied; private bool _shelved; private Clips? _demoClips;
    public Clips? Clips => _demoClips ?? _app.Clips;
    /// <summary>There is something to show, and the user wants it here.</summary>
    public bool HasClips => _app.Settings.IslandClips && Copies.Any();
    /// <summary>Files and pictures go to the shelf, so that nothing is here twice.</summary>
    public bool Splits => _app.Settings.Shelves;
    /// <summary>The shelf has a row for what came by itself, copies or screenshots, above what is kept.</summary>
    public bool Both => Splits || _app.Settings.Shoots;
    /// <summary>What the island shows of the history. The list has all of it.</summary>
    public IEnumerable<Clip> Copies => Clips is not { Whole: true } c ? Enumerable.Empty<Clip>() : Splits ? c.Items.Where(x => x.Text != null) : c.Items;
    public Clip? Newest => Copies.FirstOrDefault();
    /// <summary>Something was copied not long ago, so its sign stays for a while.</summary>
    public bool Recent => _demoClips != null || _recent?.IsEnabled == true;
    /// <summary>Who points at the island now probably wants what was just copied.</summary>
    public string? JustCopied => DateTime.Now - _copied >= TimeSpan.FromMinutes(1) ? null : _shelved ? "shelf" : HasClips ? "clips" : null;
    /// <summary>Opened by a key: the cards are there whatever else is going on.</summary>
    public bool Asked { get; set; }
    /// <summary>The offer for the app in front is about the last copy. It then has the cards, too, so they need no place of their own. A picture that is on the shelf isn't among them.</summary>
    public bool ClipOffered => Fitting?.Clip is { } c && !Shelved(c);
    /// <summary>This copy is on the shelf and not among the cards.</summary>
    public bool Shelved(Clip c) => c.Text == null && (Splits || c.Shot);

    public void Copied(Clip c, bool shelved)
    {
        if (!shelved && !HasClips) return; Mark(shelved); if (!_app.Settings.IslandClipNews || Now is { Clip: null } /* a message or a suggestion is more important */ || !Show(new Brief("", "", null, null, false, null, null, c), 1900)) Tell();
    }
    /// <summary>Pier itself copied it (a code that the mirror read, or an entry of the list), and what did that has told it already. Only the sign is left.</summary>
    public void Copied() { if (!HasClips) return; Mark(false); Tell(); }
    private void Mark(bool shelved) { _copied = DateTime.Now; _shelved = shelved; if (!shelved) Linger(); }
    private void Linger()
    {
        if (_recent == null) { _recent = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(10) }; _recent.Tick += (_, _) => { _recent.Stop(); Tell(); }; }
        _recent.Stop(); _recent.Start();
    }
    /// <summary>Made-up copies, for pictures only.</summary>
    internal void DemoClips(Clips? c, bool moment = false) { _demoClips = c; Now = moment && c != null ? new Brief("", "", null, null, false, null, null, c.Items[0]) : null; Tell(); }
}

internal sealed partial class IslandWindow
{
    private const double CardWide = 116, CardHigh = 94, CardGap = 8, StripWide = 412; private const int MostCards = 24;
    private static Brush Card = Ink("#FF1D1D20"), CardOver = Ink("#FF2A2A2E"); private static readonly Brush Shade = Ink("#D9141416"); private static Brush FadeLeft => Fade(0, true); private static Brush FadeRight => Fade(1, true);
    /// <summary>From the colour of the island to nothing.</summary>
    private static Brush Fade(double from, bool across) { var c = (Application.Current.Resources["Island"] as SolidColorBrush)?.Color ?? Colors.Black; var b = new LinearGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B), across ? new Point(from, 0) : new Point(0, from), across ? new Point(1 - from, 0) : new Point(0, 1 - from)); b.Freeze(); return b; }
    private Strip? _strip; private Spring _belt;

    // ---- what a copy looks like ----------------------------------------------------------------------------

    private static readonly Regex Hex = new("^#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Rgb = new(@"^rgba?\(\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*,\s*([0-9]{1,3})\s*(,\s*[0-9.]+%?\s*)?\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>The colour that a text such as #4C9BFF or rgb(76, 155, 255) means. How transparent it is doesn't matter here.</summary>
    internal static Color? ColourOf(string? text)
    {
        if (text is not { Length: >= 4 and < 40 }) return null; string t = text.Trim();
        if (Hex.IsMatch(t)) { string h = t.Length == 4 ? string.Concat(t.Skip(1).Select(c => $"{c}{c}")) : t.Substring(1, 6); byte At(int i) => byte.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture); return Color.FromRgb(At(0), At(2), At(4)); }
        if (Rgb.Match(t) is { Success: true } m) { int V(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture); if (V(1) < 256 && V(2) < 256 && V(3) < 256) return Color.FromRgb((byte)V(1), (byte)V(2), (byte)V(3)); }
        return null;
    }
    private static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static bool Bright(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 150;
    private static string Sign(Clip c) => c.Picture != null ? "\uE91B" : c.Files != null ? c.Cut ? "\uE8C6" : "\uE8B7" : c.IsLink ? "\uE71B" : "\uE8D2";
    private (Clip? Of, ImageSource? Img) _face; // the newest picture, small: its sign is drawn again whenever anything changes
    /// <summary>A copy in the size of a sign: the picture itself, the colour, or what kind of thing it is.</summary>
    private FrameworkElement Token(Clip c, double size)
    {
        bool plain = !_app.Settings.OfferText; var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (!plain && ColourOf(c.Text) is { } colour) { b.CornerRadius = new CornerRadius(size / 2); b.Background = Solid(colour); b.BorderBrush = Grey; b.BorderThickness = new Thickness(1); return b; }
        if (!plain && c.Picture != null) { Fill(); return b; }
        if (!plain && c.Shot) { Load(); return b; }
        var t = Ui.Glyph(c.Shot ? "\uE91B" : c.Files != null && _app.Settings.IslandShelf && !_state.Splits ? "\uE8C8" /* a folder is the sign of the shelf */ : Sign(c), size * 0.72); t.Foreground = Blue; t.HorizontalAlignment = HorizontalAlignment.Center; return t;
        async void Load() { if (await Icons.PictureAsync(c.Files![0], (int)Math.Ceiling(28 * _mon.Scale)) is { } img) b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; }
        async void Fill() { if (_face.Of != c) _face = (c, await ClipWindow.Small(c.Picture!, (int)Math.Ceiling(28 * _mon.Scale))); if (_face.Of == c && _face.Img != null) b.Background = new ImageBrush(_face.Img) { Stretch = Stretch.UniformToFill }; }
    }

    // ---- the views -----------------------------------------------------------------------------------------

    /// <summary>For a moment after a copy.</summary>
    private View JustNow()
    {
        var face = new Border { Width = 24, VerticalAlignment = VerticalAlignment.Center }; var text = Line(13, 270); text.Margin = new Thickness(10, 0, 0, 1); var where = Line(13, 110, "SubText"); where.Text = "·  " + L.T("on the shelf"); where.Margin = new Thickness(7, 0, 0, 1); var done = Ui.Glyph("\uE73E", 13); done.Foreground = Green; done.Margin = new Thickness(12, 0, 0, 0); Clip? had = null;
        return new View { Root = Row(38, new Thickness(14, 0, 17, 0), face, text, where, done), Fill = () => { if (_state.Now?.Clip is not { } c || c == had) return; had = c; face.Child = Token(c, 24); Set(text, Told(c)); bool shelved = _state.Shelved(c); text.MaxWidth = shelved ? 160 : 270; /* the signs beside it need room, too */ where.Visibility = shelved ? Visibility.Visible : Visibility.Collapsed; } };
        string Told(Clip c) => c.Shot ? L.T("New screenshot") : _app.Settings.OfferText && c.Picture == null ? ClipWindow.Called(c) : L.T(c.Picture != null ? "Picture" : c.Files != null ? "Files" : c.IsLink ? "Link" : "Text");
    }
    private View ClipSmall()
    {
        var face = new Border { Width = _low, Height = _low }; Clip? had = null; return new View { Root = Row(_low, default, face), Fill = () => { if (_state.Newest is { } c && c != had) { had = c; face.Child = Token(c, _low - 8); } } };
    }
    private View ClipsOpen()
    {
        bool pinned = false; var strip = Cards(() => null); var name = Line(13.5, 200); name.FontWeight = FontWeights.SemiBold; name.Text = L.T("Clipboard"); var many = Line(12, 80, "SubText"); many.Margin = new Thickness(8, 1, 0, 0);
        var mark = Ui.Glyph("\uE718", 13); var pins = Ui.Button(mark, () => { strip.Pinned = pinned = !pinned; Decide(); }, new Thickness(9, 6, 9, 6), 13); pins.ToolTip = L.T("Only pinned"); AutomationProperties.SetName(pins, L.T("Only pinned"));
        var all = Do("\uE721", 13, "Search the whole list", () => ClipWindow.Toggle(_app)); all.Padding = new Thickness(9, 6, 9, 6); all.ToolTip = L.T("Search the whole list");
        var clear = Ui.Button(Ui.Label("Clear all", 12), () => { _state.Clips?.Clear(false); if (!_state.HasClips) Unask(); /* nothing is left to choose from, so the borrowed keys go back */ }, new Thickness(9, 5, 9, 6), 13); clear.ToolTip = L.T("Delete all except pinned"); AutomationProperties.SetName(clear, L.T("Delete all except pinned"));
        var top = new DockPanel { Margin = new Thickness(5, 0, 0, 5) }; DockPanel.SetDock(clear, Dock.Right); top.Children.Add(clear); DockPanel.SetDock(all, Dock.Right); DockPanel.SetDock(pins, Dock.Right); DockPanel.SetDock(name, Dock.Left); top.Children.Add(all); top.Children.Add(pins); top.Children.Add(name); top.Children.Add(many); many.HorizontalAlignment = HorizontalAlignment.Left;
        return new View { Root = new StackPanel { Margin = new Thickness(14, 9, 14, 11), Children = { top, strip.Root } }, Fill = () =>
        {
            if (_state.Clips == null) return; var c = _state.Copies.ToList(); int n = c.Count(x => x.Pinned); if (n == 0) strip.Pinned = pinned = false; pins.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed; clear.Visibility = !pinned && n < c.Count ? Visibility.Visible : Visibility.Collapsed; /* with only the pinned ones in sight it would delete what can't be seen */ Set(mark, pinned ? "\uE841" : "\uE718"); if (pinned) mark.Foreground = Blue; else mark.SetResourceReference(TextBlock.ForegroundProperty, "Text"); Set(many, (pinned ? n : c.Count).ToString()); strip.Fill();
        } };
    }

    // ---- the cards -----------------------------------------------------------------------------------------

    /// <summary>
    /// The cards in a row, with a window onto them. The row moves as a whole, without layout; a cache of it would cost half as much again (measured), because
    /// the processor draws. While the island is open the cards keep their places: only what is copied meanwhile comes in at the front.
    /// </summary>
    private sealed class Strip
    {
        public Grid Root = null!; public Canvas Row = new() { Height = CardHigh, HorizontalAlignment = HorizontalAlignment.Left }; public readonly TranslateTransform At = new(); public Rectangle Left = null!, Right = null!; public Action Fill = () => { };
        public readonly List<Clip> Order = new(); public readonly Dictionary<Clip, (Border Card, bool Pinned, string Name)> Made = new(); public readonly DateTime Since = DateTime.Now; public bool Pinned, Was, Filled; public Clip? Picked; public AppKind Into;
        public double Long => Math.Max(0, Order.Count * (CardWide + CardGap) - CardGap); public double Most => Math.Max(0, Long - Root.Width);
        public void Move(double x, double scale) { At.X = -Math.Round(x * scale) / scale; Left.Opacity = Math.Clamp(x / 16, 0, 1); Right.Opacity = Math.Clamp((Most - x) / 16, 0, 1); }
    }
    /// <param name="but">What is shown elsewhere already.</param>
    private Strip Cards(Func<Clip?> but)
    {
        var s = _strip = new Strip(); _belt = new Spring { At = -46 }; // they slide in as it opens
        s.Row.RenderTransform = s.At; Rectangle Edge(Brush b, HorizontalAlignment side) => new() { Width = 22, Fill = b, HorizontalAlignment = side, IsHitTestVisible = false }; s.Left = Edge(FadeLeft, HorizontalAlignment.Left); s.Right = Edge(FadeRight, HorizontalAlignment.Right);
        s.Root = new Grid { Height = CardHigh, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center, Children = { s.Row, s.Left, s.Right } }; s.Fill = () => Lay(s, but()); Kind(); return s;
        async void Kind() { s.Into = await Into(); if (_strip == s && s.Into != 0) { foreach (var (c, m) in s.Made.ToList()) { s.Row.Children.Remove(m.Card); s.Made.Remove(c); } Lay(s, but()); } } // only now is it known where "Paste" makes sense
    }
    /// <summary>What the app in front can take. Terminals never, as for the offers.</summary>
    private async System.Threading.Tasks.Task<AppKind> Into()
    {
        if (_app.Tracker.ActiveApp is not { } a) return AppKind.None; Native.GetWindowThreadProcessId(_app.Tracker.Foreground, out uint pid); return await AppKinds.Of(Native.ExePath(pid), a.Name);
    }
    private static bool Fits(Clip c, AppKind k) => c.Text != null && (k & AppKind.Text) != 0 || c.Picture != null && (k & AppKind.Pictures) != 0;

    private void Lay(Strip s, Clip? but)
    {
        if (_state.Clips is not { } clips) return; if (s.Was != s.Pinned) { s.Was = s.Pinned; s.Order.Clear(); s.Filled = false; _belt.At = -46; _belt.To = 0; Wake(); }
        int left = MostCards; var all = _state.Copies.Where(c => c != but && (c.Pinned || !s.Pinned) && (c.Pinned || left-- > 0)).Take(60).ToList();
        s.Order.RemoveAll(c => !all.Contains(c)); var fresh = all.Where(c => !s.Order.Contains(c)).ToList(); var front = s.Filled ? fresh.Where(c => c.At >= s.Since).ToList() : fresh; s.Order.InsertRange(0, front); s.Order.AddRange(fresh.Except(front)); if (s.Filled && front.Count > 0) { if (_belt.To > 1) _belt.To += front.Count * (CardWide + CardGap); /* what is being looked at stays */ _belt.At += front.Count * (CardWide + CardGap); Wake(); } s.Filled = true;
        foreach (var (c, m) in s.Made.ToList()) if (!s.Order.Contains(c) || m.Pinned != c.Pinned || m.Name != c.Name) { s.Row.Children.Remove(m.Card); s.Made.Remove(c); }
        if (s.Picked != null && !s.Order.Contains(s.Picked)) s.Picked = null;
        for (int i = 0; i < s.Order.Count; i++)
        {
            var c = s.Order[i]; if (!s.Made.TryGetValue(c, out var m)) { s.Made[c] = m = (One(c, s), c.Pinned, c.Name); s.Row.Children.Add(m.Card); }
            Canvas.SetLeft(m.Card, i * (CardWide + CardGap)); if (c == s.Picked) m.Card.BorderBrush = Brushes.White; else if (c == clips.Current) m.Card.SetResourceReference(Border.BorderBrushProperty, "Accent"); else m.Card.BorderBrush = Brushes.Transparent;
        }
        s.Row.Width = s.Long; s.Root.Width = Math.Clamp(s.Long, 2 * (CardWide + CardGap), StripWide); s.Root.Visibility = s.Order.Count > 0 ? Visibility.Visible : Visibility.Collapsed; double to = Math.Clamp(_belt.To, 0, s.Most); if (to != _belt.To) { _belt.To = to; Wake(); } s.Move(_belt.At, _mon.Scale);
    }
    private void Scroll(double by) { if (_strip is not { } s) return; double to = Math.Clamp(_belt.To + by, 0, s.Most); if (to == _belt.To) return; _belt.To = to; Land(); Wake(); }

    private Border One(Clip c, Strip s)
    {
        string name = c.Picture != null ? L.T("Picture") : ClipWindow.Called(c); var colour = ColourOf(c.Text); var inside = new Grid(); double within = CardWide - 20;
        if (c.Picture != null) { var pic = new Border { CornerRadius = new CornerRadius(10.5) }; Paint(pic, c.Picture); inside.Children.Add(pic); }
        else if (colour is { } ink) inside.Children.Add(new Border { CornerRadius = new CornerRadius(10.5), Background = Solid(ink), Child = new TextBlock { Text = c.Text!.Trim(), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 8, 9, 0), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Bright(ink) ? Brushes.Black : Brushes.White } });
        else
        {
            var words = new StackPanel { Margin = new Thickness(9, 7, 9, 0), VerticalAlignment = VerticalAlignment.Top }; inside.Children.Add(words);
            void Say(string t, double size, int lines, bool strong = false, string ink = "Text") { var x = Line(size, within, ink); x.Text = t; if (strong) x.FontWeight = FontWeights.SemiBold; if (lines > 1) { x.TextWrapping = TextWrapping.Wrap; x.LineHeight = size + 3.5; x.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; x.MaxHeight = lines * (size + 3.5); } words.Children.Add(x); }
            if (c.Files is { } files) { var im = new Image { Width = 30, Height = 30, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 4) }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); File(im, files[0]); words.Children.Add(im); Say(c.Name.Length > 0 ? c.Name : files.Count == 1 ? name : L.T("{0} files", files.Count), 11.5, 1, c.Name.Length > 0); }
            else if (c.IsLink && Uri.TryCreate(c.Text, UriKind.Absolute, out var u)) { string host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host; Say(c.Name.Length > 0 ? c.Name : host, 12, 1, true); if (u.PathAndQuery.Length > 1 || c.Name.Length > 0) Say(c.Name.Length > 0 ? c.Text! : Uri.UnescapeDataString(u.PathAndQuery), 11, 2, false, "SubText"); }
            else { if (c.Name.Length > 0) Say(c.Name, 12, 1, true); Say(name, 11.5, c.Name.Length > 0 ? 3 : 4); }
        }
        // below: where it is from and when, or, under the pointer, what can be done with it
        bool over = c.Picture != null; var face = new Image { Width = 13, Height = 13, Margin = new Thickness(0, 0, 5, 0) }; RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality); var from = c.App.Length == 0 ? null : Catalog.Match(c.App, null) ?? _app.Tracker.Windows.FirstOrDefault(w => w.App.Id == c.App)?.App; /* not every program is in the Start menu */ if (from != null) AppFace(face, from); var when = Line(10.5, 60, "SubText"); when.HorizontalAlignment = HorizontalAlignment.Left; when.Text = c.At.ToString(c.At.Date == DateTime.Today ? "t" : "d"); if (colour is { } back) when.Foreground = Bright(back) ? Brushes.Black : Brushes.White; else if (over) when.Foreground = Brushes.White;
        var foot = new DockPanel { Height = 22, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(9, 0, 9, 1) }; if (c.Pinned) { var pin = Ui.Glyph("\uE841", 10); pin.Foreground = when.Foreground; pin.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(pin, Dock.Right); foot.Children.Add(pin); } var kind = Ui.Glyph(Sign(c), 11); kind.Margin = face.Margin; if (from == null) foot.Children.Add(kind); else foot.Children.Add(face); foot.Children.Add(when);
        if (over) inside.Children.Add(new Border { Height = 24, VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(0, 0, 10.5, 10.5), Background = Shade, Child = null }); inside.Children.Add(foot);
        var card = new Knob(() => Again(c)) { Width = CardWide, Height = CardHigh, CornerRadius = new CornerRadius(12), Background = Card, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Child = inside, Cursor = Cursors.Hand }; AutomationProperties.SetName(card, c.Name.Length > 0 ? c.Name + ": " + name : name); Border? tools = null; bool pressed = false;
        card.MouseEnter += (_, _) => { card.Background = CardOver; tools ??= Tools(); tools.Visibility = Visibility.Visible; foot.Visibility = Visibility.Hidden; }; card.MouseLeave += (_, _) => { card.Background = Card; pressed = false; if (tools != null) tools.Visibility = Visibility.Collapsed; foot.Visibility = Visibility.Visible; };
        Drags(card, () => c); card.PreviewMouseLeftButtonDown += (_, _) => pressed = true; card.MouseLeftButtonUp += (_, e) => { e.Handled = true; bool click = pressed && !_taking; pressed = false; if (click) Again(c); }; card.MouseRightButtonUp += (_, e) => { e.Handled = true; More(c); }; return card;

        Border Tools()
        {
            Border Small(string glyph, string what, Action act) { var b = Ui.Button(Ui.Glyph(glyph, 11), act, new Thickness(6, 4, 6, 4), 8); b.ToolTip = L.T(what); AutomationProperties.SetName(b, L.T(what)); return b; }
            var row = new DockPanel { LastChildFill = false }; var drop = Small("\uE74D", "Delete", () => _state.Clips?.Remove(c)); var pin = Small(c.Pinned ? "\uE77A" : "\uE718", c.Pinned ? "Unpin" : "Pin", () => _state.Clips?.Pin(c)); DockPanel.SetDock(drop, Dock.Right); DockPanel.SetDock(pin, Dock.Right); row.Children.Add(drop); row.Children.Add(pin);
            if (Fits(c, s.Into)) { var word = Line(11, 58); word.Text = L.T("Paste"); word.FontWeight = FontWeights.SemiBold; word.Foreground = Blue; var paste = Ui.Button(word, () => PasteNow(c), new Thickness(7, 3, 7, 4), 8); AutomationProperties.SetName(paste, L.T("Paste") + ": " + name); row.Children.Insert(0, paste); }
            var bar = new Border { Height = 25, VerticalAlignment = VerticalAlignment.Bottom, Background = Shade, CornerRadius = new CornerRadius(0, 0, 10.5, 10.5), Padding = new Thickness(2, 1, 2, 1), Child = row }; inside.Children.Add(bar); return bar;
        }
        async void Paint(Border b, byte[] png) { if (await ClipWindow.Small(png, (int)Math.Ceiling(CardHigh * _mon.Scale)) is { } img) b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; }
        async void File(Image im, string path) => im.Source = await Icons.PictureAsync(path, (int)Math.Ceiling(30 * _mon.Scale));
        async void AppFace(Image im, AppEntry a) { im.Source = await Icons.GetAsync(a.ShellPath, a.Name, (int)Math.Ceiling(13 * _mon.Scale)); }
    }

    // ---- what can be done with one -------------------------------------------------------------------------

    /// <summary>Copies it again. The offer to paste it would only repeat what the user is doing.</summary>
    private void Again(Clip c) { _app.Offers?.Mine(c); _state.Clips?.Use(c); }
    /// <summary>The user clicked "Paste". If another app came to the front meanwhile that can't take it, it is only copied.</summary>
    private async void PasteNow(Clip c) { if (!Fits(c, await Into())) Again(c); else if (_app.Offers is { } o) o.Paste(c); else if (_state.Clips is { } all) await all.Paste(c); }
    private void More(Clip c)
    {
        if (_state.Clips is not { } all) return; var m = _menu = new ContextMenu(); m.Items.Add(Ui.Item("Copy again", () => Again(c))); if (Clips.Words(c) is { } words) m.Items.Add(all.As(words)); if (c.IsLink) m.Items.Add(Ui.Item("Open", () => Shell.Open(c.Text!)));
        if (_app.Settings.IslandShelf && (c.Files != null || c.Picture != null)) m.Items.Add(Ui.Item("Put it on the shelf", () => Offers.Shelve(c)));
        m.Items.Add(Ui.Item(c.Pinned ? "Unpin" : "Pin", () => all.Pin(c))); m.Items.Add(Ui.Item("Name…", () => all.AskName(c))); m.Items.Add(Ui.Item("Delete", () => all.Remove(c)));
        string app = c.App.Length > 0 ? Wellbeing.NameOf(c.App) : ""; if (app.Length > 0) { m.Items.Add(new Separator()); m.Items.Add(Ui.Item(L.T("Never keep anything from {0}", app), () => all.Skip(c.App))); } Ui.Open(this, m);
    }

    // ---- opened by a key -----------------------------------------------------------------------------------

    private DispatcherTimer? _asks; private IntPtr _askedOver;
    /// <summary>
    /// The cards, by the shortcut key. The keyboard stays with the user's app, so the text cursor is still there for Ctrl+V: Pier only borrows the arrow keys,
    /// Enter and Esc from Windows for as long as this is open. False if the island can't show them now.
    /// </summary>
    internal bool Ask()
    {
        if (_state.Asked) { Unask(); return false; } /* pressed again: the whole list, to search in it */ if (!Ready || _next != null || !_state.HasClips || _state.Stays.Count > 0) return false;
        _enter.Stop(); _leave.Stop(); if (_state.Now?.Clip != null) _state.Dismiss(); _state.Asked = _open = true; _pick = "clips"; Decide(); if (_strip is not { Order.Count: > 0 } s) { Unask(); return false; }
        Unpoint(); _askedOver = _app.Tracker.Foreground; _app.Tracker.ForegroundChanged += Elsewhere; _app.LendKeys(Walk, 0x25, 0x27, 0x28, 0x0D, 0x1B); s.Picked = s.Order[0]; Lay(s, null);
        if (_asks == null) { _asks = new() { Interval = TimeSpan.FromSeconds(8) }; _asks.Tick += (_, _) => { if (!_over) Unask(); }; } _asks.Start(); return true;
    }
    private void Elsewhere() { if (_app.Tracker.Foreground != _askedOver) Unask(); }
    private void Walk(uint key)
    {
        if (_strip is not { } s || !_state.Asked) { Unask(); return; } _asks!.Stop(); _asks.Start(); int at = s.Picked != null ? s.Order.IndexOf(s.Picked) : -1;
        switch (key)
        {
            case 0x1B: Unask(); return; case 0x28: Unask(); ClipWindow.Toggle(_app); return; case 0x0D: var c = s.Picked; Unask(); if (c != null) Again(c); return;
            default: at = Math.Clamp(at + (key == 0x27 ? 1 : -1), 0, s.Order.Count - 1); s.Picked = s.Order[at]; double x = at * (CardWide + CardGap), most = x - CardGap * 3, least = x + CardWide + CardGap * 3 - s.Root.Width; _belt.To = Math.Clamp(Math.Clamp(_belt.To, Math.Min(least, most), Math.Max(least, most)), 0, s.Most); Lay(s, null); Land(); Wake(); break;
        }
    }
    /// <summary>Gives the keys back. Without closing, when the island goes by itself.</summary>
    private void Unask(bool close = true)
    {
        if (!_state.Asked) return; _state.Asked = false; _asks?.Stop(); _app.Tracker.ForegroundChanged -= Elsewhere; _app.LendKeys(null); if (_strip is { Picked: not null } s) { s.Picked = null; Lay(s, null); } if (!close) return; if (!_over) { _open = false; _pick = null; } Decide();
    }
}
