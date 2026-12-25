# Pier

A macOS-style dock, top bar and app launcher for Windows 10/11. It never connects to the internet.

![The dock, top bar and two open windows](screenshots/desktop.png)

**Stage Manager** keeps one app in front and every other window at the side as a live picture, on a wheel you can turn. With several screens, each has its own: on or off, at the left or right.

![Stage Manager with five windows on a wheel at the side, one of them pointed at and showing its close button](screenshots/stage-manager.png)

**The island** at the top centre shows music, timers, downloads and notifications, and offers what fits the app in front, such as pasting what you just copied. With the clipboard history on, it also has your recent copies as cards. It is off at first (Settings > Top bar).

![The island at the top of the screen, offering to paste copied text into the Notes window](screenshots/island.png)

Also: a window switcher, window layouts and snapping, scenes, clipboard history, a file shelf, focus timer, screen time and wellbeing.

| Launchpad | Settings |
|---|---|
| ![Launchpad showing installed apps](screenshots/launchpad.png) | ![The Dock page in Settings](screenshots/settings.png) |

## Install

Two installers on the [Releases page](https://github.com/ayushkumar605575/pier/releases/latest), for Windows 10 (2004 or later) and 11, 64-bit:

- `Pier-Setup-Standalone.exe` (55 MB) includes everything. Choose this one if unsure.
- `Pier-Setup.exe` (8 MB) needs Microsoft's free .NET 10 Desktop Runtime (x64). An older Pier is only updated once that is installed.

They are not code-signed yet, so Windows may warn about an unknown publisher; `SHA256SUMS.txt` lets you check a download.

## Good to know

Right-click an empty part of the dock for Settings or Quit.

- Settings: `%LOCALAPPDATA%\Pier\settings.json`. A crash writes `crash.txt` in the same folder; nothing is sent.
- Themes: `%LOCALAPPDATA%\Pier\themes\NAME\theme.json` with any of `DockFill DockEdge BarFill Text SubText Panel Hover Accent Page Card Line Track Off` as `"#AARRGGBB"`, plus optional `icons\APP NAME.png`.
- Pier hides the Windows taskbar while it runs, and puts it back when you quit. To keep the taskbar, turn this off in the welcome window or in Settings > Dock, or right-click an empty part of the dock and choose "Show Windows taskbar". An update keeps the choice you already have.
- Tray icons: while the taskbar is hidden, the small arrow in the top bar shows it, with the icons beside its clock. It goes again when you click elsewhere. "Show the tray icons" in Settings > Shortcuts does the same with a key, also without the top bar.
- Over a full-screen video or game, the volume and brightness slider appears on the screen it fills. The dock, the top bar and Stage Manager stay away from that screen as long as it is filled, also while you work on another one.
- Dock icons: middle-click or Shift+click opens a new window, the wheel goes through the app's windows, and holding a dragged file over an icon brings its window forward. Middle-click a preview to close that window.
- Window switcher: set a key for "Switch windows" in Settings > Shortcuts (suggested: Ctrl+Alt+Return). It shows live pictures of all open windows, the one used last first. Hold the keys, move with the arrow keys and let go; a quick press goes back to the last window. It also works from a hot corner, with the mouse. Windows keeps Alt+Tab for itself, so that can't be used as the key.
- Keep a window on top: right-click its dock icon, or set a key in Settings > Shortcuts. Windows of programs running as administrator can't be kept on top. Pier lets all of them go when it quits; after a forced kill, run `Pier.exe --restore`.
- Keep the PC awake: from the quick settings in the top bar, with a key, or by typing `awake 60` or `awake 2 h` in Launchpad. The screen still turns off as usual. It doesn't stop sleep that you start yourself, or closing the lid, and on battery Windows may still let the PC sleep. It ends when Pier quits.
- Brightness of external monitors (Settings > General, off at first): a slider for each monitor in the quick settings. Pier's brightness keys and `brightness 60` then change the screen with the window in use. The monitor must support DDC/CI and have it turned on in its own menu; docks and adapters sometimes block it. So far it has been tried on one monitor only. A few monitors react badly, so save your work before the first try. If Windows stops during it, Pier turns this off at the next start. When a laptop's screen is copied to a monitor, only the laptop's screen changes.
- Taskbar or Windows minimize animation not back after a forced kill: run `Pier.exe --restore`.
- While the active window is maximized, the dock and Stage Manager hide; the dock also moves away from windows snapped side by side; rest the pointer at the screen edge to bring them back (Settings > Dock).
- The top bar takes on the colour of a maximized window. It can also hide while a window is maximized; point at the top edge to bring it back (Settings > Top bar). The island stays in front when the bar hides, also over a maximized window, as long as it has something to show. Only a full-screen app hides it. If it covers something you need, turn off "Always in front, except in full screen" there: over a maximized window, or one that reaches under it, it then shows only news such as the volume or a message.
- The empty part of the top bar can do something too (Settings > Top bar, off at first): turn the wheel there for the volume, and choose what a double-click and a middle-click do.
- So can the empty part of the dock, which is both its ends and the space around separators (Settings > Dock, off at first): the wheel for the volume, a double-click and a middle-click.
- The dock floats over windows. Other behaviours (hide when covered, auto-hide, reserve space) are in Settings > Dock.
- The genie and scale effects turn off Windows' own window animations while Pier runs, and restore them on exit. With Stage Manager on, Windows' animations stay on, and are paused only for the moments when Pier moves windows itself.
- Stage Manager (Settings > Stage Manager): one app in front, the others as live 3D pictures at the side. Every window has its own picture, also when several belong to one app: those share the screen until you minimize one. Click a picture to bring that window to the front. The pictures stand on the rim of a wheel, half of it hidden behind the screen edge, with at most five in sight; turn it with the mouse wheel or touchpad, or click the small arrow that says how many more there are. Point at a picture and click its X to close the window; if the app asks about unsaved work, its window comes to the front. The strip slides away when a window needs the room; point at the screen edge to bring it back. It also hides while all windows are minimized, unless you turn that off. Right-click a picture to keep that app out.
  Several screens: every screen has its own Stage Manager, also those without a dock. Each keeps its own app in front and its own pictures at the side, whatever you do on the others. A window dragged to another screen joins the one there. Unplug a screen and its windows come to the one that is left; plug it in again and they go back to their places, those at the side too.
  Its place on each screen: in Settings > Stage Manager, a picture shows your screens as they stand in Windows, however many there are. Click an edge to put the strip there, and click it again to leave that screen out; windows there then stay as in Windows itself. "Outer edges" does it for you: each screen uses the side where no other screen follows, and a screen between two others has none, so the strip isn't in the way when you go from one screen to the next. It follows when you connect, remove or rearrange screens. What you choose for one monitor is remembered for that monitor.
  Workspaces (Windows' virtual desktops): when you switch to another one, its open windows stay as they are, and you can click from one to the other. Minimize one to send it to the side; once you open another app or click a picture, the others go there too. If you quit Pier while on an empty workspace, windows at the side on other workspaces stay minimized.
  Side by side: Ctrl+click an app in the dock or in Launchpad (Ctrl+Enter in its search), or right-click its dock icon, to open it beside the current one. They share the screen until you bring in another app; nothing is saved as a group. Settings > Stage Manager can do this for every app you open.
  Groups: drop one picture on another to keep up to 4 apps together, or drag a picture towards the middle to add it to the apps in front. Right-click to split.
  Named sets: "Save the apps in front as a named set" in Settings > Stage Manager gives several apps a name, such as "Mail". Their windows then come to the front together, in place of the others on that screen, with a key, from Launchpad or from that page. Other screens stay as they are, and apps that aren't open are not started.
  Keep a window in every stage: right-click its app in the dock or in the top bar, for example for a call or notes. It stays while the stages change, without being on top of everything. If it stands at the left or right edge, maximized windows end beside it. Pier forgets this when it quits.
  Keyboard: hold the keys for "Switch apps in Stage Manager" (suggested: Ctrl+Alt+Space), move with the arrow keys and let go. While Stage Manager is off, the same keys open the window switcher. "Minimize the active window" (Ctrl+Alt+M) always gives the clean flight to the strip. Settings > Shortcuts sets both with one click. The button of some apps, such as Windows Terminal, tells Pier nothing beforehand, so there the picture can pause for a moment.
- Launchpad search covers apps, open windows, Windows settings, Pier commands and file names in your own folders, and does sums and unit conversions (`15% of 240`, `5 km to miles`). File names are read when you first pause while typing, kept in memory only and dropped when Launchpad closes. Ctrl+Enter shows a file in its folder. Turn file search off in Settings > Launchpad.
- Launchpad also searches inside files (Settings > Launchpad). It asks the index that Windows Search keeps on this PC, so it finds only what Windows has indexed, and nothing if Windows Search is off. Pier builds no index of its own.
- Launchpad learns: apps, commands and settings pages that you open from it often move up. The counts are in `%LOCALAPPDATA%\Pier\uses.json`, never what you typed or which files you opened. Turn it off or clear it in Settings > Launchpad.
- Suggested apps (Settings > Launchpad, off at first): a line above your apps with up to five that you usually use at this time or after the app in front. It is worked out from Screen time, which must be on for at least three days; nothing more is recorded.
- Short names: right-click a search result to choose a few letters that always put it first.
- Launchpad also takes typed commands: `timer 25`, `awake 60`, `stopwatch`, `dark`, `light`, `mute`, `volume 40`, `brightness 60`, `remind 14:30 Call the dentist`, `remind in 20 min Tea`, `break`, `extend`, `duplicate`, `main only`, `second only`, `bedtime`, `limit chrome 45`, `limit chrome off`. Press Enter to run them.
- "Show all windows" opens Windows' own overview. Newer builds of Windows 11 no longer offer it to other apps; there it opens Pier's window switcher.
- With several screens, "Switch windows on this screen" and "Show desktop on this screen" (Settings > Shortcuts, hot corners, Launchpad) leave the other screens alone. The key for switching lists the windows of the screen you are working on; the desktop is shown on the screen with the pointer. Use it again to bring those windows back. With Stage Manager on, they go to the strip, as with a click on the desktop.
- Window placing: shortcut keys for halves, thirds and quarters (Settings > Shortcuts, "Use the suggested keys"); the same half again gives two thirds, then one third. Settings > Windows can let Pier, instead of Windows, place windows dragged to a screen edge. Windows' own edge snapping is then off until Pier quits. Windows of programs running as administrator can't be moved.
- Window layouts (Settings > Windows, the quick settings, or a right-click on an empty part of the dock): save the windows that are open now, and later open those apps with each window in its place. Other windows are minimized, not closed. Each layout can have a shortcut key, and Launchpad finds it by name. Pier remembers apps and places, not documents, tabs or folders. If a screen is missing, its windows go to the main one. With Stage Manager on, the layout's first 4 apps become a group.
- After a restart of Pier or the PC, the first window of each app goes back to the screen and place where the app was last (Settings > Windows). Pier then leaves that app alone, and it never moves windows that were open before it started. Places are kept for each set of screens, in `%LOCALAPPDATA%\Pier\places.json`: only apps and places, never titles or documents. Turning it off deletes the file.
- After you connect or remove a screen, and after sleep, open windows can go back to where they were with the same screens (Settings > Windows, off at first). Windows has the first turn, and Pier moves only those it put somewhere else. With this off and suggestions on, the island asks first. Pier remembers this in memory only and starts no apps.
- While Pier hides the Windows taskbar, dock icons show the progress and small badges that programs give the taskbar, such as a download or unread messages (Settings > Dock). Red means an error, yellow paused. Programs that were open before Pier may show them only after their next start, and a badge set before Pier started appears when the program sends it again.
- App keys: Settings > Shortcuts > Apps gives any app its own key. It opens the app or brings it forward; again goes to its next window, or minimizes the only one.
- Profiles (Settings > Profiles): `%LOCALAPPDATA%\Pier\profiles\NAME.json`. They can switch by themselves with the number of screens.
- Scenes (Settings > Scenes): one name for several things at once, such as "Work" or "Film": a window layout, the sound output, the power mode, the light or dark theme and the focus timer. Start it with a key, from Launchpad, or by itself when another screen is connected or only one is left. What you leave at "Don't change" stays as it is. A layout also starts its apps and minimizes the others. A power mode chosen this way holds until the charger is connected or removed.
- The sound menu has a volume for each app that is using sound. So does the dock: hold Ctrl and turn the wheel over an app's icon, or right-click it to mute the app. An app can be changed only once it has played something.
- Next sound output: a key in Settings > Shortcuts goes from one output to the next, for example from headphones to speakers. Settings > General > Sound outputs chooses which ones take part.
- The network menu turns Wi-Fi on and off, shows the current network and connects to saved ones. Windows treats a list of nearby networks as reading this PC's location, so Pier never asks for it; "Other networks" opens Windows' own list.
- Click a day in the calendar to add a note; with a time, Pier reminds you, also later if the PC was off or asleep. Notes are in `%LOCALAPPDATA%\Pier\notes.json`, apart from the settings, so an exported profile never contains them.
- Week numbers in the calendar: Settings > Top bar, off at first. They follow ISO 8601, as in most of Europe: week 1 is the one with the first Thursday of the year.
- World clocks: add up to six time zones in Settings > Top bar. They stand under the calendar.
- The island (Settings > Top bar, off at first) is a black pill at the top centre of the screen you are using. It shows music, the focus timer, volume, brightness, the charger, Bluetooth devices, disks, reminders, and apps that start using the microphone or camera. Point at it or click it to open it (it closes when the pointer leaves), scroll for the volume (over the clipboard cards, scrolling moves the cards), middle-click to play or pause.
- Notifications of all apps in the island (Settings > Top bar, off at first). A new one shows the app, its title and its text; click it to go to the app. Those you haven't looked at are counted beside a bell and listed when you open the island. An entry goes when you have looked at the list, open the app, or dismiss it in Windows.
  Everything stays on this PC: Pier keeps the texts in memory only until you have seen them, never saves them and can't send them, because it has no network code. Windows keeps its own list as before.
  Meanwhile Windows' own pop-ups stay away. For that Pier turns off "Show notification banners" for each app in Windows and puts your choices back when you turn this off, quit Pier, or it crashes. The very first notification of a newly installed app can still appear in Windows as well. Buttons such as Reply or Answer exist only in Windows' pop-up and notification centre, so turn off an app in the list there if you need them, for example for calls; the Windows alarm clock keeps its pop-up from the start.
  While Do Not Disturb is on, the island shows a moon and counts what arrives silently. Nothing appears over a full-screen app; it waits in the island. Your own choices for an app in Windows count here too: with its banners turned off there, it is only counted.
- The island also shows browser downloads in your Downloads folder (size so far; browsers don't tell the full size there), a stopwatch with laps, notes with a time 30 minutes ahead, a full battery, and Wi-Fi or a VPN coming and going. Small symbols lead from one to the other. Swipe sideways on it, or drag it, for the next or previous song. Each part has a switch in Settings > Top bar.
  With several screens the island comes to the one you are using, unless a full-screen app fills it. "With several screens, follow the one in use" in Settings > Top bar keeps it on the main screen instead.
  What the island shows isn't repeated in the top bar, on any screen. Music that has been paused for a minute shrinks to its small picture in the island. The top bar shows music and the focus timer only while the island is off or can't show them.
- Messages from your own programs in the island (Settings > Top bar, off at first): a script writes a small file into `%LOCALAPPDATA%\Pier\island`, writes it again when something changes and deletes it when it is over. Pier only shows the text; it never runs anything from there.

      {"text": "Building the installer", "progress": 40}
      {"text": "The build failed", "state": "wait", "app": "WindowsTerminal.exe"}

  The file name is up to you (`build.json`), one file for each message, at most 4 KB. `progress` goes from 0 to 100. `state` is `busy` (as without it), `wait` (you are needed) or `done`. A click brings the newest window of `app` forward, and the message goes once you are there. Without `app`, one that is `done` is shown only for a moment. Files older than two hours are deleted.

  Claude Code can tell when it is at work, needs you or is done. Add this to `hooks` in `%USERPROFILE%\.claude\settings.json`, with `Code.exe` as the app if you use it in VS Code:

      "UserPromptSubmit": [{"hooks": [{"type": "command", "shell": "powershell", "async": true, "command": "Set-Content $env:LOCALAPPDATA\\Pier\\island\\claude.json '{\"text\":\"Claude is working\"}'"}]}],
      "Notification": [{"matcher": "permission_prompt", "hooks": [{"type": "command", "shell": "powershell", "async": true, "command": "Set-Content $env:LOCALAPPDATA\\Pier\\island\\claude.json '{\"text\":\"Claude needs you\",\"state\":\"wait\",\"app\":\"WindowsTerminal.exe\"}'"}]}],
      "Stop": [{"hooks": [{"type": "command", "shell": "powershell", "async": true, "command": "Set-Content $env:LOCALAPPDATA\\Pier\\island\\claude.json '{\"text\":\"Claude is done\",\"state\":\"done\",\"app\":\"WindowsTerminal.exe\"}'"}]}],
      "SessionEnd": [{"hooks": [{"type": "command", "shell": "powershell", "command": "Remove-Item $env:LOCALAPPDATA\\Pier\\island\\claude.json -ErrorAction Ignore"}]}]
- File shelf: drop files on the island or the top bar and drag them out again later. Only their locations are kept, in `%LOCALAPPDATA%\Pier\shelf.json`; your files stay where they are, and dragging one out copies it.
- Suggestions (Settings > Top bar, off at first): the island asks whether to pause the music when an app starts using the microphone, to keep the PC awake when the microphone has been in use for long, or to continue the music after the sound output changed (for example when you connect headphones), offers a finished download to be shown or put on the shelf, and offers to put your windows back after a screen was connected or after sleep. Each has its own switch.
  They follow these fixed rules and learn nothing. Each one says why it appeared and goes by itself after a few seconds. At most five come in a day (downloads don't count), and none in full screen, Do Not Disturb, focus or bedtime mode. "Never again", or "Not now" three times in a row, turns that one off. Pier keeps only how often in a row you said "Not now", and deletes that when you turn suggestions off. Without the island they are an ordinary pop-up, where a click means yes.
- What fits the app in front (Settings > Top bar, off at first): copy something and go to an app for writing, and the island offers to paste it. Open a music player and it offers to play. It also opens a copied link, puts copied files or a picture on the shelf, and in a video player darkens the rest (Windows 11, until you close the player) or keeps the PC awake for two hours. Each has its own switch.
  The offer is large for five seconds, then only a small symbol is left; point at it to open it again. Copied files, links copied in a browser, and anything you could paste into a browser show only the symbol. You can also drag the text out of the island. With the clipboard history on, what you copied before is there too, as cards.
  "Paste" presses Ctrl+V for you, in the app you are using. These are the only keys Pier ever sends, and only when you click. It can't do that in a program that runs as administrator, and never offers it in a terminal. "Not in this app" ends it for one app.
  For this Pier remembers only the last thing you copied, in memory, and offers it for ten minutes; the clipboard history below has its own switch. Whatever a password manager marks as secret is never offered. A copied picture becomes a file only when you put it on the shelf: in `%LOCALAPPDATA%\Pier\shelf`, and it is deleted when you take it off the shelf.
- Clipboard history (Settings > Clipboard, off at first): the last texts, links, files and pictures you copied. Open it with a shortcut key that you choose there, a hot corner, Launchpad or a dock icon (right-click the dock > Add). It shows the newest 60; type to search all of them. Enter or a click copies the entry again, and Ctrl+V pastes it as usual. Pin what you use often; pinned entries stay until you delete them.
  Names: press F2 in the list, or right-click an entry, to give it a short name. Type that name in the list or in Launchpad to find it. A named entry is also pinned.
  In the island (on by default once the history and the island are on; three switches in Settings > Clipboard): a copy shows for a moment what it is, and for ten minutes a small sign is left. Point at the island for the recent copies as cards: texts, links, pictures, files, and colours such as `#4C9BFF` as the colour itself. Scroll through them with the wheel; click one to copy it again, or drag it into a window (not pictures). Under the pointer a card has "Paste" (in apps for writing, or for pictures; it presses Ctrl+V for you), a pin and delete; a right-click has the rest. The outlined card is the one Ctrl+V would paste.
  The shortcut key then opens the cards as well, and your text cursor stays where it is: choose with the left and right arrow keys, copy with Enter, close with Esc. Press the shortcut again, or the down arrow, for the whole list. While the cards are open, those five keys don't reach your app; left alone, the cards close after eight seconds. If you share your screen, turn off "Show the copied text itself": the moment after a copy then tells only what kind of thing it was. The cards still show the text when you open them.
  Everything stays on this PC, in memory only, and is gone when Pier closes. With "Keep it after a restart" the list is also in `%LOCALAPPDATA%\Pier\clips.dat`, encrypted for your Windows account; pictures are saved there only if they are pinned. Turning the history off deletes the list and the file.
  Pier skips whatever a program marks as secret, as most password managers do, and everything from the best-known password managers. A password copied from an ordinary window or web page looks like any other text, so it is kept: delete it from the list, or leave that app out in Settings. Of files only the location is kept. Texts over 500,000 characters and pictures over 12 MB are skipped, and together the entries take at most about 24 MB.
  These choices are the same in every profile. "Reset everything", or loading a settings file in which the history is off, turns it off and so deletes the list.
  Windows' own history (Win+V) is separate and not changed. If you let Windows share the clipboard between your devices, that is Windows' doing; Pier marks what it puts on the clipboard as not to be sent.
- Light and dark at set times (Settings > Look, off at first): changes the Windows theme twice a day. A theme you choose yourself stays until the next change. During bedtime mode Windows stays dark. Your own theme comes back when you turn this off or quit Pier; after a forced kill, run `Pier.exe --restore`.
- Warmer colours in the evening (Settings > Look, off at first): all screens lose some blue between two times you choose, coming and going over half an hour. It works together with the black and white of bedtime mode. It can't be used together with the colour filter of Windows' Magnifier, and it ends when Pier quits.
- Screen time (Settings > Screen time, off at first): when each app was in use, how often it was opened and how often the PC was unlocked, for 90 days, in `%LOCALAPPDATA%\Pier\usage`. Never window titles or websites. The timeline shows one line per app; click it to see two hours from close up. Counting stops when the PC is locked, asleep or unused for 5 minutes, but goes on during music, video and full-screen apps. You can save the history as a table or delete it.
- Wellbeing (Settings > Wellbeing): daily limits per app and for all apps together, apps that pause while you focus (with the timer or at set times), 10 seconds to think before an app opens, breaks for the eyes and for moving, and a bedtime mode with the dark Windows theme and a black and white screen. Apps are only minimized, never closed. The rules are in `%LOCALAPPDATA%\Pier\wellbeing.json`, apart from the settings, so another profile doesn't change them. File Explorer, Windows' settings and Task Manager are never held back, and programs running as administrator can't be. If the Windows theme isn't back after a forced kill, run `Pier.exe --restore`.
- The stopwatch in the top bar is a focus timer. It can darken everything but the window in use (Windows 11). Quitting Pier ends it.
- Darkening also works without the timer (Settings > Windows, off at first; Windows 11): everything but the window in use, on all screens or only on the one in use, as dark as you like. A screen filled by a full-screen app stays bright. "Darken what I'm not using" in Settings > Shortcuts turns it on and off with a key.
- Click the battery for the time left, the power in use and a graph of the last hours. The graph is kept in memory only.
- Click the CPU and memory meters for their recent history and the apps using the most. Apps are looked at only while that menu is open. Turn the meters off in Settings > Top bar.
- To do without Launchpad, turn it off in Settings > Launchpad; this works at once, while Pier is running. Its dock icon, top bar button and menu entry go, and come back when you turn it on.
- Launchpad pages turn with a finger, a sideways touchpad swipe, or by dragging empty space with the mouse.
- Glass blur needs Windows 11 and is drawn by Windows itself; Pier never sees the pixels behind it.
- Languages: `lang\CODE.json` beside Pier.exe, or in `%LOCALAPPDATA%\Pier\lang`. English text is the key. The included translations have not been checked by native speakers.
- Power mode changes when the charger is plugged in or out only if you choose modes in Settings > General.
- Folders in the dock open as a grid, fan or list (right-click the folder). `Add > Downloads, fanned out` gives a stack of the newest downloads with their own pictures; drag one into another app to copy it, or right-click it to find it in Explorer. `Add > Command or link` puts any command or web link in the dock; links open in your own browser.
- The orange symbols in the top bar show which app is using the microphone, camera or location. They come from the list behind Windows' own privacy page.
- Choosing the sound output uses an undocumented Windows interface (the one its own sound page uses). If a future Windows removes it, only that choice stops working.

## Build

    dotnet publish Pier -c Release -r win-x64 --no-self-contained -o ..\Pier-app

`Pier.PrivacyCheck` runs on every build and fails it if the app uses networking, input hooks or location APIs, anything of the clipboard except the few functions that the clipboard history needs,
or anything of Windows' notifications except the few types that read them for the island, contains a web address, opens a database connection other than the one to Windows' own search index on this PC,
or calls a Windows function that isn't on its list.

## Installer

    powershell -ExecutionPolicy Bypass -File make-setup.ps1

builds both installers and their checksums into `..\release`, with the compiler that is part of Windows. They install for the current user only, in `%LOCALAPPDATA%\Programs\Pier`, without administrator rights, and remove only files they wrote. `/quiet`, `/dir=FOLDER`, `/noshortcut`, `/uninstall` and `/removesettings` work from a command line. With `/quiet` a running Pier is closed for the update and not started again.
To sign it, add `-Thumbprint ID` (a code-signing certificate you bought, in your own certificate store) and `-TimestampServer ADDRESS` (from the certificate's provider).

## Development options

`--data DIR` separate settings, `--snapshot DIR` pictures of Pier's own windows, `--bench FILE` startup and animation cost, `--render gpu` or `--render software` how every window is drawn. `--quit` closes the running Pier.

## License

MIT, see `LICENSE`. The standalone installer also contains Microsoft's .NET runtime; its licence files are installed with it.
