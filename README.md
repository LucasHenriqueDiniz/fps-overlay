# FPS Overlay

Shows how many frames per second a game is running at, in the corner of the screen. For Windows, in a 26 KB program with no installer, no account and no telemetry.

Frames are measured through [Intel PresentMon](https://github.com/GameTechDev/PresentMon)
over ETW — nothing is injected into the game — and painted onto a layered window
with real per-pixel alpha.

```
FpsOverlay.exe    26 KB
PresentMon.exe   934 KB   (Intel, digitally signed)
memory           ~45 MB
```

## Usage

There is no download yet: [build it](#building) once, which takes a command and nothing to install. Then open:

```
Fps.bat
```

A tray icon appears. **Right-click** opens the settings menu, **left-click**
toggles the overlay.

### Global hotkeys

| Key | Action |
|---|---|
| `Ctrl`+`Alt`+`F` | show / hide |
| `Ctrl`+`Alt`+`P` | cycle through the four corners |
| `Ctrl`+`Alt`+`Q` | quit |

## Settings

Everything lives in the tray menu:

- **Position** — the four corners, plus margin from the screen edge (0 / 6 / 16 / 32 px)
- **Font size** — 12 to 48 px
- **Appearance** — background opacity (none through solid), text outline,
  colour by performance (green ≥60, amber ≥30, red below)
- **Display** — `FPS` label, 1% low, frame time in ms, game name.
  All off by default, which leaves just the number.
- **Start with Windows**

Settings are stored in `%APPDATA%\FpsOverlay\settings.ini` and can be edited by hand.

## Behaviour

**The overlay only appears while the measured game has focus.** Alt-tab away and it
disappears. This is deliberate and not configurable — an FPS counter floating over
your browser is noise.

**The window is completely inert.** `WS_EX_TRANSPARENT` plus `WM_NCHITTEST` returning
`HTTRANSPARENT` mean the mouse passes straight through: no hover, no clicks, no
cursor change, and it never steals focus or shows up in Alt-Tab.

**Game detection needs no configuration.** The overlay listens to every process
presenting frames and picks whichever renders the most — that is the game, by
definition. The Windows compositor and shell processes are excluded.

## Start with Windows

Enabling this registers a scheduled task (`FPS Overlay`) with
`RunLevel=HighestAvailable`, triggered at logon. A plain `Run` registry entry would
not work here: the overlay needs elevation, so it would either fail silently or
throw a UAC prompt at every logon. The scheduled task starts it elevated and quietly.

Side benefit: once the task exists you can start the overlay without a UAC prompt at
any time with

```
schtasks /run /tn "FPS Overlay"
```

## Building

```powershell
.\build.ps1
```

Uses the `csc.exe` that ships with Windows (.NET Framework 4.x). Output goes to `bin\`.

## Limitations

**Borderless or windowed mode only.** An overlay that does not inject a DLL cannot
draw over exclusive fullscreen. If the counter vanishes, switch the game's video
option to Borderless / Windowed.

**Requires elevation.** Measuring another process's frames uses ETW, which needs
administrator rights. Every tool in this category has the same requirement.

## Credits

Measurement by [Intel PresentMon](https://github.com/GameTechDev/PresentMon) (MIT).

## License

[MIT](LICENSE)
