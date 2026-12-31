using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Pier;

/// <summary>
/// Which groups of the top bar the island covers, and where they stand meanwhile. Arithmetic only, without Windows calls, in units from the left end of the bar.
/// A covered group goes to the other side, beside what is there. Without room there either, it is gone until there is.
/// </summary>
internal static class Room
{
    internal enum Spot { Home, Across, Gone }
    internal record struct Part(double From, double To, bool Right, Spot Was);
    private const double Gap = 6, Spare = 8; // a group that has moved goes back only with some room to spare, so one that changes its width all the time doesn't go to and fro

    /// <param name="hold">Nothing goes home yet, although it could.</param>
    internal static (Spot Is, double X)[] Find(IReadOnlyList<Part> parts, double from, double to, double wide, bool hold)
    {
        var found = parts.Select(p => (Spot.Home, p.From)).ToArray(); double mid = (from + to) / 2, left = 2, right = wide - 2;
        bool Covered(Part p) { double by = p.Was == Spot.Home ? 2 : 2 + Spare; return hold && p.Was != Spot.Home || p.From < to + by && p.To > from - by; }
        foreach (var p in parts) if (!Covered(p)) { if ((p.From + p.To) / 2 < mid) left = Math.Max(left, p.To); else right = Math.Min(right, p.From); }
        // Those nearest to the middle are covered first, so they stand first on the other side: when the island grows, the next one comes after them, and they needn't move again.
        foreach (int i in Enumerable.Range(0, parts.Count).Where(i => Covered(parts[i])).OrderBy(i => parts[i].Right ? parts[i].From : -parts[i].To))
        {
            var p = parts[i]; double w = p.To - p.From, need = w + 2 * Gap + (p.Was == Spot.Gone ? Spare : 0);
            if (p.Right && from - left >= need) { found[i] = (Spot.Across, left + Gap); left += Gap + w; }
            else if (!p.Right && right - to >= need) { found[i] = (Spot.Across, right - Gap - w); right -= Gap + w; }
            else found[i] = (Spot.Gone, p.From);
        }
        return found;
    }
}

public sealed partial class TopBarWindow
{
    /// <summary>Where a group stands that isn't simply at home, or is on its way there.</summary>
    private sealed class Seat { public Room.Spot Is; public Spring At, Seen = new() { At = 1, To = 1 }; public double Wait; public bool Moves; }
    private readonly Dictionary<(bool Right, int Kind, int Nth), Seat> _seats = new(); private Pacer? _glide; private long _glided; private DispatcherTimer? _home; private bool _due, _fresh;

    /// <summary>The groups took other places or sizes. What stands elsewhere is put right before that is drawn.</summary>
    private void Moved() { if (_fresh) return; _fresh = true; LayoutUpdated += Laid; }
    private void Laid(object? sender, EventArgs e) { LayoutUpdated -= Laid; _fresh = false; if (Ui.Live(this) != IntPtr.Zero) MakeRoom(true); }

