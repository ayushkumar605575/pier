using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Pier;

public sealed partial class Audio
{
    /// <summary>
    /// Whether the microphones are muted in Windows. All of them count, because Pier can't know which one a call uses: it is "off" only when none can be heard. This never opens a
    /// microphone and hears nothing; Windows tells when someone mutes one. Made only while an app uses a microphone, or for a moment to mute them.
    /// </summary>
    internal sealed class Mics : IDisposable
    {
        private sealed class Heard : IVolumeEvents { public Action<bool>? Now; public int OnNotify(IntPtr data) { if (data != IntPtr.Zero) Now?.Invoke(Marshal.ReadInt32(data, 16) != 0); return 0; } }
        private sealed class One { public string Id = ""; public IVolume Volume = null!; public Heard Heard = null!; public bool Off; }
        private readonly IEnumerator? _enum; private readonly Events _events = new(); private readonly List<One> _all = new(); private readonly Action<Action> _post; private readonly Action _changed; private bool _closed;
        private static readonly HashSet<string> Ours = new(); // those that Pier muted, so that only they are turned on again

        /// <param name="post">Moves work to the UI thread; callbacks arrive on audio threads.</param>
        public Mics(Action<Action> post, Action changed)
        {
            _post = post; _changed = changed; try { _enum = (IEnumerator)new Enumerator(); } catch (COMException) { return; }
            _events.Flow = 1; _events.Any = () => post(() => { if (_closed) return; Attach(); changed(); }); _enum.RegisterEndpointNotificationCallback(_events); Attach();
        }
        private void Attach()
        {
            Leave(); if (_enum == null || _enum.EnumAudioEndpoints(1, 1, out var all) != 0 || all == null || all.GetCount(out var n) != 0) return; var iid = typeof(IVolume).GUID;
            for (uint i = 0; i < n; i++)
            {
                if (all.Item(i, out var d) != 0 || d == null || d.GetId(out var id) != 0 || id == null || d.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0 || o is not IVolume v) continue;
                var one = new One { Id = id, Volume = v, Off = v.GetMute(out bool off) == 0 && off }; one.Heard = new Heard { Now = now => { if (now != one.Off) _post(() => { if (_closed || now == one.Off) return; one.Off = now; _changed(); }); } }; // call programs change the level all the time; only muting counts
                v.RegisterControlChangeNotify(one.Heard); _all.Add(one);
            }
        }
        private void Leave() { foreach (var x in _all) x.Volume.UnregisterControlChangeNotify(x.Heard); _all.Clear(); }
        public bool Any => _all.Count > 0;
        public bool Off => _all.Count > 0 && _all.TrueForAll(x => x.Off);
        /// <summary>Mutes all, or turns on again what Pier muted, and in any case the ones that Windows gives to programs. True if the microphones are now as wished.</summary>
        public bool Set(bool off)
        {
            if (off) { foreach (var x in _all.Where(x => !x.Off)) if (x.Volume.SetMute(true, IntPtr.Zero) == 0) { x.Off = true; Ours.Add(x.Id); } }
            else { var on = Ours.ToHashSet(); foreach (int role in new[] { 1, 2 }) if (_enum!.GetDefaultAudioEndpoint(1, role, out var d) == 0 && d != null && d.GetId(out var id) == 0 && id != null) on.Add(id); foreach (var x in _all.Where(x => x.Off && on.Contains(x.Id))) if (x.Volume.SetMute(false, IntPtr.Zero) == 0) x.Off = false; Ours.Clear(); }
            return Off == off;
        }
        public void Dispose() { if (_closed) return; _closed = true; Leave(); _enum?.UnregisterEndpointNotificationCallback(_events); }
    }
}

/// <summary>The lamp for the microphone: whether it can be heard, who uses it, and for how long.</summary>
internal static class Talk
{
    public const string On = "\uE720", Off = "\uF781";
    /// <summary>For the shortcut key and the menus, also while no app uses one.</summary>
    public static void Toggle(App app)
    {
        if (app.Status.Mics is { } now) { Turn(now); app.Status.Told(); return; } using var once = new Audio.Mics(_ => { }, () => { }); if (once.Any) Turn(once);
    }
    private static void Turn(Audio.Mics m)
    {
        if (!m.Any) return; bool off = !m.Off, done = m.Set(off); Osd.Message(done ? off ? Off : On : "\uE783", L.T(!done ? "Windows didn't allow this" : off ? "Microphone off" : "Microphone on"), null, !done);
    }
    /// <summary>"24 min", or nothing in the first minute.</summary>
    public static string Time(Status s) => s.MicSince is { } from && DateTime.Now - from is { TotalMinutes: >= 1 } t ? Wellbeing.Text(t.TotalSeconds) : "";
}

internal sealed partial class IslandWindow
{
    private View Mic()
    {
        var icon = Ui.Glyph("", 12); var text = Line(12, 90); text.FontWeight = FontWeights.SemiBold; text.Margin = new Thickness(6, 0, 0, 1);
        return new View { Root = Row(_low, new Thickness(10, 0, 11, 0), icon, text), Fill = () => { var (glyph, ink) = Sign("mic"); Set(icon, glyph); icon.Foreground = ink; Set(text, _app.Settings.MicTime ? Talk.Time(_app.Status) : ""); text.Visibility = text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed; } };
    }
    private View MicOpen()
    {
        var icon = Ui.Glyph("", 20); var title = Line(14, 230); title.FontWeight = FontWeights.SemiBold; var state = Line(12.5, 230, "SubText"); var word = Ui.Label("", 13); var turn = Full(Ui.Button(word, () => Talk.Toggle(_app), new Thickness(12, 8, 12, 8), 17), true, word); if (Looks.On) turn.VerticalAlignment = VerticalAlignment.Center;
        return new View { Root = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 11, 10, 12), Children = { Chip(icon, 40), new StackPanel { Margin = new Thickness(13, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, state } }, turn } }, Fill = () =>
        {
            var s = _app.Status; bool off = s.MicOff; var (glyph, ink) = Sign("mic"); Set(icon, glyph); icon.Foreground = ink; Set(title, s.Mic); string time = _app.Settings.MicTime ? Talk.Time(s) : ""; Set(state, L.T(off ? "Windows microphone: off" : "Windows microphone: on") + (time.Length > 0 ? "  \u00B7  " + time : ""));
            Set(word, L.T(off ? "Turn on" : "Turn off")); AutomationProperties.SetName(turn, L.T(off ? "Microphone on" : "Microphone off"));
        } };
    }
}
