using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Windows.Media;

namespace Pier;

// The rest of what a player can do: shuffle, repeat, some seconds back and forward, its window, and players that are left out.
public sealed partial class Status
{
    internal const int Hop = 15;
    internal Player.Able? MediaAble => _player?.Can;
    internal async void MediaShuffle() { try { if (_player is { Can: { } can } p) await p.Session.TryChangeShuffleActiveAsync(!can.Mixed); } catch (Exception e) when (Player.Odd(e)) { } }
    /// <summary>Not at all, the whole list, only this song.</summary>
    internal async void MediaRepeat()
    {
        try { if (_player is { Can: { } can } p) await p.Session.TryChangeAutoRepeatModeAsync(can.Round switch { MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List, MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track, _ => MediaPlaybackAutoRepeatMode.None }); } catch (Exception e) when (Player.Odd(e)) { }
    }
    internal void MediaHop(int seconds) { if (MediaPosition() is { } p) MediaSeek(Math.Clamp(p.At + seconds, 0, Math.Max(0, p.Length - 1))); }

    /// <summary>Is this the app of a player? Windows gives the ID of the app, or only the name of its program file.</summary>
    private static bool Its(string player, AppEntry app) => player.Length > 0 && (player.Equals(app.Id, StringComparison.OrdinalIgnoreCase) || app.Exe != null && player.Equals(Path.GetFileName(app.Exe), StringComparison.OrdinalIgnoreCase) || Catalog.Match(player, null)?.Id == app.Id);
    internal string MediaName => _player is { Id.Length: > 0 } p ? NameOf(p.Id) : "";
    /// <summary>Brings the player forward: the window that names the song, otherwise the one used last. One without a window is started, which shows it again.</summary>
    internal void MediaOpen()
    {
        if (_player is not { Id.Length: > 0 } p) return; var app = (App)Application.Current; var all = app.Tracker.ByUse().Where(w => Its(p.Id, w.App)).ToList(); string song = MediaTitle.Split(" – ")[0];
        if ((all.Find(w => song.Length > 0 && w.Title.Contains(song, StringComparison.CurrentCultureIgnoreCase)) ?? all.FirstOrDefault()) is { } w) { app.Restore(w); return; }
        if (Catalog.Match(p.Id, null) is { } a) { app.Starting(a); a.Launch(); }
    }

    /// <summary>Players that the user doesn't want to see. Kept by app; a player gives only the name of its file sometimes.</summary>
    private bool Skipped(string player) => _s.MusicSkip.Count > 0 && _s.MusicSkip.Any(k => k.Equals(player, StringComparison.OrdinalIgnoreCase) || k.StartsWith(AppEntry.ExePrefix, StringComparison.Ordinal) && player.Equals(Path.GetFileName(k), StringComparison.OrdinalIgnoreCase) || Catalog.Match(player, null)?.Id == k);
    internal void MediaNever()
    {
        if (_player is not { Id.Length: > 0 } p) return; string name = MediaName, id = ((App)Application.Current).Tracker.Windows.FirstOrDefault(w => Its(p.Id, w.App))?.App.Id ?? Catalog.Match(p.Id, null)?.Id ?? p.Id;
        if (!_s.MusicSkip.Contains(id)) _s.MusicSkip.Add(id); _s.Save(); HookSession(); Osd.Message("\uE8D6", L.T("{0} is hidden (Settings > Island)", name), null);
    }
    internal void MediaAgain() => HookSession();
    /// <summary>For the menu of a song.</summary>
    internal MenuItem[] MediaItems() => MediaName is { Length: > 0 } name ? new[] { Ui.Item(L.T("Open {0}", name), MediaOpen), Ui.Item(L.T("Never show the music of {0}", name), MediaNever) } : Array.Empty<MenuItem>();
}

/// <summary>The buttons beside the usual three. Each is there only if the player can do it.</summary>
internal sealed class MusicKeys
{
    public readonly Border Shuffle, Back, On, Repeat; private readonly Status _s; private readonly bool _wanted; private readonly TextBlock _mix = Ui.Glyph("\uE8B1", 14), _round = Ui.Glyph("\uE8EE", 14);
    public MusicKeys(App app, Thickness pad, double radius)
    {
        _s = app.Status; _wanted = app.Settings.MusicMore;
        Border Make(TextBlock sign, string name, Action act) { var b = Ui.Button(sign, () => { act(); Look(); }, pad, radius); b.ToolTip = name; AutomationProperties.SetName(b, name); return b; }
        Shuffle = Make(_mix, L.T("Shuffle"), _s.MediaShuffle); Repeat = Make(_round, L.T("Repeat"), _s.MediaRepeat);
        Back = Make(Ui.Glyph("\uEB9E", 14), L.T("{0} seconds back", Status.Hop), () => _s.MediaHop(-Status.Hop)); On = Make(Ui.Glyph("\uEB9D", 14), L.T("{0} seconds forward", Status.Hop), () => _s.MediaHop(Status.Hop)); Look();
    }
    /// <summary>What can be done now, and what is on: in the highlight colour.</summary>
    public void Look()
    {
        var can = _wanted ? _s.MediaAble : null; void See(UIElement b, bool yes) => b.Visibility = yes ? Visibility.Visible : Visibility.Collapsed; bool hops = can?.Seek == true && _s.MediaPosition() != null;
        See(Shuffle, can?.Shuffle == true); See(Repeat, can?.Repeat == true); See(Back, hops); See(On, hops); if (can == null) return;
        void Mark(TextBlock t, Border b, string name, bool on, string how) { t.SetResourceReference(TextBlock.ForegroundProperty, on ? "Accent" : "SubText"); AutomationProperties.SetName(b, $"{name}: {how}"); b.ToolTip = $"{name}: {how}"; }
        Mark(_mix, Shuffle, L.T("Shuffle"), can.Mixed, L.T(can.Mixed ? "On" : "Off")); bool one = can.Round == MediaPlaybackAutoRepeatMode.Track, on = can.Round != MediaPlaybackAutoRepeatMode.None; string sign = one ? "\uE8ED" : "\uE8EE"; if (_round.Text != sign) _round.Text = sign;
        Mark(_round, Repeat, L.T("Repeat"), on, L.T(one ? "Only this song" : on ? "The whole list" : "Off"));
    }
}
