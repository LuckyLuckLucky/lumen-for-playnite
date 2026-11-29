# Building from source

No MSBuild project and no NuGet: the add-on is compiled directly with the Roslyn C# compiler.

## Needs
- Windows, **Playnite 10** installed (the build references `%LOCALAPPDATA%\Playnite\Playnite.SDK.dll`).
- A Roslyn `csc.exe`: Visual Studio 2022+ or the free *Build Tools for Visual Studio* (C# compiler). The build finds it with `vswhere`; otherwise pass `-Csc <path>` or set `LUMEN_CSC`.
- .NET Framework 4.x reference assemblies (part of Windows).

## Commands (from the repository root)
| | |
|---|---|
| Build + install the add-on (close Playnite first) | `powershell -ExecutionPolicy Bypass -File plugin\build.ps1` |
| Build only | `... plugin\build.ps1 -NoInstall` → `plugin\bin\` |
| Validate + install the theme | `powershell -ExecutionPolicy Bypass -File theme\deploy-theme.ps1` |
| Release packages | `powershell -ExecutionPolicy Bypass -File scripts\release\pack.ps1` → `dist\<version>\` (.pext, .pthm, zip, SHA256SUMS; uses Playnite's `Toolbox.exe`) |

## Layout
| Path | |
|---|---|
| `plugin\src\` | the add-on (C# 7.3, 32-bit, Playnite SDK 6, WPF incl. 3D). One area per file, e.g. `Worlds.cs` (main menu), `Stage3D.cs` (3D stage), `ShelfControl.cs` (shelf), `Setup.cs` (first-boot setup), `HubOverlay.cs` (menus/dialogs), `Gamepad.cs` (input) |
| `plugin\*.json` | shipped config templates (`%LUMEN%` = Lumen folder); the user's copies in `<Lumen>\Config\` win |
| `plugin\strings.de.json` | German UI strings (source strings are English, looked up through `L.T(...)`) |
| `plugin\assets\` | sounds, boot video, logo |
| `theme\Lumen\` | the fullscreen theme (XAML) |

## Notes
- Playnite sends every controller button also as a key press; Lumen ignores keyboard echoes shortly after pad input.
- WPF `PerspectiveCamera` field of view is horizontal.
- Never start a WPF animation from `NaN`.
