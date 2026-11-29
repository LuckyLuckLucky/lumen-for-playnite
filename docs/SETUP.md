# Setup

## 1 · Install
1. Install **Playnite 10** from https://playnite.link and start it once (desktop mode is fine). Add your PC game libraries (Steam, Epic, GOG, …) there as usual.
2. Download `Lumen-<version>.zip` from the Releases page and unpack it.
3. Double-click **`Lumen-<version>.pext`** → Playnite asks to install the add-on → *Yes*.
4. Double-click **`Lumen-<version>.pthm`** → Playnite asks to install the theme → *Yes*.
5. Restart Playnite, choose **Lumen** as the **fullscreen theme** in Playnite's settings and switch to fullscreen mode.

To boot straight into Lumen: in Playnite's settings let Playnite start with Windows and start in fullscreen mode.

## 2 · First-boot setup
On the first start Lumen asks a few questions before the main menu appears. Ⓐ select · ◀ ▶ change · Ⓑ one step back.
Every step can be skipped; run it again any time from *Settings → Dev → Run setup again*.

| Step | What it does |
|---|---|
| Language | English or German |
| Lumen folder | one folder for emulators, music, 3D models, tools, save backups and config (default `C:\Lumen`) |
| How do you play | controller, mouse & keyboard or both (hides the pointer while you use the pad) |
| Sound | menu music, menu sounds, volume; your own shelf music goes into `Music\<console name>\` |
| Worlds | which of PC · Emulation · Recompilation · Apps the main menu shows |
| Recompilation launchers | Quiver, RecompLauncher, Longshot – Lumen only reads them |
| Apps | which apps the Apps world shows |
| Emulators | which emulators were found; Ⓐ on a missing one downloads it from its official source and sets it up for the controller (you confirm each download; page-only emulators and the methods "official pages" / `winget` open the page instead). Also in Settings → More → Emulators |
| Keys (optional) | your own free API keys for logos, achievements, time-to-beat, Discord status |
| Save backups | after each game, where to keep them; PC games need Ludusavi |
| 3D models | built-in cases always work; lists of free models with links and the exact file name to save |

## 3 · The Lumen folder
```
C:\Lumen\
  Emulators\<Emulator>\     one folder per emulator (see EMULATORS.md)
  Games\Emulation\<system>\ your own game files – Playnite picks them up automatically
  Models\                   optional 3D models (see MODELS.md)
  Music\<console name>\     optional shelf music (mp3, m4a, aac, wma, wav, flac)
  Tools\                    Ludusavi, ffmpeg (optional)
  Saves\                    save backups (or any folder you pick, e.g. a cloud-synced one)
  Config\                   your copies of emulation.json, formats.json, localgames.json, recomps.json
  accounts.json             your optional keys (stays on your PC)
```
Change every folder later in *Settings → Folders*.

## 4 · Controls
| | Controller | Mouse / keyboard |
|---|---|---|
| Select | Ⓐ | left click / Enter |
| Back (one level) | Ⓑ | right click / Esc |
| Quick menu | hold View + Menu | – |
| Settings | Ⓧ in the main menu | – |
| Change a value | ◀ ▶ | wheel / arrows |
