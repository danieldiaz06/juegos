<p align="center"><img src="assets/icono.png" width="112" alt="Juegos icon"></p>

<h1 align="center">Juegos</h1>

<p align="center">Every game on the PC in one library: Epic, Steam, GOG, standalone games and PS4.</p>

<p align="center"><a href="README.md">Leer en español</a></p>

![Juegos](docs/screenshots/games.png)

*Juegos* is Spanish for games.

## Features

- Finds games from **Epic**, **Steam**, **GOG**, standalone installs (detected by game-engine files
  and `Games` folders), launchers like Minecraft, Roblox or VALORANT, and **PS4** dumps (run with shadPS4).
- **Cover art** from the launchers' own cache, or looked up by name on the Steam store and the
  Microsoft Store. You can turn lookups off: then nothing leaves the PC.
- Recent, favorites, per-platform views, search as you type, sort by last played, name or time.
- **Play time** tracked while the app is open.
- **Console mode**: full screen, for a controller (Xbox or PlayStation), keyboard or mouse. F11 switches
  between console and desktop. When a game closes, the app comes back to the front.
- **Performance panel** in console mode with temperatures and usage, if my
  [Monitor](https://github.com/danieldiaz06/monitor) app is installed. It also controls Monitor's in-game overlay.

![Console mode](docs/screenshots/console.png)

## Install

**[Download JuegosSetup.exe](https://github.com/danieldiaz06/juegos/releases/latest/download/JuegosSetup.exe)** and open it (no admin rights). It is not signed, so Windows may warn you: *More info → Run anyway*. It installs to `%LOCALAPPDATA%\Programs\Juegos`.
`Juegos.exe` also runs on its own. Uninstall from *Settings → Apps*.

## Build

```powershell
.\build.ps1
```

Windows 10/11 only (.NET Framework 4.8 ships with it). The first run downloads the official C#
compiler (Roslyn) from NuGet into `.tools\`. Output: `dist\Juegos.exe` and `dist\JuegosSetup.exe`.

Part of my app family (Calendario, Recordatorios, Notas, Dock, Reloj, Juegos):
each one is independent, all share the same style and icons. Full documentation (in Spanish):
[README.md](README.md).

## License

[MIT](LICENSE)
