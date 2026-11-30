# Changelog

## 1.2.0
- More stable: fixes for rare crashes and hangs (broken 3D models, cut emulator downloads, offline game drives, long trailer encodes at exit).
- Safer data: save backups never prune older versions after an incomplete backup, the keys file is kept when unreadable, library checks no longer mark a whole drive as "not installed".
- Smoother: screensaver and touch keyboard no longer stutter the interface.
- More translated: quick menu, list names and status texts follow the selected language.
- In-game menu: leaving Settings, Status or another screen opened from it goes straight back to the game (before, Playnite's "game is running" screen could appear).

## 1.1.0
- 12 UI languages: English, Deutsch, Español, Français, Português (Brasil), Italiano, Polski, Русский, Türkçe, 简体中文, 日本語, 한국어 (Settings → Language). Translations are plain json files in `plugin/` – corrections welcome.
- Settings → Interface: start in the main menu, your last world or your last console; 12/24-hour clock; reduced motion; hide consoles without games; cover size S/M/L. Screensaver style: artwork, clock or black.
- Stats → History: play time per console for the last 8 weeks or 6 months.
- Faster start: the main menu appears a few seconds after Playnite loads; cover/logo lookups run in the background.
- In-game menu opens without stutter (game pause and brightness work off the UI thread), ignores a double press, closes when the game exits.
- New logo and start animation; frame-rate overlay in Settings → Dev; the log file is capped at 2 MB.

## 1.0.0 – first public release
- Boot screen, 3D main menu with four worlds (PC · Emulation · Recompilation · Apps), 3D console selection, shelves with 3D cases and cartridges.
- First-boot setup (language, Lumen folder, input, sound, worlds, recompilation launchers, apps, emulators, optional keys, save backups, 3D models).
- One Lumen folder for everything (default `C:\Lumen`), changeable in Settings → Folders.
- Emulation setup for 47 systems with live import of new game files.
- Emulator auto-setup: a missing emulator is downloaded from its official source, checked, unpacked portable and set up for the controller (fullscreen, pad, BIOS and game folders) – one confirmation per download; old settings are backed up and can be restored. DuckStation and Ryujinx: official page only. Alternatively official download pages or `winget`. Never BIOS, firmware, keys or games.
- Recompilation world (Quiver, RecompLauncher, Longshot), Apps world (web apps in Edge, PC launchers).
- Quick menu, save backups with versions, achievements, play time, Continue, shelf music, screensaver, Discord status, stats.
- English and German UI; controller, mouse and keyboard.
