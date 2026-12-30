using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Suggestions that fit the moment, such as pausing the music when a call begins. They come from the fixed rules below, never from anything learned:
/// all that is kept is how often in a row the user said no to a kind (Settings.HintNos). Made only when the feature is on. It listens to what Pier
/// knows anyway; the timers run only for a moment after something happened, and while the microphone is in use.
/// </summary>
internal sealed class Hints : IDisposable
{
    /// <param name="Why">What happened: a suggestion always says why it is there.</param>
    /// <param name="Yes">What the user can choose; the first one is meant by a click where there is no room for buttons.</param>
    /// <param name="No">Not now, or never again.</param>
    internal sealed record Hint(string Glyph, string Text, string Why, (string Name, Action Do)[] Yes, Action<bool>? No /* null: something the user asked for, so there is nothing to refuse */);
    /// <summary>The kinds, with the text of their switches in Settings.</summary>
    public static readonly (string Kind, string Name)[] Kinds = { ("music", "Pause the music when an app starts using the microphone"), ("awake", "Keep the PC awake while the microphone is in use for long"), ("output", "Continue the music after the sound output changed"), ("screens", "Put the windows back after a screen came back, or after sleep"), ("download", "Show a finished download, or put it on the shelf") };
    /// <summary>Do the kinds that are on need to know when the microphone is used?</summary>
    internal static bool Listens(Settings s) => s.Hints && !(s.HintsOff.Contains("music") && s.HintsOff.Contains("awake"));
    private const int Most = 5, Refusals = 3; private const string Bulb = "\uEA80";

    private readonly App _app; private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromSeconds(2) }, _long = new(DispatcherPriority.Background);
    private bool _mic, _playing, _output, _began; private long _stopped = long.MinValue / 2, _since; private DateTime _day; private int _count; private readonly Dictionary<string, long> _shown = new();

    public Hints(App app)
    {
        _app = app; _mic = app.Status.Mic.Length > 0; _playing = app.Status.Playing;
        _soon.Tick += (_, _) => { _soon.Stop(); bool output = _output, began = _began; _output = _began = false; if (output) Continue(); if (began && _mic) Pause(); }; // a headset often does both at once
        _long.Tick += (_, _) => { _long.Stop(); if (_mic) Awake(); };
        app.Status.Changed += Look; app.Status.Audio.Switched += Output;
    }

    // ---- the rules -----------------------------------------------------------------------------------------

    private void Look()
    {
        bool playing = _app.Status.Playing, mic = _app.Status.Mic.Length > 0; if (_playing && !playing) _stopped = Environment.TickCount64; _playing = playing;
        if (mic == _mic) return; _mic = mic; _long.Stop(); if (!mic) return;
        _began = true; _soon.Stop(); _soon.Start(); _since = Environment.TickCount64; // some programs only try the microphone for a moment
        var p = Power.Read(); _long.Interval = TimeSpan.FromMinutes(p.HasBattery && !p.Charging ? 2 : 10); _long.Start();
    }
    private void Output() { _output = true; _soon.Stop(); _soon.Start(); } // players pause a moment after headphones have gone

    private void Pause()
    {
        if (!_app.Status.Playing) return;
        Offer("music", "\uE769", "Pause the music?", L.T("{0} is using the microphone", _app.Status.Mic), ("Pause", () => { if (_app.Status.Playing) _app.Status.Media(0); }));
    }
    private void Awake()
    {
        if (_app.Awake.On) return;
        Offer("awake", Pier.Awake.Glyph, "Keep the PC awake?", L.T("The microphone has been in use for {0} min", (Environment.TickCount64 - _since) / 60000), (L.T("{0} h", 2), () => _app.Awake.Start(120)));
    }
    private void Continue()
    {
        if (_app.Status.Playing || _app.Status.MediaTitle.Length == 0 || Environment.TickCount64 - _stopped > 15 * 60000) return; // only what was playing not long ago
        string name = _app.Status.Audio.Devices().FirstOrDefault(d => d.Current).Name ?? ""; if (name.Length == 0) return;
        Offer("output", "\uE768", "Continue the music?", L.T("The sound now comes from {0}", name), ("Continue", () => { if (!_app.Status.Playing) _app.Status.Media(0); }));
    }
    /// <summary>Screens came back, or the PC woke up, and open windows are somewhere else than before.</summary>
    public void Returned(int windows, Action back) => Offer("screens", "\uE7F4", "Put your windows back?", windows == 1 ? L.T("One window isn't where it was with these screens") : L.T("{0} windows aren't where they were with these screens", windows), ("Put them back", back));
    /// <summary>A download is complete. False if the ordinary message should tell it.</summary>
    public bool Downloaded(string file, string name)
    {
        var yes = new List<(string, Action)> { ("Show it", () => Downloads.Show(file)) }; if (_app.Settings.IslandShelf) yes.Add(("Put it on the shelf", async () => { if (await System.Threading.Tasks.Task.Run(() => File.Exists(file))) Shelf.Add(new[] { file }); }));
        return Offer("download", "\uE73E", L.T("Downloaded: {0}", name), "", yes.ToArray());
    }

    // ---- whether one may appear ----------------------------------------------------------------------------

    /// <summary>The user isn't to be disturbed.</summary>
    internal static bool Busy(App app) => app.Tracker.Filled || app.Focus.Running || app.Well.FocusUntil(DateTime.Now) != null || app.Well.BedOn || News.IsQuiet();
    private bool Offer(string kind, string glyph, string text, string why, params (string Name, Action Do)[] yes)
    {
        if (_app.Settings.HintsOff.Contains(kind) || Busy(_app)) return false; long now = Environment.TickCount64;
        bool news = kind == "download"; // would be told anyway, so it doesn't count
        if (!news)
        {
            if (_day != DateTime.Today) { _day = DateTime.Today; _count = 0; } if (_count >= Most || _app.Island.Now?.Hint != null || _shown.TryGetValue(kind, out long last) && now - last < 30 * 60000) return false;
        }
        var hint = new Hint(glyph, L.T(text), why, yes.Select(y => (L.T(y.Name), (Action)(() => { Said(kind); y.Do(); }))).ToArray(), never => Refuse(kind, never));
        if (!_app.Island.Suggest(hint)) { if (news) return false; Osd.Message(glyph, $"{hint.Text}  ·  {why}", hint.Yes[0].Do); }
        if (!news) { _count++; _shown[kind] = now; } return true;
    }
    private void Said(string kind) { if (_app.Settings.HintNos.Remove(kind)) _app.Settings.Save(); }
    private void Refuse(string kind, bool never)
    {
        var s = _app.Settings; int n = s.HintNos.GetValueOrDefault(kind) + 1; s.HintNos[kind] = n;
        if (never || n >= Refusals) { s.HintNos.Remove(kind); if (!s.HintsOff.Contains(kind)) s.HintsOff.Add(kind); Osd.Message(Bulb, L.T("This suggestion won't come again"), null); }
        s.Save();
    }
    public void Dispose() { _soon.Stop(); _long.Stop(); _app.Status.Changed -= Look; _app.Status.Audio.Switched -= Output; }
}

