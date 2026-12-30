using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pier;

/// <summary>
/// Screen time, limits, focus, breaks and bedtime. It listens to the window tracker and to the clock's minute; one timer is set for the exact moment
/// a limit runs out. Apps are only ever minimized, never closed. The rules themselves are in WellbeingData.cs.
/// </summary>
internal sealed class Wellbeing : IDisposable
{
    public const string Glyph = "\uE95E", EyeGlyph = "\uE890", MoveGlyph = "\uE805", BedGlyph = "\uE708", FocusGlyph = "\uE916";
    private const int Warn = 300, Pass = 15; // seconds before a limit; minutes an app that had to wait may be left alone without waiting again
    private static readonly string[] Free = { "Microsoft.Windows.Explorer", "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel" };
    private readonly App _app; private readonly Meter _meter; private readonly DispatcherTimer _due = new(DispatcherPriority.Background);
    private readonly Dictionary<string, DateTime> _passes = new(StringComparer.OrdinalIgnoreCase); private readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);
    private bool _open; private List<Win> _seen = new(); private readonly Dictionary<IntPtr, string> _elsewhere = new(); /* windows on other workspaces */ private DateTime _day = DateTime.Today, _saved = DateTime.Now, _breakAfter; private DateTime? _focusSkip, _focusTold, _bedSkip, _bedTold; private bool _locked, _closed, _byHand, _inBedtime;
    private double _eyes, _move; private string? _last, _held; private long _heldAt, _minute; private IntPtr _stuck; private WellCard? _card; private Dictionary<DateTime, UseDay>? _demo;

    public UseBook Book { get; private set; } public WellRules Rules { get; private set; }
    /// <summary>A break from focus: the apps are allowed until then.</summary>
    public DateTime? PauseUntil { get; private set; }
    public bool BedOn { get; private set; }
    public event Action? Changed;

    public Wellbeing(App app)
    {
        _app = app; Book = new UseBook(Path.Combine(Settings.Dir, "usage"), DateTime.Now); Rules = WellRules.Load(Path.Combine(Settings.Dir, "wellbeing.json"));
        _meter = new Meter { Booked = Booked, Rested = () => _eyes = _move = 0 }; _due.Tick += (_, _) => { _due.Stop(); Look(); };
        app.Tracker.ForegroundChanged += Look; app.Tracker.Raised += Front; app.Activated += Mine; app.Tracker.Changed += Windows; app.Status.Minute += Tick; app.Focus.Changed += Look;
        SystemEvents.SessionSwitch += OnSession; SystemEvents.PowerModeChanged += OnPower; Windows(); Minute();
        if (!BedOn && app.Settings.SavedLight != null) Evening.TakeOver(app.Settings, false, false); // left over from a crash
    }

    /// <summary>The list of apps was read again, and an app may have another ID now.</summary>
    public void Renamed() { Rules.Clean(); Book.Today.Clean(); }

    /// <summary>Anything that needs to know which app is in use.</summary>
    private bool Active => Rules.Record || Rules.EyeBreaks || Rules.MoveBreaks || Rules.Slow.Count > 0 || Rules.FocusApps.Count > 0;
    public UseDay Day(DateTime d) => _demo != null ? _demo.GetValueOrDefault(d.Date) ?? new() : Book.Read(d);
    /// <summary>Today's seconds up to this moment.</summary>
    public double Total => Day(DateTime.Today).Seconds + (Rules.Record && _demo == null ? _meter.Pending(DateTime.Now, null) : 0);
    public static string Text(double seconds) { int m = (int)(seconds / 60); return m < 60 ? L.T("{0} min", m) : L.T("{0} h", m / 60) + (m % 60 > 0 ? " " + L.T("{0} min", m % 60) : ""); }
    public static string NameOf(string id) => Catalog.Find(id)?.Name ?? (id.StartsWith(AppEntry.ExePrefix) ? Path.GetFileNameWithoutExtension(id) : id);
    /// <summary>File Explorer, Windows' settings and Task Manager always stay within reach.</summary>
    public static bool CanHold(AppEntry a) => !a.BuiltIn && !a.IsFolder && !Free.Contains(a.Id, StringComparer.OrdinalIgnoreCase) && !(Path.GetFileName(a.Exe) ?? "").Equals("Taskmgr.exe", StringComparison.OrdinalIgnoreCase);
    private static bool Has(List<string> l, string id) => l.Contains(id, StringComparer.OrdinalIgnoreCase);

    // ---- which time counts ---------------------------------------------------------------------------------

    private static bool Own() { Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid); return pid == Environment.ProcessId; }
    private void Booked(string id, string name, DateTime from, DateTime to) { double s = (to - from).TotalSeconds; _eyes += s; _move += s; if (Rules.Record && _demo == null) Book.Add(id, name, from, to); }
    private void Front() { if (Own() == (_last != null)) Look(); } // while one of Pier's own windows is in front, the app behind it isn't in use
    private void Mine(object? s, EventArgs e) => _app.Dispatcher.BeginInvoke(Front); // the tracker doesn't hear of Pier's own windows
    /// <summary>An app counts as opened when its first window appears, but not when the user only comes to the workspace it is on.</summary>
    private void Windows()
    {
        var wins = _app.Tracker.Windows; var here = wins.Select(w => w.Handle).ToHashSet(); bool arrived = _app.Tracker.Arrived;
        foreach (var w in _seen) if (!here.Contains(w.Handle) && Native.IsWindow(w.Handle) && !Workspace.Has(w.Handle)) _elsewhere[w.Handle] = w.App.Id;
        foreach (var h in _elsewhere.Keys.Where(h => !Native.IsWindow(h)).ToList()) _elsewhere.Remove(h);
        if (_open && !arrived && Rules.Record && _demo == null)
        {
            var before = _seen.Select(w => w.App.Id).Concat(_elsewhere.Values).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var w in wins) if (before.Add(w.App.Id)) Book.Opened(w.App.Id, w.App.Name);
        }
        foreach (var h in here) _elsewhere.Remove(h); _seen = wins; _open = true;
    }
    private void OnSession(object s, SessionSwitchEventArgs e) => _app.Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return;
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect) { _locked = true; _due.Stop(); _meter.Stop(DateTime.Now, Native.Idle()); Book.Save(); _card?.Close(); }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect) { if (e.Reason == SessionSwitchReason.SessionUnlock && Rules.Record) { Book.Turn(DateTime.Now); Book.Unlocked(); } _locked = false; Minute(); }
    });
    private void OnPower(object s, PowerModeChangedEventArgs e) => _app.Dispatcher.BeginInvoke(() => { if (_closed) return; if (e.Mode == PowerModes.Suspend) { _meter.Stop(DateTime.Now, Native.Idle()); Book.Save(); } else if (e.Mode == PowerModes.Resume) Minute(); });

    private void Tick() { long m = DateTime.Now.Ticks / TimeSpan.TicksPerMinute; if (m != _minute) { _minute = m; Minute(); } } // the clock may show seconds
    private void Minute()
    {
        if (_closed || _demo != null) return; var now = DateTime.Now; Bedtime(now); Theme(); if (_locked) return; Look();
        if (FocusUntil(now) is { } until && until != _focusTold) { _focusTold = until; Osd.Message(FocusGlyph, L.T("Focus until {0}", until.ToString("t")), null); }
        if (PauseUntil <= now) PauseUntil = null; Breaks(now); if ((now - _saved).TotalMinutes is >= 5 or < 0) { _saved = now; Book.Save(); }
        Changed?.Invoke();
    }
    /// <summary>The app in use changed, or something about it is due.</summary>
    private void Look()
    {
        if (_closed || _locked || _demo != null) return; var now = DateTime.Now; if (now.Date != _day) { _day = now.Date; _warned.Clear(); } if (Rules.Record) Book.Turn(now);
        if (!Active) { _due.Stop(); return; }
        var a = Own() ? null : _app.Tracker.ActiveApp; _meter.Tick(now, a?.Id, a?.Name ?? "", Native.Idle(), _app.Status.Playing || _app.Tracker.Fullscreen);
        if (_app.Tracker.Foreground != _stuck) _stuck = IntPtr.Zero; _last = Guard(now, a) ? null : a?.Id;
    }

    // ---- limits, focus, waiting ----------------------------------------------------------------------------

    public DateTime? FocusUntil(DateTime now) => Rules.FocusApps.Count > 0 && Rules.FocusTimes.Until(now) is { } u && u != _focusSkip ? u : null;
    /// <summary>The apps chosen for focus are held back now.</summary>
    public bool FocusOn(DateTime now) => !(PauseUntil > now) && Rules.FocusApps.Count > 0 && (FocusUntil(now) != null || _app.Focus.Running && !_app.Focus.Paused);
    public void Rest(int minutes) { PauseUntil = DateTime.Now.AddMinutes(minutes); Look(); Changed?.Invoke(); }
    public void EndRest() { PauseUntil = null; Look(); Changed?.Invoke(); }
    public void SkipFocus() { _focusSkip = FocusUntil(DateTime.Now); PauseUntil = null; Look(); Changed?.Invoke(); }

    private double Used(string id, DateTime now) => (Book.Today.Apps.TryGetValue(id, out var u) ? u.Seconds : 0) + _meter.Pending(now, id);
    private (double Left, bool Whole)? Left(string id, DateTime now) => Rules.Record ? Rules.Left(id, Used(id, now), Total, now) : null;

    /// <summary>Holds the app in use back if it must be, or sets the timer for the moment it will. True if it was held back.</summary>
    private bool Guard(DateTime now, AppEntry? a)
    {
        _due.Stop(); if (a == null || !CanHold(a) || _stuck != IntPtr.Zero) return false; bool focus = Has(Rules.FocusApps, a.Id); double wait = double.MaxValue;
        if (focus && FocusOn(now)) { Hold(a, "focus"); return true; } if (focus && PauseUntil is { } rest && rest > now) wait = (rest - now).TotalSeconds;
        if (Has(Rules.Slow, a.Id)) { if (a.Id != _last && !(_passes.TryGetValue(a.Id, out var p) && p > now)) { Hold(a, "slow"); return true; } _passes[a.Id] = now.AddMinutes(Pass); }
        if (Left(a.Id, now) is { } l)
        {
            if (l.Left <= 0) { Hold(a, l.Whole ? "day" : "limit"); return true; }
            if (l.Left > Warn) wait = Math.Min(wait, l.Left - Warn);
            else { wait = Math.Min(wait, l.Left); if (_warned.Add(l.Whole ? "*" : a.Id)) { string left = Text(Math.Ceiling(l.Left / 60) * 60); Osd.Message(Glyph, L.T(l.Whole ? "{0} left for today" : "{0} left for {1} today", left).Replace("{1}", a.Name), null); } }
        }
        if (wait < 86400) { _due.Interval = TimeSpan.FromSeconds(wait + 0.2); _due.Start(); } return false;
    }

    private void Hold(AppEntry a, string why)
    {
        if (_held == a.Id && _card != null && Environment.TickCount64 - _heldAt < 700) { _due.Interval = TimeSpan.FromSeconds(0.8); _due.Start(); return; } // Windows is still busy with it: looked at again right after
        var wins = _app.Tracker.Windows.Where(w => w.App == a && !w.Minimized).ToList(); if (wins.Count == 0) return; var front = wins.Find(w => w.Handle == _app.Tracker.Foreground) ?? wins[0];
        _held = a.Id; _heldAt = Environment.TickCount64; var at = Native.MonitorFromWindow(front.Handle, 2); void Aside() { foreach (var w in wins) { _app.Going(w.Handle); w.Minimize(); } } if (wins.Count > 1) _app.Quietly(Aside); else Aside();
        var now = DateTime.Now; void Back() { _held = null; _app.Restore(front); } string safe = L.T("It was only minimized. Nothing is closed."); var ok = new WellCard.Choice("OK", () => { }, true);
        if (why == "focus")
        {
            WellCard.Choice Rests(int m) => new(L.T("{0} min break", m), () => { Rest(m); Back(); }); string until = FocusUntil(now) is { } u ? L.T("Focus until {0}", u.ToString("t")) + ". " : "";
            Card(at, FocusGlyph, L.T("{0} is paused while you focus", a.Name), until + safe, 0, null, ok, Rests(5), Rests(15), Rests(30));
        }
        else if (why == "slow") Card(at, "\uE823", L.T("Do you want to open {0}?", a.Name), L.T("Take a breath first."), 10, null, new WellCard.Choice("Not now", () => { }, true), new WellCard.Choice("Open", () => { _passes[a.Id] = DateTime.Now.AddMinutes(Pass); Back(); }, false, true));
        else
        {
            bool day = why == "day"; double used = day ? Total : Used(a.Id, now); string said = !day && Rules.Limits.GetValueOrDefault(a.Id) == 0 ? L.T("You chose not to use it.") : L.T(day ? "You have used this PC for {0} today." : "You have used it for {0} today.", Text(used));
            Card(at, Glyph, day ? L.T("Time's up for today") : L.T("Time's up for {0}", a.Name), said + " " + safe, 0, null, ok, new WellCard.Choice("5 more minutes", () => { string key = day ? "*" : a.Id; var t = DateTime.Now; _warned.Add(key); Rules.Allow(key, day ? Total : Used(a.Id, t), 300, t); Back(); }), new WellCard.Choice("Change limit", () => { _app.ShowSettings(); _app.OpenSettings("Wellbeing"); }));
        }
        StillThere(front.Handle);
    }
    /// <summary>A program running as administrator can't be minimized by Pier while a dialog of it is open. It is told once, and then left alone until another window is used.</summary>
    private async void StillThere(IntPtr h) { for (int i = 0; i < 10; i++) { await System.Threading.Tasks.Task.Delay(150); if (_closed || Native.IsIconic(h) || !Native.IsWindow(h)) return; } if (Native.GetForegroundWindow() == h) _stuck = h; }

    private void Card(IntPtr monitor, string glyph, string title, string text, int seconds, Action? over, params WellCard.Choice[] choices)
    {
        _card?.Close(); if ((Native.Monitors().Find(m => m.Handle == monitor) ?? Native.Monitors().Find(m => m.Primary)) is not { } mon) return;
        var c = _card = new WellCard(mon, glyph, title, text, seconds, over, choices); c.Closed += (_, _) => { if (_card == c) _card = null; }; c.Show();
    }

    // ---- breaks --------------------------------------------------------------------------------------------

    private void Breaks(DateTime now)
    {
        if (_card != null || _meter.IsAway || now < _breakAfter) return; bool move = Rules.MoveBreaks && _move >= Rules.MoveEvery * 60, eyes = Rules.EyeBreaks && _eyes >= Rules.EyeEvery * 60; if (!move && !eyes) return;
        if (_app.Tracker.Fullscreen || _app.Tracker.Filled && _app.Status.Playing || InUse.Read("microphone").Count > 0 || InUse.Read("webcam").Count > 0) return; // a film, a game or a call: asked again in a minute
        Break(move);
    }
    public void Break(bool move)
    {
        void Done() { _eyes = 0; if (move) _move = 0; } bool heard = false; WellCard? mine = null; void Over() { if (heard) return; heard = true; Done(); System.Media.SystemSounds.Asterisk.Play(); mine?.Close(); } // the eyes are elsewhere, so the end is heard
        var at = Native.MonitorFromWindow(_app.Tracker.Foreground, 2); var skip = new WellCard.Choice("Skip", Done); var later = new WellCard.Choice("In 5 minutes", () => _breakAfter = DateTime.Now.AddMinutes(5));
        if (move) Card(at, MoveGlyph, L.T("Time to move"), L.T("Stand up, stretch and walk a little."), 300, Over, skip, later); else Card(at, EyeGlyph, L.T("Rest your eyes"), L.T("Look at something far away, about 6 metres or more."), 20, Over, skip, later);
        mine = _card;
    }

    // ---- bedtime -------------------------------------------------------------------------------------------

    internal bool Locked => _locked;
    public DateTime? BedUntil => Rules.Bedtime.Until(DateTime.Now);
    private void Bedtime(DateTime now)
    {
        var until = Rules.Bedtime.Until(now); if (_inBedtime && until == null) _byHand = false; _inBedtime = until != null; // turned on by hand, it ends with the schedule
        bool want = _byHand || until != null && until != _bedSkip; if (want != BedOn) { BedOn = want; Evening.TakeOver(_app.Settings, want && Rules.BedDark, want && Rules.BedGrey); Changed?.Invoke(); }
        if (!BedOn && Rules.BedRemind > 0 && Rules.Bedtime.Next(now) is { } next && (next - now).TotalMinutes <= Rules.BedRemind && next != _bedTold) { _bedTold = next; Osd.Stay(BedGlyph, L.T("Bedtime mode starts at {0}", next.ToString("t"))); }
    }
    /// <summary>The theme that follows the time of day. It is looked after here, because bedtime mode has the first say.</summary>
    public void Theme() { if (_closed) return; Daylight.Run(_app.Settings, DateTime.Now, BedOn && Rules.BedDark); if (!_app.Posing) Evening.Warm(Daylight.Warmth(_app.Settings, DateTime.Now)); }
    public void ToggleBed() { if (BedOn) { _byHand = false; _bedSkip = BedUntil; } else { _byHand = true; _bedSkip = null; } Bedtime(DateTime.Now); }

    // ---- changes -------------------------------------------------------------------------------------------

    /// <summary>The rules were changed in Settings.</summary>
    public void Edited()
    {
        Rules.Save(); Past.Written?.Invoke(); if (_demo != null) return; _warned.Clear(); _stuck = IntPtr.Zero; if (_app.Tracker.ActiveApp is { } a) _passes.TryAdd(a.Id, DateTime.Now.AddMinutes(Pass)); // the app behind Settings was already open
        if (BedOn) Evening.TakeOver(_app.Settings, Rules.BedDark, Rules.BedGrey); Bedtime(DateTime.Now); Look(); if (!Rules.Record) Book.Save(); Changed?.Invoke();
    }
    public bool Clear() { bool all = Book.Clear(); if (_demo == null) Changed?.Invoke(); return all; }
    /// <summary>Apps to choose from: the ones used lately first, then all others.</summary>
    public List<(string Id, string Name)> Choices()
    {
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < 14; i++) foreach (var (id, u) in Day(DateTime.Today.AddDays(-i)).Apps) used[id] = used.GetValueOrDefault(id) + u.Seconds;
        return used.OrderByDescending(u => u.Value).Select(u => Catalog.Find(u.Key)).OfType<AppEntry>().Concat(_app.Tracker.Windows.Select(w => w.App)).Concat(Catalog.Apps.Where(a => a.IsProgram)).Where(CanHold).DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(a => (a.Id, a.Name)).ToList();
    }

    /// <summary>Apps that often come next at this time or after the app in front, without those that are open.</summary>
    public List<AppEntry> Suggested(int most)
    {
        if (!Rules.Record) return new(); var open = _app.Tracker.Windows.Select(w => w.App.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Habits.Next(Enumerable.Range(0, Habits.Days).Select(d => Day(DateTime.Today.AddDays(-d))), _app.Tracker.ActiveApp?.Id, DateTime.Now.Hour, id => !open.Contains(id) && !_app.Settings.LaunchpadHidden.Contains(id) && Catalog.Find(id) is { IsProgram: true }, most).Select(id => Catalog.Find(id)!).ToList();
    }

    /// <summary>Made-up days, for pictures only. Nothing of it is saved, and no app is held back.</summary>
    internal void Demo()
    {
        Book.Writes = false; var file = Rules.File; Rules = new WellRules { Writes = false, File = file, Record = true, DayLimit = 480, EyeBreaks = true, MoveBreaks = true }; _demo = new();
        var apps = Catalog.Apps.Where(a => a.IsProgram && CanHold(a)).Take(9).ToList(); if (apps.Count == 0) return; Rules.Limits[apps[0].Id] = 60; Rules.Limits[apps[^1].Id] = 0; Rules.FocusApps.Add(apps[0].Id); Rules.FocusTimes.On = Rules.Bedtime.On = true; Rules.Always.Add(apps[^1].Id); Rules.Slow.Add(apps[0].Id);
        for (int d = 0; d < 14; d++)
        {
            var day = new UseDay { Unlocks = 5 + d * 3 % 7 }; _demo[DateTime.Today.AddDays(-d)] = day; if (d == 5) continue;
            for (int i = 0; i < apps.Count; i++) { var u = day.Of(apps[i].Id, apps[i].Name); u.Opened = 1 + (i * 5 + d) % 6; for (int h = 8; h < 20 - d % 3; h++) u.Hours[h] = h == 13 ? 0 : (int)(3300 * (0.55 + 0.4 * Math.Sin(h * 1.7 + d)) / (1 + i * i * 0.6) / 2.2); }
            for (int h = 0; h < 24; h++) { int at = h * 3600 + 60; for (int i = 0; i < apps.Count; i++) { var u = day.Apps[apps[(i + h) % apps.Count].Id]; int s = u.Hours[h]; if (s < AppUse.Brief) continue; u.Stretch(at, Math.Min(at + s, (h + 1) * 3600)); at += s; } }
        }
        Changed?.Invoke();
    }
    internal IEnumerable<(string Name, Window Card)> DemoCards()
    {
        string name = Rules.Limits.Count > 0 ? NameOf(Rules.Limits.Keys.First()) : "App"; var at = Native.Monitors().Find(m => m.Primary)!.Handle; string safe = L.T("It was only minimized. Nothing is closed."); static void No() { }
        Card(at, Glyph, L.T("Time's up for {0}", name), L.T("You have used it for {0} today.", Text(3600)) + " " + safe, 0, null, new WellCard.Choice("OK", No, true), new("5 more minutes", No), new("Change limit", No)); yield return ("limit", _card!);
        Card(at, FocusGlyph, L.T("{0} is paused while you focus", name), safe, 0, null, new WellCard.Choice("OK", No, true), new(L.T("{0} min break", 5), No), new(L.T("{0} min break", 15), No), new(L.T("{0} min break", 30), No)); yield return ("focus", _card!);
        Card(at, "\uE823", L.T("Do you want to open {0}?", name), L.T("Take a breath first."), 10, null, new WellCard.Choice("Not now", No, true), new("Open", No, false, true)); yield return ("wait", _card!);
        Break(false); yield return ("eyes", _card!); Break(true); yield return ("move", _card!); _card?.Close();
    }

    public void Dispose()
    {
        if (_closed) return; _closed = true; _due.Stop(); _meter.Stop(DateTime.Now, Native.Idle()); Book.Save(); _card?.Close(); if (BedOn) Evening.TakeOver(_app.Settings, false, false); Evening.Warm(0); Daylight.Restore(_app.Settings);
        _app.Tracker.ForegroundChanged -= Look; _app.Tracker.Raised -= Front; _app.Activated -= Mine; _app.Tracker.Changed -= Windows; _app.Status.Minute -= Tick; _app.Focus.Changed -= Look; SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower;
    }
}

