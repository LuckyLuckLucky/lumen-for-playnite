<p align="center">
  <img src="docs/images/banner.jpg" alt="Lumen" width="100%">
</p>

<h3 align="center">Turn your Windows PC into a game console.</h3>

<p align="center">
  A controller-first fullscreen theme + companion add-on for <a href="https://playnite.link">Playnite</a>.<br>
  Boot screen, 3D main menu, console shelves – for PC, emulated and recompiled games.
</p>

<p align="center">
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/LuckyLuckLucky/lumen-for-playnite?label=release&color=7c8cff"></a>
  <img alt="Playnite 10" src="https://img.shields.io/badge/Playnite-10-5b6ee1">
  <img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-3a3f58">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-2ea44f"></a>
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ Download</b></a> ·
  <a href="#-get-started"><b>Get started</b></a> ·
  <a href="#-features"><b>Features</b></a> ·
  <a href="docs/SETUP.md"><b>Setup guide</b></a>
</p>

<p align="center">
  <img src="docs/images/main-menu.jpg" alt="Lumen main menu – the Emulation world" width="100%">
</p>

---

## 🚀 Get started

1. **Install [Playnite 10](https://playnite.link)** and start it once.
2. **Download** `Lumen-1.0.0.zip` from the [latest release](../../releases/latest) and unzip it.
3. **Double-click** `Lumen-1.0.0.pext` (add-on) and `Lumen-1.0.0.pthm` (theme) – Playnite asks, you say *Yes*.
4. Restart Playnite, pick **Lumen** as the **fullscreen theme** in Playnite's settings and switch to **fullscreen mode** (F11).

That's it – a short **first-boot setup** walks you through the rest with your controller: language, folder, worlds, launchers,
apps, emulators, save backups and 3D models. Every step can be skipped and changed later. Details: [docs/SETUP.md](docs/SETUP.md).

---

## ✨ Features

### A console feel, from boot to shelf
A boot screen, a **3D main menu** with four worlds – **PC · Emulation · Recompilation · Apps** – and a **3D console selection**
for your emulated systems. Hide the worlds you don't need.

<table>
  <tr>
    <td width="50%"><img src="docs/images/console-select.jpg" alt="3D console selection"></td>
    <td width="50%"><img src="docs/images/console-select-2.jpg" alt="3D console selection, handhelds"></td>
  </tr>
</table>

### Shelves with real cases and cartridges
Every console gets its own shelf: cartridges for cartridge systems, game cases for disc systems, box art for PC.
Scroll with the stick, switch lists with **LB / RB** (All · Recent · Most played …).

<table>
  <tr>
    <td width="50%"><img src="docs/images/shelf-n64.jpg" alt="Nintendo 64 shelf with cartridges"></td>
    <td width="50%"><img src="docs/images/shelf-gamecube.jpg" alt="GameCube shelf with game cases"></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/shelf-nes.jpg" alt="NES shelf"></td>
    <td width="50%"><img src="docs/images/shelf-pc.jpg" alt="PC shelf"></td>
  </tr>
</table>

### Game details and a quick menu everywhere
Details with play time, ratings, trailer, mods and saves. The **quick menu** (Xbox button, or *View + Menu*) works anywhere –
even in a game: volume, performance, screenshot, close game, back to Lumen.

<table>
  <tr>
    <td width="50%"><img src="docs/images/details.jpg" alt="Game details"></td>
    <td width="50%"><img src="docs/images/quick-menu.jpg" alt="Quick menu"></td>
  </tr>
</table>

### Emulation without fiddling
- Emulators, profiles and scanners for **47 systems** are set up in Playnite automatically; new game files show up on their own.
- **Emulator auto-setup:** Lumen can download a missing emulator **from its official source**, check it, unpack it portable and set it
  up for your controller (fullscreen, pad layout, BIOS and game folders). It asks before **every** download and backs up your
  old settings first. → [docs/EMULATORS.md](docs/EMULATORS.md)

### And more
| | |
|---|---|
| 🔁 **Recompilation world** | native PC ports of console games from Quiver, RecompLauncher or Longshot – with update notices, mods/saves folders and a check for the game file a port needs |
| 📺 **Apps world** | YouTube (TV interface), Twitch, Discord and other web apps fullscreen in Edge, plus PC launchers – all with the pad |
| 💾 **Save backups** | after every game, with versions (emulator saves, recompilation saves and mods; PC games via the free tool Ludusavi) – optionally into your OneDrive / Dropbox / Syncthing folder |
| 🏆 **Achievements & stats** | achievements, play time, "Continue" for your last game, year in review |
| 🎵 **Atmosphere** | shelf music per console, generated UI sounds, screensaver, Discord status |
| 🎮 **Input** | Xbox and PlayStation pads (PlayStation button symbols, Ⓐ/Ⓑ swap), mouse (right-click = back) and keyboard |
| ♿ **Accessibility** | text size, high contrast, larger focus ring, reduced motion, sound cues |
| 🌍 **Languages** | 12: English, Deutsch, Español, Français, Português (Brasil), Italiano, Polski, Русский, Türkçe, 简体中文, 日本語, 한국어 |

<p align="center">
  <img src="docs/images/setup.jpg" alt="First-boot setup" width="80%"><br>
  <sub>The first-boot setup – everything with the controller.</sub>
</p>

---

## 📋 Requirements
- Windows 10 or 11 · Playnite 10 (fullscreen mode)
- A controller is recommended (Xbox-compatible; PlayStation pads via Steam Input or DS4Windows) – mouse and keyboard work too
- Any current GPU, integrated ones included

## 🚫 What Lumen does *not* include
No games, ROMs, BIOS files, firmware, keys or third-party 3D models – Lumen only shows and starts what you own.
The consoles and cases in the screenshots use **free 3D models** you can add yourself; the setup links each one
([docs/MODELS.md](docs/MODELS.md) lists title, author and licence).

## 📚 Documentation
| | |
|---|---|
| [SETUP](docs/SETUP.md) | install, first-boot setup, folders |
| [EMULATORS](docs/EMULATORS.md) | supported systems, automatic setup, official download pages |
| [MODELS](docs/MODELS.md) | free 3D models for consoles and cases, licences, file names |
| [TROUBLESHOOTING](docs/TROUBLESHOOTING.md) | common problems and the log file |
| [BUILDING](docs/BUILDING.md) | build the add-on and theme from source |
| [CHANGELOG](CHANGELOG.md) · [CREDITS](CREDITS.md) | what changed · fonts, Playnite, tools |

## 💬 Feedback
Found a bug or have an idea? Please open an [issue](../../issues) – include the log file mentioned in
[TROUBLESHOOTING](docs/TROUBLESHOOTING.md) if something went wrong.

## License
[MIT](LICENSE). Lumen is a fan project and not affiliated with Playnite, Microsoft, Sony, Nintendo, Sega or any other company;
all trademarks and game artwork belong to their owners.
