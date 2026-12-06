# Dota Auto Accept

A small Windows tray app. When Dota 2 finds a match, it brings Dota to the front and presses **Enter** to accept it, so you can step away while you queue.

It doesn't read the screen. It watches Dota's own console log, so it needs no calibration and works with any monitor setup, resolution or window mode.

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

When a match pops, the bar glows green while the app brings Dota forward and presses Enter. If you're away from the screen it also shows a tray notification.

## Using it

| Control | What it does |
|---|---|
| **Green bar / switch** | Click it to turn auto-accept on or off (remembered between runs) |
| *Start with Windows (in the tray)* | Starts the app hidden in the tray when you log in |
| Closing the window | Hides it to the tray. Right-click the tray icon → **Quit** to exit |
| Tray icon | Left-click to open; right-click for Open / Turn on/off / Quit |

The bar shows one status, with what the app is doing in brackets:

| Status | Meaning |
|---|---|
| Started (waiting for Dota 2) | Dota isn't running |
| Queuing (watching Dota's log) | Dota is running; waiting for a match |
| Match found (accepting…) | Pressing Enter in Dota; the bar glows |
| Accepted (pressed Enter) | The accept went through |
| In game (paused until it ends) | Nothing to do until the game is over |
| Game ended (ready for the next queue) | Back to waiting |

The bottom-right shows whether Dota's log is being read. If it turns orange:
- *"Add -condebug to Dota's launch options"*: Dota isn't writing its log. Add it and restart Dota.
- *"Dota 2 not found"*: Dota isn't installed in a Steam library the app can find.

## How it works

Dota writes its console to `…\steamapps\common\dota 2 beta\game\dota\console.log` when started with `-condebug`. The app finds that file through Steam's registry key and `libraryfolders.vdf`, then reads new lines every 200 ms.

| Log line | Meaning | What the app does |
|---|---|---|
| `Recv msg 7170 (k_EMsgGCReadyUpStatus)` | The accept window is open | Waits 0.35 s, brings Dota forward, presses Enter |
| `Send msg 7070 (k_EMsgGCReadyUp)` | You accepted | Stops pressing; logs the accept |
| `CGCSOCache(Un)SubscribedJob(owner=<Lobby:…>)` | New lobby, or one was cancelled | Resets for the next match |
| `LOBBY STATE RUN` | The game is starting | Logs it |

If no accept shows up in the log, it tries again every 1.5 s, up to 6 times, then asks you to click Accept yourself.

Windows usually stops background apps from taking focus. The app gets round this the standard way (a synthetic Alt tap plus `AttachThreadInput`). If Windows still refuses, it flashes Dota's taskbar button instead.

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
| `src/DotaAutoAccept.cs` | The whole app: log reader, window focus + key press, the window, tray icon |
| `build.ps1` | Build script |
| `tools/make-icon.ps1` | Draws the app icon: the Dota 2 logo with a green check-mark badge |
| `assets/` | `app.ico`, the cut-out Dota 2 logo it's drawn from, and the README screenshot |

Settings are stored in `%APPDATA%\DotaAutoAccept\settings.ini`. *Start with Windows* uses the `HKCU\…\CurrentVersion\Run` registry key. The app keeps no other data.

## Credits

- **小象最牛逼**: author.
- **Xiang**: contributor, and the source of the idea. Xiang's earlier tool, **dota2helper**, inspired this app.

## Disclaimer

A personal hobby project, not affiliated with or endorsed by Valve. The Dota 2 logo in the icon is a trademark of Valve Corporation. It only reads a log file Dota writes on purpose and presses one key. It doesn't touch game memory or network traffic. Use it at your own discretion.
