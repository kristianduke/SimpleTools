# Simple Tools

A small tray app that hosts tools ("modules"):

- **Task Manager** (Ctrl+Alt+T) lists only apps with open windows.
- **Disk Usage** (Ctrl+Alt+D) shows which folders and files take up space on a drive, largest first. It reads folders
  on several threads with `NtQueryDirectoryFile`, which returns sizes and allocated space without opening each file.
  Right-clicking shows the Explorer context menu, and cut, copy, paste, rename, delete, new folder and drag and drop
  work as in Explorer. When run as administrator it can also list folders whose permissions would hide them.
  It follows the light/dark setting and accent colour, in the Windows 11 style (Windows 10 style on Windows 10).

- Build: run `build.cmd` (uses the C# compiler included in Windows; the language level is C# 5).
- Build the installer: run `build-installer.cmd`, which creates `dist\SimpleTools-Setup-<version>.exe`.
  It needs Inno Setup 6: `winget install JRSoftware.InnoSetup` (a copy in `tools\InnoSetup` is used first if present).
- Settings and log: `%APPDATA%\SimpleTools`
- To try things without touching your own settings: `SimpleTools.exe --data some\folder`
- The settings window and Disk Usage share the styling in `src/Ui` (Windows 11 look, or the Windows 10 look on Windows 10).
  To preview another look, set `SIMPLETOOLS_STYLE=win10` or `win11` and `SIMPLETOOLS_THEME=light` or `dark` before starting.

## Adding a module

Derive from `ToolModule` and declare actions and settings in the constructor. The tray menu entry, shortcut,
settings page, on/off switch and storage are provided. `examples/HelloModule.cs` is a complete example.

- **Built in:** add the class anywhere under `src/Modules` and rebuild. It is found automatically.
- **External:** compile it to `modules\Name\Name.dll` next to `SimpleTools.exe` and restart. When installed, that is
  `%LOCALAPPDATA%\Programs\Simple Tools\modules`. Uninstalling leaves this folder in place.

Override `Glyph` to give the module an icon in the settings window (a character of Segoe Fluent Icons).

Setting types: `BoolSetting`, `NumberSetting`, `ChoiceSetting`, `TextSetting`. Read `.Value`, listen to `.Changed`.
Modules run with the same rights as Simple Tools, so only install ones you trust.

## Releasing an update

1. Updates come from the repository in `DefaultUpdateRepository` (`src/Platform/GeneralSettings.cs`), currently this one.
2. Raise both versions in `src/AssemblyInfo.cs`, for example to `1.1.0`, and run `build-installer.cmd`.
3. Create a GitHub release with the tag `v1.1.0` and attach both `SimpleTools.exe` (used by the updater)
   and the setup file from `dist` (for new users).

The app checks 15 seconds after starting and then daily. It verifies GitHub's SHA-256 checksum and the version before
replacing itself. This detects damaged downloads, but anyone who can publish releases in the repository can ship an update.
Only `SimpleTools.exe` is updated, not external modules.
