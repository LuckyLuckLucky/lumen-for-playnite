# Troubleshooting

**Log file:** `%APPDATA%\Playnite\ExtensionsData\7c1f2a8e-4d3b-4b6a-9e2f-5a8c3d1e0b47\konsolenhub.log`
(Playnite's own log: `%APPDATA%\Playnite\playnite.log`). Please attach both to bug reports – remove anything personal first.

| Problem | Try this |
|---|---|
| Fullscreen looks like Playnite's default theme | Pick **Lumen** as the fullscreen theme in Playnite's settings, then restart fullscreen mode. Both packages (.pext **and** .pthm) must be installed. |
| No boot screen / no 3D main menu | The add-on is missing or disabled: Playnite → Add-ons → Generic → Lumen must be enabled. |
| The setup does not appear | It only runs on a fresh install. Open it from *Settings → Dev → Run setup again*. |
| Controller does nothing | Lumen reads XInput pads. PlayStation pads: use Steam Input or DS4Windows. Check *Settings → Dev → Controller test*. |
| An emulator shows "missing" | Put it into `<Lumen folder>\Emulators\<name>\` as shown in [EMULATORS.md](EMULATORS.md) and restart Playnite. |
| Emulated games don't appear | Put the files into `<Lumen folder>\Games\Emulation\<system>\`; Lumen imports new files within about 30 seconds. |
| A 3D model doesn't show | Check the exact file name and folder in [MODELS.md](MODELS.md); it must be a `.glb` (or `.gltf`) file. Restart Playnite. |
| Changed the Lumen folder | Restart Playnite once so everything uses the new folder. |
| PC game saves are not backed up | Install Ludusavi into `<Lumen folder>\Tools\Ludusavi\`. |
| Text looks plain (no Mona Sans) | Reinstall the .pext – the fonts ship with the add-on. |

Lumen never deletes games on its own. Questions that change your library are always asked first.
