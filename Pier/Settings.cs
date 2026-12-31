using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Pier;

public sealed class IconEdit { public string? Name { get; set; } public string? Image { get; set; } public double Scale { get; set; } = 1; }
public sealed class DockCommand { public string Name { get; set; } = ""; public string Target { get; set; } = ""; public string Args { get; set; } = ""; }
public sealed class AppFolder { public string Name { get; set; } = "Folder"; public List<string> Apps { get; set; } = new(); }

/// <summary>All state the app keeps, in one readable JSON file.</summary>
/// <summary>What happens to the windows of one app when they open: the screen (Display.Key, or empty: any), the place (max, center or one of Snapper.Places, or empty: as the app wants), and above all others.
/// All: also for further windows, while another one of the app is open.</summary>
public sealed class AppRule { public string Screen { get; set; } = ""; public string Place { get; set; } = ""; public bool Top { get; set; } public bool All { get; set; } }

public sealed class Settings
{
    public List<string> Pins { get; set; } = new()
    {
        "Microsoft.Windows.Explorer", "MSEdge", "Chrome", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App",
        "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"
    };
    public List<AppFolder> Folders { get; set; } = new();
    public double IconSize { get; set; } = 48;
    public double Magnify { get; set; } = 1.6;
    public string DockMode { get; set; } = "overlay"; // overlay (floats over windows), reserve, autohide, smart
    public string DockEdge { get; set; } = "bottom";  // bottom, left, right
    public double Spacing { get; set; } = 8;
    public double EdgeGap { get; set; } = 6;
    public double DockOpacity { get; set; } = 0.45;
    public bool Glass { get; set; } = true;            // blur what is behind the dock and top bar
    public bool Tiles { get; set; } = true;            // put every icon on a rounded tile
    public bool Popups { get; set; } = true;           // Pier's own volume and brightness pop-up
    public bool TaskBadges { get; set; } = true;       // progress and badges of programs on their dock icons, while the taskbar is hidden
    public bool HangNotices { get; set; } = true;      // says when an app doesn't respond, and offers to end it, after a question (Frozen.cs)
    public bool DialogSigns { get; set; } = true;      // a question mark on the icon of an app whose dialog waits behind other windows
    public bool ReturnApps { get; set; } = true;       // after a restart, the first window of each app goes back to where the app was (places.json)
    public string OpenOn { get; set; } = "click";     // the screen for an app that is started (Arrivals.cs): click, work (the one in use), or empty: as the app wants
    public bool TrayIcons { get; set; } = true;        // the icons beside the clock of the hidden taskbar, in a list in the top bar (Tray.cs)
    public List<string> TrayInBar { get; set; } = new(); // those that stand in the bar itself: apps, or "tray:" and one of Windows' own
    public Dictionary<string, string> TrayPlaces { get; set; } = new(); // others with a choice of their own: "news" for the bar while they have something new, or empty for the list
    public string TrayOthers { get; set; } = "";       // and all without one, also those of new apps: empty, news or bar
    public string Look { get; set; } = "";             // empty for Pier's own, or "violet", which is "Soft" (Looks.cs)
    public bool PopSpring { get; set; } = true;        // the pop-ups of the top bar spring open
    public bool Lively { get; set; } = true;           // in the look "Soft": the dock makes room, the bar slides, Launchpad opens in a wave
    public bool Guard { get; set; } = true;            // a tiny second program puts the taskbar back if Pier is ended by force (Guard.cs)
    public Dictionary<string, AppRule> AppRules { get; set; } = new(); // app -> where its windows open
    public bool DiskNotices { get; set; } = true;
    public string PowerPlugged { get; set; } = "";     // power mode to use when plugged in; empty: leave alone
    public string PowerBattery { get; set; } = "";
    public string Language { get; set; } = "";         // empty: the Windows language
    public string Accent { get; set; } = "";           // empty: built in, "windows": the Windows colour, "wallpaper", or #RRGGBB
    public string WallColour { get; set; } = "";       // what Looks.Look found in the wallpaper, so that the next start has it at once
    public bool MinimizedInDock { get; set; }          // minimized windows stand in the dock as live pictures
    public double ShowDelay { get; set; }              // milliseconds the pointer must wait before a hidden dock appears
    public Dictionary<string, DockCommand> Commands { get; set; } = new();
    public List<WebSearch> Searches { get; set; } = new(); // "yt cats" in Launchpad
    public bool MusicMore { get; set; } = true;        // shuffle, repeat and 15 seconds back and forward
    public List<string> MusicSkip { get; set; } = new(); // players that aren't shown
    public Dictionary<string, string> FolderView { get; set; } = new(); // pinned folder -> grid, fan, list, open
    public Dictionary<string, string> FolderSort { get; set; } = new(); // pinned folder -> name, date, size
    public List<string> NoAnimation { get; set; } = new();     // apps that minimize without the animation
    public bool StageDesktop { get; set; }             // clicking the desktop puts the front app aside too
    public bool StageBeside { get; set; }              // an app that is opened joins those in front, instead of sending them to the side
    public bool ShowInUse { get; set; } = true;        // microphone, camera and location in use
    public bool BluetoothNotices { get; set; } = true;
    public string WeekStart { get; set; } = "";        // empty: the Windows format, or 0 (Sunday) to 6
    public bool Reflection { get; set; } = true;
    public bool IdleFade { get; set; }
    public bool Labels { get; set; } = true;
    public bool Dots { get; set; } = true;
    public bool Bounce { get; set; } = true;
    public bool ShowRunning { get; set; } = true;
    public bool LockIcons { get; set; }
    public string BarWhere { get; set; } = "";         // the screens with a top bar: main, all, or used (one that goes along to the screen in use)
    public string DockWhere { get; set; } = "";        // the same for the dock
    public bool DockScreens { get; set; }              // only read, from a file older than DockWhere: a dock on every screen
    public bool DockOwn { get; set; }                  // each dock shows only the windows of its own screen
    public string DockElsewhere { get; set; } = "go";  // with that, a click on an app that is open only on another screen: go there, or new: a new window here
    public bool DockEach { get; set; }                 // one icon for each window instead of one for each app
    public bool RecentFiles { get; set; } = true;
    public List<string> HiddenApps { get; set; } = new();      // running apps not shown in the dock
    public List<string> LaunchpadHidden { get; set; } = new();
    public Dictionary<string, IconEdit> Icons { get; set; } = new();
    public bool Previews { get; set; } = true;
    public double PreviewSize { get; set; } = 208;
    public double PreviewDelay { get; set; } = 400;
    public string Minimize { get; set; } = "genie";   // genie, scale, windows
    public double AnimationSpeed { get; set; } = 1;
    public string Mode { get; set; } = Motion.Balanced; // what movement may cost: efficient, balanced, performance (Motion.cs)
    public string ModeBattery { get; set; } = "";     // the same on battery; empty: no other
    public bool Launchpad { get; set; } = true;        // off: gone from the dock, the top bar and the menu
    public bool LaunchpadSmall { get; set; }           // a search box that grows with the results, instead of the full screen
    public double LaunchpadIcon { get; set; } = 72;
    public Dictionary<string, string> Corners { get; set; } = new(); // "top-left" etc. -> action
    public Dictionary<string, string> Hotkeys { get; set; } = new(); // action, or "app:" and an app -> "Ctrl+Alt+Space"
    public bool Stage { get; set; }
    public string StageSide { get; set; } = "left";    // left, right, outer: the side where no other screen follows
    public Dictionary<string, string> StageScreens { get; set; } = new(); // by monitor (Display.Key): left, right or off. A screen that isn't in it follows StageSide
    public bool HideMaximized { get; set; } = true;    // dock and Stage Manager step aside while the active window is maximized
    public string StageStrip { get; set; } = "auto";   // auto: slides away when a window needs the room; always
    public bool StageHideEmpty { get; set; } = true;  // with auto: hidden too while no window is open, until the pointer comes to the edge
    public double StageSize { get; set; } = 180;
    public string StageKeys { get; set; } = "";        // held with 1 to 9: brings that picture of Stage Manager to the front. Empty: off
    public bool StageKeysBeside { get; set; } = true;  // the same with Ctrl+Alt+Shift: beside those in front
    public bool StageNumbers { get; set; } = true;     // the numbers on the pictures, while there are such keys
    public bool StageSteady { get; set; } = true;      // while there are such keys: a window that goes to the side takes the place of the one that comes
    public bool SwitchFind { get; set; } = true;       // window switchers: typing finds a window
    public bool SwitchActs { get; set; } = true;       // and W closes the chosen one, M minimizes it
    public bool OverviewApart { get; set; } = true;    // the overview shows each window on its own screen; otherwise all on the one in use
    public bool OverviewSmall { get; set; } = true;    // and minimized windows, too
    public List<List<string>> StageGroups { get; set; } = new(); // apps that share the stage
    public List<StageSet> StageSets { get; set; } = new(); // named sets of apps, brought to the front together
    public bool StayFree { get; set; } = true;         // a window kept in every stage at the edge keeps its space (Stay.cs)
    public List<Scene> Scenes { get; set; } = new();
    public bool ReturnWindows { get; set; }            // open windows go back by themselves when screens change (Comeback.cs)
    public bool Warm { get; set; }                     // warmer colours at set times
    public string WarmFrom { get; set; } = "21:00";
    public string WarmTo { get; set; } = "07:00";
    public double WarmStrength { get; set; } = 0.5;
    public bool Suggested { get; set; }                // Launchpad shows apps that often come next, from Screen time
    public bool SnapDrag { get; set; }                 // Pier places windows dragged to a screen edge, instead of Windows
    public double SnapGap { get; set; } = 8;           // space around placed windows
    public bool SnapFine { get; set; }                 // also offer sixths and ninths of the screen
    public List<OwnPlace> OwnPlaces { get; set; } = new(); // places for windows that the user saved under a name
    public bool Grab { get; set; }                     // move a window from anywhere in it while GrabKey is held (Grab.cs)
    public string GrabKey { get; set; } = "Alt";       // "Alt", "Ctrl+Alt", "Alt+Shift" or "Win"
    public bool GrabSize { get; set; } = true;         // and with the right button, change its size
    public bool GrabAlign { get; set; } = true;        // its edges click into line with other windows and the screen (Sized.cs)
    public bool SnapAsk { get; set; } = true;          // after a window got one half, choose the one for the other half (Halves.cs)
    public bool SnapPairs { get; set; } = true;        // two windows side by side share the screen: if one gets another size, the other fills the rest (Pairs.cs)
    public bool SnapFront { get; set; } = true;        // and they come to the front together
    public List<string> GrabSkip { get; set; } = new(); // apps that need such a drag themselves
    public double PinSize { get; set; } = 340;         // the longer side of a new pinned picture (Pinned.cs)
    public bool PinThrough { get; set; }               // clicks go through pinned pictures
    public string Profile { get; set; } = "";          // the profile in use; empty until one is made
    public string ProfileOne { get; set; } = "";       // profile to use with one screen, and with more; empty: leave alone
    public string ProfileMany { get; set; } = "";
    public int ProfileScreens { get; set; }            // 1 or 2: how many screens there were when Pier last chose between those two. 0: never
    public bool SearchFiles { get; set; } = true;      // Launchpad also searches file names
    public List<string> SkipOutputs { get; set; } = new(); // sound outputs the key for the next one leaves out
    public bool MonitorBrightness { get; set; }        // also change the brightness of external monitors
    public bool SearchInside { get; set; } = true;     // and asks Windows' index for words inside files
    public bool LearnSearch { get; set; } = true;      // shows what is opened most first (uses.json)
    public Dictionary<string, string> Aliases { get; set; } = new(); // short names for Launchpad: app, "do:" action, "set:" page or layout -> what to type
    public List<WindowLayout> Layouts { get; set; } = new();
    public List<string> StageExcluded { get; set; } = new();
    public double ScreenRadius { get; set; }
    public string WallpaperFolder { get; set; } = "";
    public bool TopBarAutoHide { get; set; }
    public bool TopBarHideMaximized { get; set; }      // hidden only while the window in use is maximized
    public bool TopBarTint { get; set; } = true;       // takes on the colour of a maximized window
    public bool BarWheel { get; set; }                 // the wheel over the empty part of the bar changes the volume
    public string BarDouble { get; set; } = "";        // what a double-click there does, and a click with the middle button: an action, or empty
    public string BarMiddle { get; set; } = "";
    public bool DockWheel { get; set; }                // the same three for the empty part of the dock
    public string DockDouble { get; set; } = "";
    public string DockMiddle { get; set; } = "";
    public string IconMiddle { get; set; } = "";       // the middle button on an icon: empty for a new window, close, or minimize
    public bool Island { get; set; }                   // the pill at the top centre of the main screen
    public bool IslandMusic { get; set; } = true;      // what it keeps showing, besides news
    public bool IslandTimer { get; set; } = true;
    public bool IslandSides { get; set; } = true;      // several things side by side: music in the middle, a symbol on each side, then dots. Off: only the next one
    public string IslandShape { get; set; } = "circle"; // the design of the resting island: circle, u, float or flower (IslandForm.cs)
    public string IslandIdle { get; set; } = "";       // what is left of it while nothing is going on: nothing, or a dot, pill or line
    public bool IslandShelf { get; set; } = true;      // files dropped on it stay at hand
    public bool? ShelfCopies { get; set; }             // copied files and pictures go there by themselves. As long as the user hasn't chosen: together with the clipboard history
    public bool ShelfOnce { get; set; } = true;        // a copy leaves the shelf once it was dragged out; what is kept stays
    /// <summary>Copied files, folders and pictures go to the shelf, and the clipboard in the island shows only text.</summary>
    internal bool Shelves => Island && IslandShelf && (ShelfCopies ?? ClipHistory);
    /// <summary>New screenshots go there.</summary>
    internal bool Shoots => Island && IslandShelf && IslandShots;
    public bool IslandShots { get; set; }              // a new screenshot goes to the shelf (Shots.cs)
    public bool IslandTodo { get; set; }               // a to-do list (Todo.cs). Its texts are in a file of their own
    public bool DotsBehind { get; set; }              // a paler dot for an app without a window that still runs (StillOn.cs)
    public double CalmAfter { get; set; }             // minutes until a soft picture covers the screens; 0: never (Calm.cs)
    public double IconsAway { get; set; }              // seconds until the icons on the desktop go when nobody uses them; 0: they stay (DeskIcons.cs)
    public bool ReopenList { get; set; } = true;       // Launchpad shows what was closed last (Closed.cs). In memory only
    public bool IslandDownloads { get; set; } = true;
    public bool IslandWork { get; set; } = true;       // the progress of other programs, such as a copy in Explorer (Works.cs). Only while the taskbar is hidden
    public bool IslandNext { get; set; } = true;       // a note with a time, half an hour before
    public bool IslandNetwork { get; set; } = true;    // Wi-Fi and VPN coming and going
    public bool IslandCalm { get; set; } = true;       // focus at set times, and bedtime mode
    public bool IslandMeet { get; set; } = true;       // the next appointment, from calendar files that the user imported (Appointments.cs)
    public bool IslandPrompt { get; set; } = true;     // the teleprompter (Prompter.cs). Its text is in a file of its own
    public double PromptSize { get; set; } = 24;
    public int PromptPace { get; set; } = 130;         // words a minute
    public bool PromptHide { get; set; } = true;       // the island is left out of shared and recorded screens meanwhile
    public bool MirrorCodes { get; set; } = true;      // the open mirror reads QR codes and barcodes (Codes.cs)
    public bool IslandMirror { get; set; }             // the picture of the camera, on request (Mirror.cs). Off at first: it uses the camera
    public string MirrorCamera { get; set; } = "";     // which one; empty: the first
    public bool IslandBeat { get; set; }               // the bars beside a song follow the sound (Sound.cs). Off at first: Pier then listens to what the PC plays
    public bool DeviceBattery { get; set; } = true;    // says when headphones or a mouse run low (Charge.cs)
    public bool Peek { get; set; } = true;             // the space bar shows a file (Peek.cs)
    public bool IslandTop { get; set; } = true;        // the island stays in front of maximized windows; only a full-screen app hides it
    public bool IslandFollows { get; set; } = true;    // with several screens, the island comes to the one in use
    public List<string> IslandAway { get; set; } = new(); // apps in which the island shows only what is new
    public string IslandOpens { get; set; } = "point";  // when it opens: pointed at, "slow" (after a moment) or "click"
    public bool IslandLively { get; set; } = true;     // what arrives springs up (Arriving.cs)
    public bool WhoUses { get; set; } = true;          // drop a file on the island to see which program uses it (Who.cs)
    public bool ShelfJobs { get; set; } = true;        // right-click a file on the shelf for small jobs (FileJobs.cs); off: it takes the file off at once
    public bool WhereWas { get; set; }                 // back after ten minutes: which apps were in use, and the note left for then (WhereWas.cs)
    public bool MicTime { get; set; } = true;          // for how long an app has used the camera or microphone (Privacy.cs)
    public bool UseOff { get; set; } = true;           // a red sign while one of them is off
    public bool UseHistory { get; set; }               // which app used what in the last 24 hours (UseLog). Off at first: it is private
    public Dictionary<string, DateTime> NotifyMuted { get; set; } = new(); // apps whose notifications stay away until then
    public List<string> AwakeApps { get; set; } = new(); // the PC doesn't go to sleep while one of these has a window (Awake.cs)
    public bool AwakeFull { get; set; }                // or a full-screen app is open
    public bool AwakePlays { get; set; }               // or something plays
    public bool AwakeWaits { get; set; }               // or Pier waits for a job to be done
    public bool AwakeTimed { get; set; }               // or between these times
    public string AwakeFrom { get; set; } = "09:00";
    public string AwakeTo { get; set; } = "18:00";
    public bool AwakePlugged { get; set; } = true;     // all of that only with the charger
    public bool IslandNotify { get; set; }             // other apps' notifications in the island. Off at first: the user decides that Pier may read them
    public bool NotifyText { get; set; } = true;       // their text too, not only the title
    public bool NotifyCodes { get; set; } = true;      // a button that copies the sign-in code in one (OneTime.cs)
    public bool NotifyAlone { get; set; } = true;      // Windows' own pop-ups stay away meanwhile
    public bool NotifyQuiet { get; set; } = true;      // a sign for Do Not Disturb, with the number of silent ones
    public List<string> NotifySkip { get; set; } = new() { "Microsoft.WindowsAlarms_8wekyb3d8bbwe!App" }; // apps that keep Windows' pop-up: alarms need its buttons
    public Dictionary<string, int> SavedBanners { get; set; } = new(); // the user's "Show notification banners" for each app
    public bool ClipHistory { get; set; }              // the last things copied. Off at first: what is copied can be private
    public bool IslandClips { get; set; } = true;      // the history also in the island, as cards. Only while it is on
    public bool IslandClipNews { get; set; } = true;   // shows for a moment what was copied
    public bool IslandClipKey { get; set; } = true;    // the shortcut key opens the cards rather than the list
    public bool ClipSecrets { get; set; } = true;      // leaves out what looks like a password or an access key (Secrets.cs)
    public bool ClipPictures { get; set; } = true;
    public bool ClipKeep { get; set; }                 // also after a restart, encrypted in clips.dat
    public double ClipMost { get; set; } = 50;         // pinned ones don't count
    public List<string> ClipSkip { get; set; } = new(); // apps from which nothing is kept
    public bool IslandSignals { get; set; }            // messages that the user's own programs leave in a folder. Off at first: any program could
    public bool Hints { get; set; }                    // suggestions that fit the moment (Hints.cs)
    public bool Offers { get; set; }                   // what fits the app in front, such as pasting (Offers.cs). Off at first: it looks at what is copied
    public List<string> OffersOff { get; set; } = new(); // kinds the user doesn't want
    public List<string> OfferSkip { get; set; } = new(); // apps in which pasting isn't offered
    public bool OfferText { get; set; } = true;        // shows the copied text itself
    public List<string> HintsOff { get; set; } = new(); // kinds the user doesn't want
    public Dictionary<string, int> HintNos { get; set; } = new(); // how often in a row "Not now" was chosen for a kind
    public List<string> Clocks { get; set; } = new();  // time zones under the calendar
    public bool ShowNetSpeed { get; set; }
    public bool ShowFocus { get; set; } = true;        // the focus timer's symbol in the top bar
    public double FocusMinutes { get; set; } = 25;
    public bool FocusDim { get; set; } = true;         // darken everything but the window in use while it runs
    public bool Dim { get; set; }                      // the same all the time, without the timer
    public bool DimScreens { get; set; } = true;       // then also the screens that aren't in use
    public double DimStrength { get; set; } = 0.55;    // how dark, for both
    public bool ShowScreenTime { get; set; } = true;   // today's screen time in the top bar, if it is recorded
    public bool ShowKeyboard { get; set; }
    public string BarSpaces { get; set; } = "dots";     // the workspaces in the top bar: dots, numbers, or empty for none (Spaces.cs)
    public bool ShowBatteryTime { get; set; }
    public bool NowLine { get; set; } = true;          // one line of the user's own in the top bar. The line itself is in now.json
    public bool NowTime { get; set; }                  // with how long it has been there
    public bool SwapScreens { get; set; } = true;      // keys that swap two screens or gather all windows (Shift.cs)
    public bool SwapMinimized { get; set; } = true;    // also windows that the user minimized
    public bool PointerFollows { get; set; }           // to the other screen, after switching there by key
    public bool Tidy { get; set; } = true;             // keys that place the windows side by side, once
    public bool TidyMain { get; set; }                 // the one in use gets half of the screen
    public bool TidyStage { get; set; } = true;        // brings windows from the strip of Stage Manager, too
    public double TidyMost { get; set; } = 4;          // no more than so many, those used last
    public bool Drop { get; set; }                     // an app that a key slides over the work
    public string DropApp { get; set; } = "";
    public string DropEdge { get; set; } = "top";      // top, bottom, left, right
    public double DropSize { get; set; } = 50;         // how far it reaches in, in percent of the free area
    public double DropLong { get; set; } = 100;        // and how much of the edge it covers
    public bool DropTop { get; set; } = true;          // above the other windows until it is sent away
    public bool DropAway { get; set; }                 // goes by itself when another window is used
    public bool DropSlide { get; set; } = true;
    public bool ShowNetwork { get; set; } = true;
    public bool ShowVolume { get; set; } = true;
    public bool ShowBattery { get; set; } = true;
    public bool ShowDevices { get; set; }              // the batteries of Bluetooth devices in the top bar (Charge.cs)
    public List<string> QuickOrder { get; set; } = new(); // the quick settings (Quick.cs), with "do:" and an action for those the user added; empty for the standard order
    public List<string> QuickHidden { get; set; } = new();
    public List<string> BarOrder { get; set; } = new(); // the symbols on the right of the top bar, from left to right (BarSymbols); empty for the standard order
    public bool BarGivesWay { get; set; } = true;      // what the island would cover goes to the other side of the bar meanwhile (MakeRoom.cs)
    public List<string> BarNeeded { get; set; } = new(); // of these and the meters, those shown only when they matter: meters, speed, network, volume, battery, devices
    public double LowBattery { get; set; } = 30;       // from here down, in percent, the battery matters
    public bool WeekNumbers { get; set; }             // in the calendar
    public string DateFormat { get; set; } = "ddd MMM d";
    public string TimeFormat { get; set; } = "";       // empty: the Windows format
    public bool HideTaskbar { get; set; } = true;      // back when Pier quits
    public bool AllMonitors { get; set; }              // hot corners and round corners on every screen; before BarWhere and DockWhere, the bar and the dock too
    public bool TopBar { get; set; } = true;
    public bool ShowMeters { get; set; } = true;
    public string Appearance { get; set; } = "system"; // system, light, dark
    public bool ThemeTimes { get; set; }               // Windows light by day, dark by night
    public string DarkFrom { get; set; } = "19:00";
    public string LightFrom { get; set; } = "07:00";
    public string Theme { get; set; } = "";            // a folder name under themes\
    public int? SavedDocking { get; set; }
    public int? SavedMinAnimate { get; set; }          // the user's own Windows settings while ours are applied
    public string? SavedWallpaper { get; set; }
    public int? SavedLight { get; set; }               // the user's own Windows theme during bedtime mode: 1 apps light, 2 Windows light
    public int? SavedTheme { get; set; }               // the same without bedtime mode, while the theme follows the time (Daylight.cs)
    public int? ThemeSet { get; set; }                 // what Pier set instead
    public DateTime? ThemeAt { get; set; }             // the change that was made last
    public int? SavedTaskbarState { get; set; }        // the user's own taskbar state while ours is applied
    public List<string> SavedOnTop { get; set; } = new(); // windows Pier keeps on top now, as window:process
    public Borrowed? SavedDrop { get; set; }           // how the drop-down app's window was before
    public List<string> SavedAside { get; set; } = new(); // windows that were at the side on other workspaces when Pier ended