internal sealed partial class IslandWindow
{
    /// <summary>A suggestion with its buttons. It goes by itself, but not while the pointer is on it.</summary>
    private View Suggestion()
    {
        var icon = Ui.Glyph("", 18); icon.Foreground = Blue; var sign = Chip(icon, 38); var title = Line(14, 330); title.FontWeight = FontWeights.SemiBold; var why = Line(12, 330, "SubText"); why.Margin = new Thickness(0, 2, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0) }; Hints.Hint? had = null;
        var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { sign, new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, why } } } };
        void Add(string name, Action act, bool main)
        {
            var text = Line(12.5, 200, main ? "Text" : "SubText"); text.Text = name; if (main) text.FontWeight = FontWeights.SemiBold; var b = Ui.Button(text, () => { _state.Dismiss(); act(); }, new Thickness(12, 6, 12, 7), 14); AutomationProperties.SetName(b, name); if (Looks.On) b.Margin = new Thickness(3, 1, 3, 4); buttons.Children.Add(Full(b, main, text));
        }
        return new View { Enter = new(sign, title, why, buttons), Root = new StackPanel { Margin = new Thickness(18, 11, 18, 8), Children = { head, buttons } }, Fill = () =>
        {
            if (_state.Now?.Hint is not { } h || h == had) return; had = h; Set(icon, h.Glyph); Set(title, h.Text); Set(why, h.Why); why.Visibility = h.Why.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            buttons.Children.Clear(); foreach (var (name, act) in h.Yes) Add(name, act, true); if (h.No is { } no) { Add(L.T("Not now"), () => no(false), false); Add(L.T("Never again"), () => no(true), false); } buttons.Visibility = buttons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        } };
    }
}
