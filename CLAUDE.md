# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Pier is a macOS-style dock, top bar, Launchpad and Stage Manager for Windows 10/11 (C#, WPF, .NET 8). Two rules shape the whole design: it works fully offline, and it uses almost no CPU when idle.

## Commands

The SDK may be installed per user, while the `dotnet` on PATH has only runtimes (`dotnet --list-sdks` prints nothing). Then use `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`, as `make-setup.ps1` does. There is no solution file, so name the project:

    dotnet build Pier                                  # also runs the privacy check
    dotnet publish Pier -c Release -r win-x64 --no-self-contained -o ..\Pier-app
    powershell -ExecutionPolicy Bypass -File make-setup.ps1   # both installers + SHA256SUMS.txt into ..\release

`make-setup.ps1` also replaces `..\Pier-app` and `..\Pier-Setup.exe`. These output folders are outside the repository. The standalone installer leaves out the .NET parts Pier can't need (`LeftOut` in `Pier.csproj`). Before adding one there, or using more of .NET, run Pier from a `--self-contained` build and open every window: a missing part shows only when something asks for it.

There is no test project or linter. To check a change, use the built `Pier.exe` with:

- `--data DIR`: separate settings folder, so the user's own `%LOCALAPPDATA%\Pier` isn't touched
- `--snapshot DIR`: renders Pier's own windows (dock, bar, every Settings page, Launchpad, the window switcher, the wellbeing cards) to PNG, then exits. What appears follows the settings, so put a partial `settings.json` in the `--data` folder first, e.g. `{"Island": true, "Appearance": "dark", "Language": "de"}`; the island is off by default and then not rendered
- `--bench FILE`: writes startup time, memory, animation cost and idle CPU (also the island's, if on), then exits. Use it to check the idle rule; leave the PC alone meanwhile. It takes about 25 s, or 65 s with the island on: wait for it instead of killing it
- `--render gpu|software`
- `--quit`: closes the running Pier properly; `--restore`: puts back Windows settings after a forced kill

Only one instance can run (a mutex, regardless of `--data`): if Pier is already open, a second one exits at once with code 0 and no output. `--data` separates only Pier's files; a test run still changes real Windows state. The taskbar is hidden by default, so put `"HideTaskbar": false` in the test folder's `settings.json` unless that is what you test. The original Windows values are kept in the settings of the run that changed them, so after a forced kill use `--restore` with the same `--data`. Close Pier with `--quit`, not by killing it. An unhandled error leaves `crash.txt` in the settings folder (the `--data` one in a test run), so look there when Pier disappears. `--quit` closes whichever copy is running, which may be the one the user works with.

`--snapshot` and `--bench` don't cover movement in Stage Manager; that needs real windows on the real desktop. Processor use alone doesn't show whether it is smooth: count how often `DwmFlush` returns in a second and compare that with the screen's refresh rate.

## Privacy check

`Pier.PrivacyCheck` inspects the compiled `Pier.dll` after every build and fails it (`PIER001`) for banned namespaces and types (networking, clipboard, geolocation, notifications, screen capture and others), any string containing a web address, any database connection other than Windows' local search index (`Inside.cs`), and any native import not on its allowlist. Objects created by name (`GetTypeFromProgID`) appear in no type list, so it checks their names as strings. A new `DllImport` therefore needs a deliberate entry in `Pier.PrivacyCheck/Program.cs`. Don't loosen the check to get a build through; some functions are left out on purpose (for example the Wi-Fi scan functions, which Windows treats as reading the location).

## Architecture

**`App.cs` is the hub.** It owns the settings, the shared services and all windows, and connects service events to windows. `Build()` closes and recreates every dock, bar, stage and corner window for each monitor; it runs at startup, on display changes, when Explorer restarts and after settings changes. State that must survive a rebuild can't live only in those windows.

**Services raise events, windows react:**
- `WindowTracker` (`Windows.cs`) follows other apps' windows through out-of-context WinEvent hooks and merges bursts into one rescan. A `Win` is a handle plus its `AppEntry`.
- `Status` (`TopBarWindow.cs`) supplies the clock's `Minute` event, volume, disks and other system state.
- `Catalog` and `Icons` (`Apps.cs`) list Start menu apps, match windows to apps and load icons. App IDs are the keys used throughout settings; `sys:*` (an action from `Actions.cs`), `cmd:*` (a user's command or link, in `Settings.Commands`) and `sep:*` (a separator) are entries Pier draws itself.
- A hidden "Pier Listener" window in `App.cs` receives hot keys, shell-hook, device and power messages.

Some classes are in files whose names don't suggest them: `Taskbar`, `AppBar`, `Power`, `Audio` and `Meters` in `System.cs`; `Genie` (the minimize animation), `HotCorner` and `DayWallpaper` in `Extras.cs`; `InUse` (microphone and camera), `FanWindow` and `DockShots` in `More.cs`; `Bluetooth`, `PowerMode` and `Disks` in `Osd.cs`; `Layer` in `Stage.cs`; `Evening` in `Wellbeing.cs`; `Brightness` and `NetSpeed` in `Actions.cs`; `Startup` (start with Windows) in `Theme.cs`; `Workspace` in `Windows.cs`; `MonitorInfo` in `Native.cs`.

Three windows are partial classes spread over several files: `TopBarWindow` (menus in `BarPopups.cs`, screen time in `WellbeingPages.cs`), `SettingsWindow` (Screen time and Wellbeing pages in `WellbeingPages.cs`) and `IslandWindow` (also `Activities.cs` and `Shelf.cs`).

**Settings flow.** `Settings` is one JSON-serialized class. UI code changes a property and calls `App.ApplySettings()`, which after a 200 ms debounce saves, reapplies theme and language, and calls `Build()`. For changes to dock contents only, `SetPins` and `RebuildDocks` avoid that full rebuild. A new setting needs a property with a default, handling in `Settings.Clean()` (clamp numbers, replace null strings and collections), and a control in `SettingsWindow.cs`. Profiles are whole `Settings` files; values shared by all profiles are copied across in `Profiles.Switch`, and the `Saved*` values in `App.Replace`. `Save` writes every property, so changing a default reaches only new installations (and "Reset everything"), while a new property's default also reaches existing users. A Settings page is filled when it is first opened, so another page can still be empty; one whose controls depend on one of its own switches redraws itself with `Again(page, ...)`.

**Borrowed Windows settings.** When Pier hides the taskbar or changes the minimize animation, window snapping, Windows theme or wallpaper, the user's original value is kept in a `Saved*` setting, written before the change so a crash can be undone. Taskbar, animation, snapping, the bedtime theme (`Evening`), the theme that follows the time (`Daylight`), and windows kept on top (`OnTop`), are put back on exit (`App.OnExit`; the two themes through `Wellbeing.Dispose`), on a crash (`App.Fail`) and by `--restore` (`App.Main`); anything new of this kind must be covered in all three.

`Daylight` acts once per change of theme (`ThemeAt`), so a theme chosen by hand stays until the next one. While `Evening` holds the dark theme, it changes only `SavedLight`, the theme `Evening` will put back; so when both are undone, `Evening` comes first.

**Actions.** `Actions.Names` and `Actions.Run` define everything that hot corners, shortcut keys and built-in dock icons can do; add new commands to both. Settings offers a shortcut key for each one in `Names` (except calendar and clock); hot corners, and mostly Launchpad search, offer only those in `CornerActions`.

Two kinds of ID are also valid actions, for shortcut keys: `app:` plus an app ID, and a layout's `layout:*` ID. `Actions.Exists` accepts both.

**Window layouts and Launchpad.** `Layouts.cs` saves places as fractions of the work area and waits for newly started apps through `Tracker.Changed`. In `Search.cs`, a result's `Key` files its short name (`Settings.Aliases`) and its count (`Learn.cs`, `uses.json`); files and windows have none, so they are never recorded.

Launchpad is the heaviest window, so it is written to stay light: the app list is read again only when `Catalog.UpdateAsync` finds a change, file names and Windows' index are read only when typing pauses, `Finish` gives the keyboard back, then draws the window a few times as one pixel before closing it, because the graphics driver otherwise keeps its full-screen drawing surface for good (measure this on the real desktop: on a hidden one it is freed anyway), and text uses half-transparent colours, because `Opacity` needs an extra surface. When measuring its memory, wait at least 15 s after closing: the graphics driver keeps freed surfaces for a while.

**Switchers.** `KeySwitcher` (`Switcher.cs`) is the shared base of the window switcher and the one for Stage Manager: it takes the keyboard only while it is open and chooses when the held keys are let go. The window switcher sorts by `Tracker.ByUse()`, which is kept from foreground events. The one for Stage Manager lists windows (`StageManager.Choices`): those in front, then the strip from top to bottom.

**External monitors.** `Monitors.cs` holds the logic without interface or Windows calls, so it can be tested with a made-up `IMonitorLink`; `MonitorLink.cs` is the real one. Everything goes one question at a time on another thread, and only when a slider or key needs it, never at startup. Never read a monitor's capabilities: on some monitors that crashes Windows. The first read and write per monitor leave a note on disk (`monitor-try.txt`); if it is still there at the next start, the feature turns itself off.

**Island.** `IslandState` (`Island.cs`) lives as long as `App`; `IslandWindow` is recreated by `Build()`. `Osd.Level`, `Message` and `Stay` offer each pop-up to the island first and fall back to their own window, so callers always use `Osd`. The island window keeps one width and animates a clip shape inside it; its height is set only before and after a movement. `IslandState.Items()` lists what is going on, most pressing first; each item has a small view and an open one (key plus `+`) made in `IslandWindow.Make`. When the top bar hides itself, the island stays unless the window in use reaches under it (`Covers`); then only news is shown (`Quiet`). The shelf is in `Shelf.cs` (locations only, `shelf.json`); downloads, stopwatch and world clocks are in `Activities.cs`. `Search.Typed` reads whole commands typed in Launchpad.

**Wellbeing.** `Wellbeing` (`Wellbeing.cs`) lives as long as `App` and does screen time, limits, focus, breaks and bedtime. `WellbeingData.cs` holds the rules and arithmetic, with no Windows or UI calls and the time passed in, so it can be tested on its own. `Look()` runs on foreground changes and once a minute; `Guard` decides whether to hold an app back and otherwise arms one timer for the exact moment a limit ends. Its rules are in `wellbeing.json` and `usage\DATE.json`, not in `Settings`: controls for them pass `W.Edited` as the last argument of `Check`/`Slide`/`Pick`, which avoids a `Build()`. `AppUse.Times` keeps the exact stretches that the `Timeline` chart draws; the totals come from `Hours`. `Wellbeing.Demo()` supplies made-up data for `--snapshot`.

**Stage Manager** (`Stage.cs`) has one `Card` per window, not per app: windows of the app in front share the screen until one is minimized. Groups are of apps, so `ByUse` puts the windows of a group next to each other. There is one `StageManager` per screen, whatever `AllMonitors` says (that is for the bar, the dock and the corners), and each looks only at its own windows (`Here`): `Tracker.ActiveApp` counts only on the screen it is on. Moving a window to another screen is no change of the active app, so `App.OtherScreen` tells the stages.

When a screen is unplugged, Windows moves its windows away and later back by itself, but a minimized one would open out of sight, and Windows no longer knows the place of one that was moved meanwhile. So `App.Homes` notes the places of minimized windows on the other screens while those are there, `InSight` brings a window that opens out of sight onto the screen that is left, and `Home` takes back only those. To test it, `DisplaySwitch.exe /internal` and `/extend` do the same as the cable. `_put` holds the windows that Pier itself minimized; `Build()` hands them from the old `StageManager` to the new one (`Adopt`), and `BringBack` shows them again when the feature is turned off or Pier closes. A window on its way back counts as in front for a moment (`Expect`), otherwise its picture would return to the strip.

When the user comes to another workspace (virtual desktop), its open windows appear all at once, and none of them may be minimized. `WindowTracker.Rescan` compares `Workspace.Current()` with the last one and puts them in `Tracker.Kept` (it outlives a `Build()`); `StageManager.InFront` counts them as in front until another app is brought in, so ask it instead of comparing with `_front`. On the way there Windows also makes the desktop active, which looks like a click on it: `App.DesktopClicked` waits a moment to tell them apart. Never restore a window on another workspace from afar: Windows often minimizes it again on arrival. `App._later` holds such windows until the user is there; on exit they come back last, after the bars have given their room back. They are also written to `Settings.SavedAside`, because Windows may minimize them again if Pier restarts before the user goes there. If Pier ends on an empty workspace they stay minimized: restoring them could make Windows jump to their workspace.

A card either flies (`From` to `To`: minimized, dragged, sliding in or out) or `Rides` the wheel, where `At` follows `Goal` and `Seat` turns the place, counted from the middle, into a rectangle. `_aim` is how far the wheel is turned. Cards out of sight hold no thumbnails. The strip window (icons, names, click areas) is redrawn whole by WPF, so nothing in it may change in every frame while the wheel turns.

Each picture is cut into columns, and Windows draws every column separately, so their number decides how smooth movement is: `Columns` at rest and for the last pixels, `Some` while the wheel turns, `Few` in flight. A card first asks Windows for `Some`, and for the rest (`Complete`) when it stands still. Measured on a 90 Hz screen with integrated graphics, the turning wheel showed about 84 frames a second with 7 columns, 46 with 12 and 40 with 22. Few slanted columns look like stairs, so pictures straighten while they turn (`Flat`) instead of getting more columns. Windows may draw in the middle of an update, so `Draw` moves the columns in an order that lets neighbours overlap for a moment instead of leaving a gap; when their number changes, new ones come first and surplus ones are hidden last.

**Live window pictures** (previews, Stage Manager, minimized windows in the dock, the minimize animation) are DWM thumbnails drawn by Windows. Pier never reads other windows' pixels. They need a window but no drawing by WPF, so `Layer.ClickThrough` also disposes the `CompositionTarget`: WPF would otherwise keep a picture as large as the window (over 20 MB for a full screen). Use it only for windows that Windows draws.

**Quitting** closes the windows one after another before `OnExit` runs (WPF does that), so code that Windows can call meanwhile, such as window hooks, must get handles with `Ui.Live`, which is zero for a closed window; `Ui.Handle` throws and ends Pier.

## Conventions

- **Idle cost:** use system events rather than polling. Repeating timers run only while something needs them, such as an open pop-up. Animations use `Pacer`, which is started when movement begins and stopped when it settles; each start makes a thread, so the dock stops it only a few frames after the last movement. Dock icons move with render transforms and its background (`Pill`) with a geometry, not layout. Avoid `OpacityMask` on anything that moves: each one needs a surface of its own in every frame, so the dock's reflections have the fade in the picture (`Drawn.Soft`).
- **Text:** English is the translation key. Pass interface text through `L.T(...)`; `Ui.Label` and `Ui.Item` already do. Add new strings to all six files in `Pier/lang`; nothing checks this, and a missing one silently shows in English.
- **UI** is built in C#; `Controls.xaml` holds only shared styles. Use `.Themed(property, "Key")` with the colour keys in `Theme.cs` so themes and dark mode work. For check boxes, radio buttons and toggles use `Ui.Switched`, not `Click`: Narrator and other helpers change them without a click.
- **Window handles:** get them with `Ui.Handle`. It starts a window that has no size yet with one pixel, because WPF would reserve memory for the large default size; set the real size with `SetWindowPos` afterwards.
- **Coordinates:** Win32 calls use physical pixels, WPF uses units scaled by `MonitorInfo.Scale`. The dock computes positions as "along" and "depth" and converts them with `Map`, so one layout serves all three edges. Windows cuts a window longer than the screen, so the spare room at both ends of the dock window (`_margin`) must leave it within the screen.
- `Setup/Setup.cs` is compiled by the .NET Framework compiler included in Windows, so it must stay C# 5 (no `$""`, `?.` or expression-bodied members).
- **README:** its "Good to know" list is the user documentation. Update it with any change users will notice.
- **Version:** change it in both `Pier/Pier.csproj` and `Setup/Setup.cs`, in a commit of its own named `Pier X.Y.Z`. It is the last commit on the branch.
- **Releases:** work reaches `main` through a pull request with a merge commit, and `vX.Y.Z` tags that merge commit. The GitHub release holds both installers and `SHA256SUMS.txt` from `..\release`; its notes are `..\release\RELEASE-NOTES.md`, outside the repository.