    /// <summary>The island covers another part of the bar, or the bar itself changed: groups that are covered go to the other side, and come back when they can.</summary>
    /// <param name="laid">Only the bar changed, so what stands elsewhere follows at once, as its neighbours do.</param>
    internal void MakeRoom(bool laid = false)
    {
        if (_leaving && IsVisible || Content is not UIElement all || all.RenderSize.Width < 1) return; var takes = _app.Settings.BarGivesWay ? _app.IslandTakes(_mon.Handle) : null; if (takes == null && _seats.Count == 0) return;
        double wide = _mon.Bounds.Width / _mon.Scale; var (before, after) = takes ?? default; var now = Groups(all);
        foreach (var gone in _seats.Keys.Where(k => now.All(g => g.Key != k)).ToList()) _seats.Remove(gone);
        var parts = now.Select(g => new Room.Part(g.From, g.To, g.Row == _right, _seats.TryGetValue(g.Key, out var p) ? p.Is : Room.Spot.Home)).ToList();
        (Room.Spot Is, double X)[] Find(bool hold) => takes == null && !hold ? parts.Select(p => (Room.Spot.Home, p.From)).ToArray() : Room.Find(parts, wide / 2 - before, wide / 2 + after, wide, hold);
        var found = Find(false); bool back = false; for (int i = 0; i < parts.Count; i++) back |= parts[i].Was != Room.Spot.Home && found[i].Is == Room.Spot.Home;
        if (back && !_due && IsVisible) { found = Find(true); if (_home == null) { _home = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) }; _home.Tick += (_, _) => { if (Busy) return; /* it would go from under the pointer */ _home.Stop(); _due = true; MakeRoom(); _due = false; }; } if (!_home.IsEnabled) _home.Start(); } // the next message often comes right after the last one
        else if (!back) _home?.Stop();
        bool plain = !IsVisible || Away || Power.Read().Saver || !SystemParameters.ClientAreaAnimation, starts = false; double wait = 0, k = _mon.Scale;
        for (int i = 0; i < parts.Count; i++)
        {
            var (spot, x) = found[i]; x = Math.Round(x * k) / k; if (!_seats.TryGetValue(now[i].Key, out var p)) { if (spot == Room.Spot.Home) continue; p = _seats[now[i].Key] = new() { At = new() { At = parts[i].From, To = parts[i].From } }; }
            bool other = p.Is != spot, still = !other && !p.Moves; p.Is = spot; p.At.To = x; p.Seen.To = spot == Room.Spot.Gone ? 0 : 1;
            if (plain || still && laid || p.Seen.At < 0.02) p.At.Rest(); if (plain) p.Seen.Rest(); // what can't be seen needn't travel
            p.Moves = p.At.At != p.At.To || p.Seen.At != p.Seen.To; if (!p.Moves) p.Wait = 0; else if (other) { p.Wait = wait; wait += 0.07; } starts |= p.Moves;
        }
        Stand(now); if (starts) Glide();
    }
    private List<(BarRow Row, int At, (bool Right, int Kind, int Nth) Key, double From, double To)> Groups(UIElement all)
    {
        var found = new List<(BarRow, int, (bool, int, int), double, double)>();
        foreach (var r in Rows) { double x = r.TranslatePoint(default, all).X; var nth = new Dictionary<int, int>(); int i = 0; foreach (var (from, to, kind) in r.Parts) found.Add((r, i++, (r == _right, kind, nth[kind] = nth.GetValueOrDefault(kind) + 1), x + from, x + to)); }
        return found;
    }
    private void Stand(List<(BarRow Row, int At, (bool Right, int Kind, int Nth) Key, double From, double To)> all)
    {
        double k = _mon.Scale; foreach (var (row, i, key, from, _) in all) if (_seats.TryGetValue(key, out var p)) { row.Move(i, p.Is == Room.Spot.Home && !p.Moves ? 0 : Math.Round((p.At.At - from) * k) / k, Math.Clamp(p.Seen.At, 0, 1)); if (p.Is == Room.Spot.Home && !p.Moves) _seats.Remove(key); } else row.Move(i, 0, 1);
        if (_strip == false) Lift();
    }
    private void Glide()
    {
        if (_glide != null) return; _glided = Stopwatch.GetTimestamp(); var b = Power.Read(); Pacer pace = null!; pace = _glide = new Pacer(Frame) { Limit = Motion.Rate(b.HasBattery && !b.Charging ? 60 : 0) }; pace.Start();
        void Frame()
        {
            if (Ui.Live(this) == IntPtr.Zero || Content is not UIElement all) { pace.Stop(); return; } long now = Stopwatch.GetTimestamp(); double dt = Math.Min(0.05, (now - _glided) / (double)Stopwatch.Frequency) / Motion.Length; _glided = now; bool moves = false;
            foreach (var p in _seats.Values) { if (!p.Moves) continue; if (p.Wait > 0) p.Wait -= dt; else p.Moves = !(p.At.Step(dt, 0.9, 0.25, 8) & p.Seen.Step(dt, 1, 0.01, 12)); moves |= p.Moves; }
            if (!moves) { pace.Stop(); _glide = null; }
            Stand(Groups(all));
        }
    }
}
