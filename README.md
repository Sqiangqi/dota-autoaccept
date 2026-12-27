# Dota Auto Accept

A small Windows tray app. When Dota 2 finds a match, it brings Dota to the front and presses **Enter** to accept it, so you can step away while you queue.

It watches Dota's own console log, so it needs no calibration and works with any monitor setup, resolution or window mode.

If you have Dota Plus, it can also skip matches whose Skill Balance is "Perfect": see [Skip Perfect](#skip-perfect).

<img src="assets/screenshot.png" width="426" alt="Dota Auto Accept window">

**Author:** 小象最牛逼

## Setup

1. **Turn on Dota's log.** In Steam: right-click **Dota 2 → Properties → Launch options** and add:
   ```
   -condebug
   ```
   Restart Dota afterwards.
2. **Get the app.** Download `DotaAutoAccept.exe` from the [Releases](../../releases) page, or build it yourself (see below).
3. **Run it.** The green bar shows **AUTO ACCEPT ON** and what Dota is doing. Queue up as usual.

When a match pops, the bar glows green while the app brings Dota forward and accepts it. If you're away from the screen it also shows a tray notification.

## Using it

| Control | What it does |
|---|---|
| **Green bar / switch** | Click it to turn auto-accept on or off (remembered between runs) |
| *Skip Perfect* | Queues again instead of accepting when Skill Balance is "Perfect". Off at first |
| *Start with Windows (in the tray)* | Starts the app hidden in the tray when you log in |
| Closing the window | Hides it to the tray. Right-click the tray icon → **Quit** to exit |
| Tray icon | Left-click to open; right-click for Open / Turn on/off / Skip Perfect on/off / Open match logs (test versions) / Quit |

The bar shows one status, with what the app is doing in brackets:

| Status | Meaning |
|---|---|
| Started (waiting for Dota 2) | Dota isn't running |
| Queuing (watching Dota's log) | Dota is running; waiting for a match |
| Match found (accepting…) | Pressing Enter in Dota; the bar glows |
| Match found (checking Skill Balance…) | Skip Perfect is on: reading the popup first |
| Skipping (Skill Balance: Perfect (5) found) | Clicking Queue Again, then back to Queuing |
| Accepted (pressed Enter) | The accept went through |
| In game (paused until it ends) | Nothing to do until the game is over |
| Game ended (ready for the next queue) | Back to waiting |

The bottom-right shows whether Dota's log is being read. If it turns orange:
- *"Add -condebug to Dota's launch options"*: Dota isn't writing its log. Add it and restart Dota.
- *"Dota 2 not found"*: Dota isn't installed in a Steam library the app can find.

**Updates:** the version tag next to the title shows your version, with a ✓ when it's up to date. When a newer version is out, the tag turns gold and says *"Update to v…"*. Click it and the app updates itself and restarts. It never updates without asking.

## Skip Perfect

With Dota Plus, the match popup shows a **Skill Balance** row. When this box is ticked, the app reads that row before accepting:

| Skill Balance | What the app does |
|---|---|
| Perfect | Clicks **Queue Again** (no penalty) and waits for the next match |
| Anything else | Accepts |
| Not shown (no Dota Plus), or it can't be read after 3 s | Accepts |

- Only the Skill Balance row counts, not the "Predicted match quality" above it.
- It finds the row at any resolution and screen shape. Dota must be in **English**, and in **borderless or windowed** mode: exclusive fullscreen can block screen reading, and then every match is accepted.
- The last popup it checked and accepted is saved as `%APPDATA%\DotaAutoAccept\last-popup.png`. If it got one wrong, that picture shows what it saw. It stays on your computer.
- When the box is not ticked, the app never looks at the screen.

## Match logs (test versions only)

Versions with a letter, such as 1.2a.1, record each match whose Skill Balance is read as Perfect, so a glitch can be traced. Other matches leave no file. Right-click the tray icon → **Open match logs** to see them.

- Each of these matches gets a text file with Dota's log lines from just before the popup until about 30 s after the outcome, and what the app saw and did. The times are when the app read each line, up to 5 s after Dota wrote it.
- Next to it are pictures of the popup and of the screen after clicking Queue Again.
- Dota's log can contain **player names and chat**. IP addresses are hidden. Look through a file before you share it.
- Everything stays on your PC, in `%APPDATA%\DotaAutoAccept\matches`. Only the newest 30 matches are kept.

## How it works

Dota writes its console to `…\steamapps\common\dota 2 beta\game\dota\console.log` when started with `-condebug`. The app finds that file through Steam and checks it for new lines every 5 s, or every second while a match waits to be accepted. While Dota is closed it leaves the log alone and only looks every 10 s whether Dota has started.

| Log line | Meaning | What the app does |
|---|---|---|
| `Recv msg 7170 (k_EMsgGCReadyUpStatus)` | The accept window is open | Brings Dota forward and presses Enter |
| `Send msg 7070 (k_EMsgGCReadyUp)` | You accepted | Stops pressing; logs the accept |
| `CGCSOCache(Un)SubscribedJob(owner=<Lobby:…>)` | New lobby, or one was cancelled | Resets for the next match |
| `LOBBY STATE RUN` | The game is starting | Logs it |

If the accept doesn't go through after a few tries, it asks you to click Accept yourself.

> **Note:** Valve can rename these log messages in a Dota update. If accepting stops working after a patch, open `console.log`, queue for a match and check which lines appear when the popup shows.

## Building from source

No Visual Studio or SDK is needed. It uses the C# compiler that ships with Windows (.NET Framework 4).

```powershell
.\build.ps1
```

This writes `bin\DotaAutoAccept.exe`. If `assets\app.ico` is missing, the build draws it first with `tools\make-icon.ps1`.

## Testing without Dota

Two switches let you point the app at a fake log and a stand-in window:

```powershell
.\bin\DotaAutoAccept.exe --log C:\temp\fake.log --target notepad
```

Open Notepad, then append the lines from the table above to `fake.log`. When the "ready up" line appears, the app brings Notepad forward and presses Enter.

| Switch | Meaning |
|---|---|
| `--log <file>` | Read this file instead of Dota's `console.log` |
| `--target <process>` | Bring this process forward instead of `dota2` |
| `--tray` | Start hidden in the tray (used by *Start with Windows*) |

## Files

| Path | Contents |
|---|---|
| `src/DotaAutoAccept.cs` | The app: log reader, window focus + key press and click, the window, tray icon |
| `src/PopupReader.cs` | Skip Perfect: reads the Skill Balance row and finds Queue Again |
| `src/MatchLog.cs` | Match logs in test versions |
| `build.ps1` | Build script |
| `tools/make-icon.ps1` | Draws the app icon: the Dota 2 logo with a green check-mark badge |
| `assets/` | `app.ico`, the cut-out Dota 2 logo it's drawn from, the README screenshot, and the two pieces of the popup that Skip Perfect looks for |

Settings are stored in `%APPDATA%\DotaAutoAccept\settings.ini`. *Start with Windows* uses the `HKCU\…\CurrentVersion\Run` registry key. The app keeps no other data, apart from `last-popup.png` when Skip Perfect is on and the match logs in test versions.

## Credits

- **小象最牛逼**: author.
- **Xiang**: contributor, and the source of the idea. Xiang's earlier tool, **dota2helper**, inspired this app.

## Disclaimer

A personal hobby project, not affiliated with or endorsed by Valve. The Dota 2 logo in the icon is a trademark of Valve Corporation. It reads a log file Dota writes on purpose and presses one key; with Skip Perfect on, it also looks at the match popup and clicks one button. It doesn't touch game memory or Dota's network traffic. Use it at your own discretion.
