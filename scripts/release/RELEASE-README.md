# Lumen for Playnite

Lumen turns a Windows PC into a game console: a controller-first fullscreen theme plus a companion add-on for
[Playnite](https://playnite.link) – boot screen, a 3D main menu with four worlds (PC · Emulation · Recompilation · Apps),
3D console selection and shelves with game cases.

## What's in this zip
| File | What it is |
|---|---|
| `Lumen-<version>.pext` | the Lumen add-on (generic plugin) |
| `Lumen-<version>.pthm` | the Lumen fullscreen theme |

You need both.

## Install
1. Install **Playnite 10** from https://playnite.link and start it once.
2. Double-click `Lumen-<version>.pext` → Playnite asks to install the add-on → **Yes**.
3. Double-click `Lumen-<version>.pthm` → Playnite asks to install the theme → **Yes**.
4. Restart Playnite, select **Lumen** as the **fullscreen theme** in Playnite's settings and switch to fullscreen mode.
5. Lumen's first-boot setup opens before the main menu (folder, controller, sound, worlds, launchers, apps, emulators,
   optional keys, save backups, 3D models). Every step can be skipped and changed later in Settings.

Tip: let Playnite start with Windows and in fullscreen mode (Playnite settings) – then the PC boots straight into Lumen.

## Good to know
- Lumen ships **no games, ROMs, BIOS files, keys or third-party 3D models**. You add your own.
- Emulators and tools are never installed by Lumen itself: the setup opens their official page or, if you choose so,
  runs `winget` after you confirmed each one.
- Controller: Xbox-compatible (XInput). PlayStation pads work through Steam Input or DS4Windows. Mouse and keyboard work too.
- Optional free keys (SteamGridDB, IGDB, RetroAchievements, Steam, Discord) are stored only on your PC in the Lumen folder.

## Uninstall
Playnite → *Add-ons → Installed* → remove "Lumen" (add-on and theme). Your Lumen folder (default `C:\Lumen`) stays; delete it by hand if you want.