/// <summary>The dark Windows theme and a screen without colours, while bedtime mode is on.</summary>
internal static class Evening
{
    private static bool _grey, _on; private static double _warm;
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public static void TakeOver(Settings s, bool dark, bool grey)
    {
        if (dark && s.SavedLight == null)
        {
            int now = Read(); if (now != 0) { s.SavedLight = now; s.Save(); Actions.Light(0, 0); } // written first, so a crash can be undone
        }
        else if (!dark && s.SavedLight is int old) { Actions.Light(old & 1, old >> 1 & 1); s.SavedLight = null; s.Save(); }
        if (grey == _grey) return; _grey = grey; if (!Paint()) _grey = false;
    }
    /// <summary>Takes blue, and a little green, out of all screens: 0 none, 1 most. Together with the screen without colours it gives a warm grey.</summary>
    public static void Warm(double much) { if (Math.Abs(much - _warm) < 0.005) return; _warm = much; if (!Paint()) _warm = 0; }
    /// <summary>Windows' theme now: 1 apps light, 2 Windows light.</summary>
    internal static int Read() { using var k = Registry.CurrentUser.OpenSubKey(Key); return (k?.GetValue("AppsUseLightTheme") is 0 ? 0 : 1) | (k?.GetValue("SystemUsesLightTheme") is 0 ? 0 : 2); }
    /// <summary>What each colour of the screen becomes, as Windows wants it: a row for red, green and blue going in, a column for each coming out.</summary>
    internal static float[] Colours(bool grey, double warm)
    {
        var m = new float[25]; m[18] = m[24] = 1; var part = new[] { 0.2126, 0.7152, 0.0722 }; var left = new[] { 1, 1 - 0.32 * warm, 1 - 0.68 * warm };
        for (int from = 0; from < 3; from++) for (int to = 0; to < 3; to++) m[from * 5 + to] = (float)((grey ? part[from] : from == to ? 1 : 0) * left[to]);
        return m;
    }
    /// <summary>Windows has one such effect for all screens, so both wishes go into it. Windows itself brings the colours back if Pier is ended, so nothing needs to be remembered.</summary>
    private static bool Paint()
    {
        bool want = _grey || _warm > 0; if (want && !_on && !(_on = Native.MagInitialize())) return false; if (!_on) return true;
        bool done = Native.MagSetFullscreenColorEffect(Colours(_grey, _warm)); if (!want || !done) { Native.MagUninitialize(); _on = false; } return done;
    }
}

