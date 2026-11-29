# Emulators

Lumen ships **no emulators, BIOS files or games**. Put each emulator into its own folder below `<Lumen folder>\Emulators\`
(default `C:\Lumen\Emulators\`), your own game files into `<Lumen folder>\Games\Emulation\<folder>\` – Lumen sets up
Playnite's emulators, profiles and scanners from `emulation.json` and imports new files automatically.
In the first-boot setup (and Settings → More → Emulators) Lumen can **download a missing emulator from its official source**,
check it (SHA256 when the project publishes one), unpack it portable into its folder and set it up for the controller
(fullscreen, Xbox-style pad, BIOS folder, game folders) – only after you confirmed that one download. Your old settings files are
backed up first (`*.lumen-backup`, "Undo Lumen's settings"). Emulators marked *page only* open their official page instead;
you can also choose "official download pages" or `winget` for all.

| Emulator | Folder | Main file | Setup | Licence | Official download | winget id |
|---|---|---|---|---|---|---|
| RetroArch | `<Lumen>\Emulators\RetroArch` | `retroarch.exe` | automatic | GPLv3 (some cores non-commercial) | https://www.retroarch.com/?page=platforms | `Libretro.RetroArch` |
| Dolphin | `<Lumen>\Emulators\Dolphin` | `Dolphin.exe` | automatic | GPLv2+ | https://dolphin-emu.org/download/ | – |
| Cemu | `<Lumen>\Emulators\Cemu` | `Cemu.exe` | automatic | MPL-2.0 | https://github.com/cemu-project/Cemu/releases | `Cemu.Cemu` |
| Azahar | `<Lumen>\Emulators\Azahar` | `azahar.exe` | automatic | GPLv2 | https://azahar-emu.org/ | `AzaharEmu.Azahar` |
| Ryujinx | `<Lumen>\Emulators\Ryujinx` | `Ryujinx.exe` | page only | MIT | https://ryujinx.app | – |
| DuckStation | `<Lumen>\Emulators\DuckStation` | `duckstation-qt-x64-ReleaseLTCG.exe` | page only | CC-BY-NC-ND | https://www.duckstation.org | `Stenzek.DuckStation` |
| PCSX2 | `<Lumen>\Emulators\PCSX2` | `pcsx2-qt.exe` | automatic | GPLv3 | https://pcsx2.net/downloads | `PCSX2Team.PCSX2` |
| RPCS3 | `<Lumen>\Emulators\RPCS3` | `rpcs3.exe` | automatic | GPLv2 | https://rpcs3.net/download | – |
| shadPS4 | `<Lumen>\Emulators\shadPS4` | `shadPS4.exe` | automatic | GPLv2+ | https://github.com/shadps4-emu/shadPS4/releases | – |
| PPSSPP | `<Lumen>\Emulators\PPSSPP` | `PPSSPPWindows64.exe` | automatic | GPLv2+ | https://www.ppsspp.org/download | `PPSSPPTeam.PPSSPP` |
| Vita3K | `<Lumen>\Emulators\Vita3K` | `Vita3K.exe` | automatic | GPLv2 | https://vita3k.org | – |
| xemu | `<Lumen>\Emulators\xemu` | `xemu.exe` | automatic | GPLv2 | https://xemu.app | `xemu-project.xemu` |
| Xenia Canary | `<Lumen>\Emulators\XeniaCanary` | `xenia_canary.exe` | automatic | BSD-3-Clause | https://github.com/xenia-canary/xenia-canary-releases/releases | – |
| Flycast | `<Lumen>\Emulators\Flycast` | `flycast.exe` | automatic | GPLv2 | https://github.com/flyinghead/flycast/releases | – |

## Systems

| Game folder | Emulator |
|---|---|
| `Games\Emulation\Nintendo Entertainment System` | RetroArch |
| `Games\Emulation\Nintendo Super Entertainment System` | RetroArch |
| `Games\Emulation\Nintendo 64` | RetroArch |
| `Games\Emulation\Nintendo Game boy` | RetroArch |
| `Games\Emulation\Nintendo Game Boy Color` | RetroArch |
| `Games\Emulation\Nintendo Game Boy Advance` | RetroArch |
| `Games\Emulation\Nintendo DS` | RetroArch |
| `Games\Emulation\Nintendo 3DS` | Azahar |
| `Games\Emulation\Nintendo Gamecube` | Dolphin |
| `Games\Emulation\Nintendo Wii` | Dolphin |
| `Games\Emulation\Nintendo Wii U` | Cemu |
| `Games\Emulation\Nintendo Switch` | Ryujinx |
| `Games\Emulation\Nintendo Virtual Boy` | RetroArch |
| `Games\Emulation\Nintendo Pokemon Mini` | RetroArch |
| `Games\Emulation\Sony PlayStation` | DuckStation |
| `Games\Emulation\Sony PlayStation 2` | PCSX2 |
| `Games\Emulation\Sony PlayStation 3` | RPCS3 |
| `Games\Emulation\Sony PlayStation 4` | shadPS4 |
| `Games\Emulation\Sony PSP` | PPSSPP |
| `Games\Emulation\Sony PS Vita` | Vita3K |
| `Games\Emulation\Microsoft Xbox` | xemu |
| `Games\Emulation\Microsoft Xbox 360` | Xenia Canary |
| `Games\Emulation\Sega Master System` | RetroArch |
| `Games\Emulation\Sega Mega Drive` | RetroArch |
| `Games\Emulation\Sega Game Gear` | RetroArch |
| `Games\Emulation\Sega Mega-CD` | RetroArch |
| `Games\Emulation\Sega 32X` | RetroArch |
| `Games\Emulation\Sega Saturn` | RetroArch |
| `Games\Emulation\Sega Dreamcast` | Flycast |
| `Games\Emulation\NEC PC Engine` | RetroArch |
| `Games\Emulation\SNK Neo Geo Pocket` | RetroArch |
| `Games\Emulation\SNK Neo Geo CD` | RetroArch |
| `Games\Emulation\Bandai WonderSwan` | RetroArch |
| `Games\Emulation\Atari 2600` | RetroArch |
| `Games\Emulation\Atari 7800` | RetroArch |
| `Games\Emulation\Atari Lynx` | RetroArch |
| `Games\Emulation\Atari Jaguar` | RetroArch |
| `Games\Emulation\Panasonic 3DO` | RetroArch |
| `Games\Emulation\Arcade` | RetroArch |
| `Games\Emulation\MSX` | RetroArch |
| `Games\Emulation\Sinclair ZX Spectrum` | RetroArch |
| `Games\Emulation\Commodore 64` | RetroArch |
| `Games\Emulation\Commodore Amiga` | RetroArch |
| `Games\Emulation\DOS` | RetroArch |
| `Games\Emulation\ScummVM` | RetroArch |
| `Games\Emulation\Mattel Intellivision` | RetroArch |
| `Games\Emulation\Magnavox Odyssey 2` | RetroArch |

## Tools (optional)

| Tool | Folder | Official download | winget id |
|---|---|---|---|
| Ludusavi | `<Lumen>\Tools\Ludusavi\ludusavi.exe` | https://github.com/mtkennerly/ludusavi/releases | `mtkennerly.ludusavi` |
| ffmpeg | `<Lumen>\Tools\ffmpeg.exe` | https://ffmpeg.org/download.html | `Gyan.FFmpeg` |

Both tools can also be downloaded from the setup (Ludusavi on the "Save backups" step).

BIOS and firmware files: dump them from your own consoles (PS3/Vita firmware: free from Sony's official pages).
Lumen never downloads or bundles BIOS, firmware, keys or games. It creates `<Lumen>\BIOS\<system>\` folders with a README.
