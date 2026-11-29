# Lumen for Playnite

**Turn your Windows PC into a game console.** Lumen is a controller-first fullscreen theme plus a companion add-on for
[Playnite](https://playnite.link). It starts with a boot screen, opens a 3D main menu and puts every game – PC, emulated,
recompiled – on console shelves with 3D game cases and cartridges.

> Lumen ships **no games, ROMs, BIOS files, keys or third-party 3D models**. It only shows and starts what you already own.

## Features
- **Boot screen and 3D main menu** with four worlds: **PC · Emulation · Recompilation · Apps** (hide the ones you don't need).
- **3D console selection** and **shelves** with a game case or cartridge per console; drop in free 3D models for even nicer consoles and cases ([docs/MODELS.md](docs/MODELS.md)).
- **First-boot setup**: folder, controller, sound, worlds, launchers, apps, emulators, optional keys, save backups, 3D models – every step skippable, everything changeable later.
- **Emulation without fiddling**: on request Lumen downloads emulators from their official sources and sets them up for the controller; emulators, profiles and scanners for 47 systems are set up in Playnite; new game files show up on their own ([docs/EMULATORS.md](docs/EMULATORS.md)).
- **Recompilation world** for native PC ports of console games managed by Quiver, RecompLauncher or Longshot (read only).
- **Apps world**: web apps fullscreen in Edge (YouTube TV interface, Twitch, Discord, …) and PC launchers, all usable with the pad.
- **Quick menu** – hold *View + Menu* anywhere, even in a game: volume, brightness, performance, close game, back to Lumen.
- **Save backups** after each game (emulator saves; PC games via the free tool Ludusavi), with versions.
- Achievements, play time, "Continue" for your last game, shelf music per console, screensaver, Discord status, stats.
- **Controller, mouse and keyboard**. English and German UI.

## Install
Download the latest release zip from the **Releases** page and follow [docs/SETUP.md](docs/SETUP.md). Short version:
1. Install Playnite 10.
2. Double-click `Lumen-<version>.pext` and `Lumen-<version>.pthm` – Playnite installs both.
3. Pick **Lumen** as the fullscreen theme and start fullscreen mode – the setup guides you through the rest.

## Requirements
- Windows 10 or 11, Playnite 10 (fullscreen mode).
- An Xbox-compatible controller is recommended (PlayStation pads via Steam Input or DS4Windows); mouse and keyboard work too.
- A GPU that handles WPF 3D (any current integrated GPU does).

## Documentation
| | |
|---|---|
| [SETUP](docs/SETUP.md) | install, first-boot setup, folders |
| [EMULATORS](docs/EMULATORS.md) | supported systems, where each emulator goes, official download pages |
| [MODELS](docs/MODELS.md) | free 3D models for consoles and cases, licenses, file names |
| [TROUBLESHOOTING](docs/TROUBLESHOOTING.md) | common problems and the log file |
| [BUILDING](docs/BUILDING.md) | build the add-on and theme from source |
| [CREDITS](CREDITS.md) | fonts, Playnite, tools |

## License
[MIT](LICENSE). Lumen is a fan project and not affiliated with Playnite, Microsoft, Sony, Nintendo, Sega or any other company;
all trademarks belong to their owners.