/// <summary>A card in the middle of the screen with a few buttons, and seconds that run down if there are any. It never takes the keyboard from the app in use.</summary>
internal sealed class WellCard : Window
{
    /// <summary>What a button says and does. The main one stands out; one that waits can be pressed only once the seconds are over.</summary>
    internal sealed record Choice(string Text, Action Do, bool Main = false, bool Waits = false);
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) }; private DateTime _end;

    public WellCard(Native.MonitorInfo mon, string glyph, string title, string text, int seconds, Action? over, Choice[] choices)
    {
        Title = "Pier Wellbeing"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
        var icon = Ui.Glyph(glyph, 30); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        TextBlock Line(string t, double size, string colour) => new TextBlock { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 400 }.Themed(TextBlock.ForegroundProperty, colour);
        var head = Line(title, 18, "Text"); head.FontWeight = FontWeights.SemiBold; head.Margin = new Thickness(0, 12, 0, 5); var left = Line("", 30, "Text"); left.Margin = new Thickness(0, 12, 0, 0); left.Visibility = seconds > 0 ? Visibility.Visible : Visibility.Collapsed;
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0), MaxWidth = 460 }; var waiting = new List<Button>();
        foreach (var c in choices) { var b = new Button { Content = L.T(c.Text), IsDefault = c.Main, Margin = new Thickness(4), FontSize = 13, IsEnabled = !(c.Waits && seconds > 0) }; b.Click += (_, _) => { Close(); c.Do(); }; if (c.Waits) waiting.Add(b); row.Children.Add(b); }
        Content = new Border { Padding = new Thickness(28, 24, 28, 20), MinWidth = 340, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Child = new StackPanel { Children = { icon, head, Line(text, 13, "SubText"), left, row } } }.Themed(Border.BackgroundProperty, "Panel").Themed(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetName(this, title + ". " + text); AutomationProperties.SetLiveSetting(head, AutomationLiveSetting.Assertive); var hwnd = Ui.Handle(this); Native.MakeOverlay(hwnd);
        void Tell() { int s = Math.Max(0, (int)Math.Ceiling((_end - DateTime.UtcNow).TotalSeconds)); left.Text = s >= 60 ? $"{s / 60}:{s % 60:00}" : s.ToString(); if (s > 0) return; _tick.Stop(); waiting.ForEach(b => b.IsEnabled = true); if (waiting.Count > 0) left.Visibility = Visibility.Hidden; over?.Invoke(); }
        if (seconds > 0) { _end = DateTime.UtcNow.AddSeconds(seconds); _tick.Tick += (_, _) => Tell(); Tell(); _tick.Start(); }
        SizeChanged += (_, _) => Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, mon.Work.Left + (int)(mon.Work.Width - ActualWidth * mon.Scale) / 2, mon.Work.Top + (int)(mon.Work.Height - ActualHeight * mon.Scale) / 2, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOSIZE);
    }
    protected override void OnClosed(EventArgs e) { _tick.Stop(); base.OnClosed(e); }
}