    public static string Dir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pier");
    public static string ThemesDir => Path.Combine(Dir, "themes");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    /// <summary>True if there was no settings file when Pier started.</summary>
    public static bool FirstRun { get; private set; }

    private static bool _unread;
    /// <summary>Reads a file that another program, such as a backup or a virus scanner, may hold for a moment.</summary>
    internal static string ReadAll(string file)
    {
        for (int i = 0; ; i++)
            try { return File.ReadAllText(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 15) { System.Threading.Thread.Sleep(100); }
    }
    public static Settings Load()
    {
        FirstRun = !File.Exists(FilePath);
        try
        {
            if (File.Exists(FilePath)) return (JsonSerializer.Deserialize<Settings>(ReadAll(FilePath)) ?? new()).Clean();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _unread = true; } // it may be all right: nothing is saved this time, so it stays as it is
        catch (JsonException)
        {
            // Keep a damaged file for the user instead of overwriting it.
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
        return new();
    }

    private Settings Clean()
    {
        if (BarWhere is not ("main" or "all" or "used")) BarWhere = AllMonitors ? "all" : "main"; if (DockWhere is not ("main" or "all" or "used")) DockWhere = AllMonitors || DockScreens ? "all" : "main"; // from an older file
        IconSize = double.IsFinite(IconSize) ? Math.Clamp(IconSize, 24, 96) : 48;
        Magnify = double.IsFinite(Magnify) ? Math.Clamp(Magnify, 1, 2.2) : 1.6;
        static double In(double v, double lo, double hi, double or) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : or;
        Spacing = In(Spacing, 0, 30, 8); EdgeGap = In(EdgeGap, 0, 40, 6); DockOpacity = In(DockOpacity, 0.05, 1, 0.45); PreviewSize = In(PreviewSize, 120, 400, 208);
        PreviewDelay = In(PreviewDelay, 100, 2000, 400); AnimationSpeed = In(AnimationSpeed, 0.3, 3, 1); LaunchpadIcon = In(LaunchpadIcon, 40, 110, 72); ScreenRadius = In(ScreenRadius, 0, 40, 0);
        StageSize = In(StageSize, 120, 280, 180); StageExcluded ??= new(); SavedAside ??= new(); StageGroups ??= new(); StageGroups.RemoveAll(g => g == null || g.Count < 2); StageSide ??= "left"; if (!IslandWindow.Forms.Any(f => f.Key == IslandShape)) IslandShape = "circle"; if (!IslandWindow.Idles.Any(f => f.Key == IslandIdle)) IslandIdle = ""; StageScreens ??= new(); foreach (var k in StageScreens.Where(x => x.Value is not (Pier.StageSides.Left or Pier.StageSides.Right or Pier.StageSides.Off)).Select(x => x.Key).ToList()) StageScreens.Remove(k); StageStrip ??= "auto"; HiddenApps ??= new(); LaunchpadHidden ??= new(); Icons ??= new(); Corners ??= new(); Hotkeys ??= new(); SavedOnTop ??= new(); NotifySkip ??= new(); ClipSkip ??= new(); HintsOff ??= new(); OffersOff ??= new(); OfferSkip ??= new(); HintNos ??= new(); ClipMost = In(ClipMost, 10, 200, 50); SavedBanners ??= new(); Aliases ??= new(); foreach (var k in Aliases.Where(a => string.IsNullOrWhiteSpace(a.Value)).Select(a => a.Key).ToList()) Aliases.Remove(k);
        Layouts ??= new(); Layouts.RemoveAll(l => l?.Windows == null || l.Id == null || !l.Id.StartsWith(Pier.Layouts.Key)); foreach (var l in Layouts) { l.Name ??= ""; l.Windows.RemoveAll(w => w?.App == null); foreach (var w in l.Windows) { w.Screen ??= ""; w.X = In(w.X, -1, 1, 0); w.Y = In(w.Y, -1, 1, 0); w.W = In(w.W, 0.02, 2, 1); w.H = In(w.H, 0.02, 2, 1); } } WallpaperFolder ??= ""; DateFormat ??= ""; TimeFormat ??= "";
        if (DropEdge is not ("bottom" or "left" or "right")) DropEdge = "top"; DropApp ??= ""; DropSize = In(DropSize, 20, 100, 50); DropLong = In(DropLong, 30, 100, 100); TidyMost = In(TidyMost, 2, 9, 4); PromptSize = In(PromptSize, 14, 48, 24); PromptPace = Math.Clamp(PromptPace, 60, 260); MirrorCamera ??= ""; if (SavedDrop is { Window: null }) SavedDrop = null;
        if (DockElsewhere != "new") DockElsewhere = "go"; if (!Pier.StageKeys.All.Contains(StageKeys)) StageKeys = "";
        StageSets ??= new(); StageSets.RemoveAll(x => x?.Apps == null || x.Id == null || !x.Id.StartsWith(Pier.StageSets.Key)); foreach (var x in StageSets) { x.Name ??= ""; x.Apps.RemoveAll(a => a == null); }
        OwnPlaces ??= new(); OwnPlaces.RemoveAll(p => p?.Id == null || !p.Id.StartsWith(Pier.OwnPlaces.Key)); foreach (var p in OwnPlaces) { p.Name ??= ""; p.X = In(p.X, -1, 1, 0); p.Y = In(p.Y, -1, 1, 0); p.W = In(p.W, 0.02, 2, 1); p.H = In(p.H, 0.02, 2, 1); }
        if (!Pier.Grab.Keys.Any(k => k.Key == GrabKey)) GrabKey = "Alt"; GrabSkip ??= new(); PinSize = In(PinSize, 160, 900, 340);
        Scenes ??= new(); Scenes.RemoveAll(x => x?.Id == null || !x.Id.StartsWith(Pier.Scenes.Key)); foreach (var x in Scenes) { x.Name ??= ""; x.Layout ??= ""; x.Output ??= ""; x.OutputName ??= ""; x.Power ??= ""; x.Theme ??= ""; x.When ??= ""; x.Of ??= ""; x.OfName ??= ""; x.Days ??= ""; if (Schedule.Time(x.At) == null) x.At = "09:00"; x.Focus = In(x.Focus, 0, 180, 0); }
        if (Schedule.Time(WarmFrom) == null) WarmFrom = "21:00"; if (Schedule.Time(WarmTo) == null) WarmTo = "07:00"; WarmStrength = In(WarmStrength, 0.1, 1, 0.5);
        IconsAway = double.IsFinite(IconsAway) ? Math.Clamp(IconsAway, 0, 3600) : 0; CalmAfter = double.IsFinite(CalmAfter) && CalmAfter > 0 ? Math.Clamp(CalmAfter, 1, 240) : 0; IslandAway ??= new(); NotifyMuted ??= new(); AwakeApps ??= new(); if (IslandOpens is not ("slow" or "click")) IslandOpens = "point"; if (Schedule.Time(AwakeFrom) == null) AwakeFrom = "09:00"; if (Schedule.Time(AwakeTo) == null) AwakeTo = "18:00";
        SkipOutputs ??= new(); if (Schedule.Time(DarkFrom) == null) DarkFrom = "19:00"; if (Schedule.Time(LightFrom) == null) LightFrom = "07:00";
        Clocks ??= new(); Clocks.RemoveAll(string.IsNullOrWhiteSpace); if (Clocks.Count > 6) Clocks.RemoveRange(6, Clocks.Count - 6); Accent ??= ""; WeekStart ??= ""; Commands ??= new(); FolderView ??= new(); FolderSort ??= new(); NoAnimation ??= new(); ShowDelay = In(ShowDelay, 0, 1000, 0); PowerPlugged ??= ""; PowerBattery ??= ""; Language ??= ""; DockMode ??= "overlay"; DockEdge ??= "bottom"; Minimize ??= "genie";
        if (Look != Looks.Soft) Look = ""; WallColour ??= ""; if (Pier.Theme.Read(WallColour) == null) WallColour = ""; if (IconMiddle is not ("close" or "minimize")) IconMiddle = ""; static bool Tray(string? w) => w is "" or "news" or "bar"; if (!Tray(TrayOthers)) TrayOthers = ""; TrayPlaces ??= new(); foreach (var k in TrayPlaces.Where(x => !Tray(x.Value)).Select(x => x.Key).ToList()) TrayPlaces.Remove(k); TrayInBar ??= new(); AppRules ??= new(); Full(AppRules); foreach (var r in AppRules.Values) { r.Screen ??= ""; if (r.Place is not ("max" or "center") && !Snapper.Places.ContainsKey(r.Place ?? "") && !OwnPlaces.Exists(p => p.Id == r.Place)) r.Place = ""; }
        if (OpenOn is not ("" or "work")) OpenOn = "click"; LowBattery = In(LowBattery, 10, 80, 30); if (BarSpaces is not ("" or "numbers")) BarSpaces = "dots"; if (!Motion.Modes.Any(m => m.Key == Mode)) Mode = Motion.Balanced; if (!Motion.Modes.Any(m => m.Key == ModeBattery)) ModeBattery = ""; BarNeeded ??= new(); BarOrder = BarSymbols.Kept(BarOrder ?? new()); QuickOrder ??= new(); QuickOrder.RemoveAll(x => x == null); QuickOrder = Quick.Kept(QuickOrder); QuickHidden ??= new(); QuickHidden.RemoveAll(x => !Quick.Of(QuickOrder).Contains(x ?? "")); BarDouble ??= ""; BarMiddle ??= ""; DockDouble ??= ""; DockMiddle ??= ""; DimStrength = In(DimStrength, 0.1, 0.8, 0.55); FocusMinutes = In(FocusMinutes, 1, 180, 25); Profile ??= ""; ProfileOne ??= ""; ProfileMany ??= ""; ProfileScreens = Math.Clamp(ProfileScreens, 0, 2); SnapGap = In(SnapGap, 0, 40, 8); Pins ??= new(); Folders ??= new(); Theme ??= ""; Appearance ??= "system";
        static void Full<T>(Dictionary<string, T> d) where T : class { foreach (var k in d.Where(x => x.Value == null).Select(x => x.Key).ToList()) d.Remove(k); } // a file edited by hand may hold empty entries
        foreach (var l in new[] { Pins, NoAnimation, HiddenApps, LaunchpadHidden, NotifySkip, ClipSkip, HintsOff, OffersOff, OfferSkip, GrabSkip, SkipOutputs, StageExcluded, SavedOnTop, SavedAside, BarNeeded, TrayInBar, IslandAway, AwakeApps }.Concat(StageGroups)) l.RemoveAll(x => x == null); StageGroups.RemoveAll(g => g.Count < 2);
        MusicSkip ??= new(); MusicSkip.RemoveAll(string.IsNullOrWhiteSpace); Searches ??= new(); Searches.RemoveAll(x => x == null); foreach (var x in Searches) { x.Word ??= ""; x.Name ??= ""; x.Address ??= ""; } if (Searches.Count > 40) Searches.RemoveRange(40, Searches.Count - 40);
        Full(Commands); Full(FolderView); Full(FolderSort); Full(Icons); Full(Corners); Full(Hotkeys); Folders.RemoveAll(f => f == null); foreach (var f in Folders) { f.Name ??= ""; (f.Apps ??= new()).RemoveAll(x => x == null); } foreach (var x in Commands.Values) { x.Name ??= ""; x.Target ??= ""; x.Args ??= ""; }
        return this;
    }

    /// <summary>What a new installation begins with.</summary>
    internal static Settings Standard() => new Settings().Clean();

    /// <summary>Gives every app the ID it has now. True if that changed something.</summary>
    public bool Rename(Func<string, string> now)
    {
        bool any = false; string To(string id) { string n = now(id); any |= n != id; return n; }
        void All(List<string> l) { var n = l.Select(To).ToList(); if (n.SequenceEqual(l)) return; l.Clear(); l.AddRange(n.Distinct()); }
        void Keys<T>(Dictionary<string, T> d, string before = "") { foreach (var k in d.Keys.Where(k => k.StartsWith(before, StringComparison.Ordinal)).ToList()) { string n = before + To(k[before.Length..]); if (n == k) continue; d.TryAdd(n, d[k]); d.Remove(k); } }
        foreach (var l in new[] { Pins, NoAnimation, HiddenApps, LaunchpadHidden, StageExcluded, ClipSkip, GrabSkip, TrayInBar, IslandAway, AwakeApps, MusicSkip }.Concat(StageGroups).Concat(StageSets.Select(x => x.Apps)).Concat(Folders.Select(f => f.Apps))) All(l); StageGroups.RemoveAll(g => g.Count < 2);
        const string Tile = Quick.Own + Actions.AppKey; foreach (var l in new[] { QuickOrder, QuickHidden }) for (int i = 0; i < l.Count; i++) if (l[i].StartsWith(Tile, StringComparison.Ordinal)) l[i] = Tile + To(l[i][Tile.Length..]);
        Keys(Icons); Keys(AppRules); Keys(Aliases); Keys(Hotkeys, "app:"); foreach (var w in Layouts.SelectMany(l => l.Windows)) w.App = To(w.App); DropApp = To(DropApp); foreach (var x in Scenes.Where(x => x.When is "app" or "gone")) x.Of = To(x.Of); return any;
    }

    public bool Export(string file) { try { File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    /// <summary>What this could start or reach that isn't in the settings in use: its own commands, and whatever names a place on the network or the web. Shown before a file is loaded, because it may come from someone else.</summary>
    internal List<string> Reaches(Settings now)
    {
        var all = Commands.Values.Where(c => now.Commands.Values.All(o => o.Target != c.Target || o.Args != c.Args)).Select(c => (c.Target + " " + c.Args).Trim()).ToList(); var known = new HashSet<string>(); Look(JsonSerializer.SerializeToElement(now), known); var here = new HashSet<string>(); Look(JsonSerializer.SerializeToElement(this), here);
        string[] Opens(Settings s) => (s.Layouts ?? new()).SelectMany(l => l?.Windows ?? new()).Select(w => w?.App ?? "").Append(s.DropApp ?? "").Where(a => a.StartsWith(AppEntry.ExePrefix, StringComparison.Ordinal)).Select(a => a[AppEntry.ExePrefix.Length..]).ToArray(); all.AddRange(Opens(this).Except(Opens(now), StringComparer.OrdinalIgnoreCase)); // a scene may open a layout by itself, when a screen comes or goes
        return all.Concat(here.Except(known)).Where(x => x.Length > 0).Distinct().ToList();
        static void Look(JsonElement e, HashSet<string> to)
        {
            if (e.ValueKind == JsonValueKind.String) { if (Away(e.GetString()!)) to.Add(e.GetString()!); }
            else if (e.ValueKind == JsonValueKind.Array) foreach (var x in e.EnumerateArray()) Look(x, to);
            else if (e.ValueKind == JsonValueKind.Object) foreach (var x in e.EnumerateObject()) { if (x.Name is nameof(Commands) || x.Name.StartsWith("Saved")) continue; /* listed above; never taken from a file */ if (Away(x.Name)) to.Add(x.Name); Look(x.Value, to); }
        }
    }
    /// <summary>True for a web address or a path on another computer. Windows' names of monitors begin like such a path but aren't one.</summary>
    internal static bool Away(string s)
    {
        if (s.Contains("://")) return true; foreach (var p in new[] { Actions.AppKey, AppEntry.ExePrefix }) if (s.StartsWith(p)) s = s[p.Length..]; s = s.Replace('/', '\\'); if (!s.StartsWith(@"\\")) return false;
        return !(s.StartsWith(@"\\?\") || s.StartsWith(@"\\.\")) || !s[4..].StartsWith("DISPLAY", StringComparison.OrdinalIgnoreCase) || s.Contains(@"\.."); // other names of this kind can lead to another computer, too
    }
    public static Settings? Import(string file)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(file))?.Clean(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Save()
    {
        Past.Written?.Invoke(); if (_unread) return;
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
