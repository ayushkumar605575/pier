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

/// <summary>Turns the microphones off and on for all apps, and says for how long something has been in use.</summary>
internal static class Talk
{
    public const string On = "\uE720", Off = "\uF781";
    /// <summary>For the shortcut key and the menus, also while no app uses one.</summary>
    /// <param name="seen">The place that was clicked shows the result itself.</param>
    public static void Toggle(App app, bool seen = false)
    {
        if (app.Status.Mics is { } now) { Turn(now, seen); app.Status.Told(); return; } using var once = new Audio.Mics(_ => { }, () => { }); if (once.Any) Turn(once);
    }
    private static void Turn(Audio.Mics m, bool seen = false)
    {
        if (!m.Any) return; bool off = !m.Off, done = m.Set(off); if (!done || !seen) Osd.Message(done ? off ? Off : On : "\uE783", L.T(!done ? "Windows didn't allow this" : off ? "Microphone off" : "Microphone on"), null, !done);
    }
    /// <summary>"24 min", or nothing in the first minute.</summary>
    public static string Time(Status s) => s.UseSince is { } from && DateTime.Now - from is { TotalMinutes: >= 1 } t ? Wellbeing.Text(t.TotalSeconds) : "";
}
