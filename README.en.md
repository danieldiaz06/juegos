<p align="center"><img src="assets/icono.png" width="112" alt="Juegos icon"></p>

<h1 align="center">Juegos</h1>

<p align="center">Every game on the PC in one library: Epic, Steam, GOG, standalone games and PS4. For Windows, Linux and Android.</p>

<p align="center"><a href="README.md">Leer en español</a></p>

![Juegos](docs/screenshots/games.png)

*Juegos* is Spanish for games.

## Features (Windows)

- Finds games from **Epic**, **Steam**, **GOG**, standalone installs (detected by game-engine files
  and `Games` folders), launchers like Minecraft, Roblox or VALORANT, and **PS4** dumps (run with shadPS4).
- **Cover art** from the launchers' own cache, or looked up by name on the Steam store and the
  Microsoft Store. You can turn lookups off: then nothing leaves the PC.
- Recent, favorites, per-platform views, search as you type, sort by last played, name or time.
- **Play time** tracked while the app is open.
- **Console mode**: full screen, for a controller (Xbox or PlayStation), keyboard or mouse. F11 switches
  between console and desktop. When a game closes, the app comes back to the front.
- **Performance panel** in console mode with temperatures and usage, if my
  [Monitor](https://github.com/danieldiaz06/monitor) app is installed. It also controls Monitor's in-game overlay,
  which only shows over the game in front. Closing Juegos also closes the Monitor it opened.

![Console mode](docs/screenshots/console.png)

## Install on Windows

**[Download JuegosSetup.exe](https://github.com/danieldiaz06/juegos/releases/latest/download/JuegosSetup.exe)** and open it (no admin rights). It is not signed, so Windows may warn you: *More info → Run anyway*. It installs to `%LOCALAPPDATA%\Programs\Juegos`.
`Juegos.exe` also runs on its own. Uninstall from *Settings → Apps*.

It updates itself: a new version is installed when you quit the app, keeping your settings.

## Linux

![Juegos on Linux](docs/screenshots/linux.png)

**[Download Juegos-x86_64](https://github.com/danieldiaz06/juegos/releases/latest/download/Juegos-x86_64)** and install it with `chmod +x Juegos-x86_64 && ./Juegos-x86_64 instalar`; it
then shows up in the app menu. The library in console mode, full screen or windowed (F11), for a controller, keyboard or mouse.
It finds games from **Steam**, **Epic and GOG** installed with [Heroic](https://heroicgameslauncher.com), **Lutris** and the
Games category of the app menu. Covers, favorites, hidden games, play time and search. No PS4, manually added games, custom
covers or performance panel. Requires glibc 2.35 or later, and `curl` for covers and updates. Tested with made-up libraries on
a virtual display, not yet with a controller or real games.

## Android

![Juegos on Android](docs/screenshots/android.jpg)

**[Download Juegos.apk](https://github.com/danieldiaz06/juegos/releases/latest/download/Juegos.apk)** (Android 8 or later). Installed games, most recently opened first; **+** adds emulators or
other apps. Long-press for options. Works with a controller. The first update asks for permission; from Android 12 on, later
ones install themselves. It does not track play time.

## Build

```powershell
.\build.ps1
```

That builds the Windows version (.NET Framework 4.8 ships with Windows 10/11). The first run downloads the official C#
compiler (Roslyn) from NuGet into `.tools\`. Output: `dist\Juegos.exe` and `dist\JuegosSetup.exe`.
For the others: `cargo build --release` in `linux` and `gradle assembleRelease` in `android`.

Part of my app family (Calendario, Recordatorios, Notas, Dock, Reloj, Juegos):
each one is independent, all share the same style and icons. Full documentation (in Spanish):
[README.md](README.md).

## License

[MIT](LICENSE)
