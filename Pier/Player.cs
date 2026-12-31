using System;
using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Control;

namespace Pier;

/// <summary>
/// What one app plays. Windows keeps the state and the position of a session in objects that it replaces, without a lock, at every change; whoever asks for them at that moment gets one that is
/// already freed, and the process ends at some later garbage collection. Windows makes the changes one after another and raises the event as a part of each, so inside the event nothing can be
/// replaced. That is why they are read there and kept here. Only what no event has told yet is asked for, once, when it is needed. Never call GetPlaybackInfo or GetTimelineProperties anywhere else.
/// </summary>
internal sealed class Player : IDisposable
{
    private sealed record Place(TimeSpan Start, TimeSpan End, TimeSpan At, DateTimeOffset Told);
    /// <summary>What it lets others do, and what is on.</summary>
    internal sealed record Able(bool Shuffle, bool Repeat, bool Seek, bool Mixed, MediaPlaybackAutoRepeatMode Round);
    internal readonly GlobalSystemMediaTransportControlsSession Session; internal readonly string Id = "";
    private readonly Action? _state, _song; private readonly object _gate = new(); private volatile bool _hasState, _hasPlace, _playing, _closed; private volatile Place? _place; private volatile Able? _can;

    /// <summary>The two functions are called on a thread of Windows.</summary>
    public Player(GlobalSystemMediaTransportControlsSession s, Action? state = null, Action? song = null)
    {
        Session = s; _state = state; _song = song;
        try
        {
            Id = s.SourceAppUserModelId ?? ""; s.PlaybackInfoChanged += OnState; s.TimelinePropertiesChanged += OnPlace; if (song != null) s.MediaPropertiesChanged += OnSong;
        }
        catch (Exception e) when (Odd(e)) { } // it has just ended
    }
    /// <summary>What a player that has just closed, or refuses, can answer with. Windows' error codes become many kinds of exceptions.</summary>
    internal static bool Odd(Exception e) => e is COMException or UnauthorizedAccessException or ObjectDisposedException or OperationCanceledException or InvalidOperationException or ArgumentException or NotImplementedException or NotSupportedException or InvalidCastException or System.IO.IOException;

    public bool Playing { get { if (!_hasState && !_closed) try { ReadState(true); } catch (Exception e) when (Odd(e)) { } return _playing; } }
    public Able? Can { get { _ = Playing; return _can; } } // the same question tells both
    /// <summary>It was just moved there. The next event may come only after a second press, which would then count from the old place.</summary>
    public void Moved(double seconds) { lock (_gate) if (_place is { } p) _place = p with { At = p.Start + TimeSpan.FromSeconds(seconds), Told = DateTimeOffset.Now }; }
    /// <summary>Where the song is and how long it is, in seconds.</summary>
    public (double At, double Length)? Position
    {
        get
        {
            if (!_hasPlace && !_closed) try { ReadPlace(true); } catch (Exception e) when (Odd(e)) { }
            if (_place is not { } p || p.End <= p.Start) return null; double len = (p.End - p.Start).TotalSeconds;
            return (Math.Clamp((p.At - p.Start).TotalSeconds + (Playing && p.Told.Year > 2000 ? (DateTimeOffset.Now - p.Told).TotalSeconds : 0), 0, len), len);
        }
    }
    private void ReadState(bool first)
    {
        var i = Session.GetPlaybackInfo(); bool now = i?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; Able? can = null;
        try { if (i?.Controls is { } c) can = new(c.IsShuffleEnabled, c.IsRepeatEnabled, c.IsPlaybackPositionEnabled, i.IsShuffleActive == true, i.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None); } catch (Exception e) when (Odd(e)) { } // whether it plays is known all the same
        lock (_gate) { if (first && _hasState) return; _hasState = true; _playing = now; _can = can; } // an event that came meanwhile knows better
    }
    private void ReadPlace(bool first)
    {
        var t = Session.GetTimelineProperties(); var now = t == null ? null : new Place(t.StartTime, t.EndTime, t.Position, t.LastUpdatedTime);
        lock (_gate) { if (first && _hasPlace) return; _hasPlace = true; _place = now; }
    }
    private void OnState(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) { if (_closed) return; try { ReadState(false); } catch (Exception x) when (Odd(x)) { } _state?.Invoke(); }
    private void OnPlace(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) { if (_closed) return; try { ReadPlace(false); } catch (Exception x) when (Odd(x)) { } }
    private void OnSong(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) { if (!_closed) _song?.Invoke(); }
    public void Dispose()
    {
        if (_closed) return; _closed = true;
        try { Session.PlaybackInfoChanged -= OnState; Session.TimelinePropertiesChanged -= OnPlace; if (_song != null) Session.MediaPropertiesChanged -= OnSong; } catch (Exception e) when (Odd(e)) { }
    }
}
