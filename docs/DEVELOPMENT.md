# Developing Glimbar

English · [简体中文](DEVELOPMENT.zh-CN.md) · [README](../README.md) · [Architecture navigation (Chinese)](ARCHITECTURE.md)

Use this guide to build Glimbar, inspect its behavior, and produce a local release. Run the PowerShell commands from the repository root.

## Requirements

- Develop on Windows x64 with the .NET 10 SDK. The desktop project targets `net10.0-windows10.0.19041.0`; Glimbar's desktop experience is intended for Windows 11.
- Framework-dependent builds need the .NET 10 Desktop Runtime. Embedded web features need the WebView2 Runtime.
- The first build restores packages from NuGet. Versions are centralized in [Directory.Packages.props](../Directory.Packages.props).
- Icon export needs ImageMagick 7 with librsvg.

## Build

Keep build output outside the checkout:

```powershell
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
```

Both projects enable nullable checks and treat compiler warnings as errors.

## Check live wallpaper with a local video

Use a locally playable MP4 and a normal build that contains `Glimbar.exe`. The diagnostic uses a hidden window and does not replace the desktop wallpaper.

```powershell
$video = (Resolve-Path -LiteralPath (Read-Host 'MP4 path')).Path
$report = Join-Path $artifacts 'wallpaper-check.txt'
$exe = Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe'
& $exe --wallpaper-check $video $report 12 copy rest | Out-Null
$exitCode = $LASTEXITCODE
Get-Content -LiteralPath $report
if ($exitCode -ne 0) { throw "Wallpaper check failed with exit code $exitCode" }
```

Arguments are video path, report path, duration in seconds, then options. `copy` writes reduced frames beside the report; `rest` suspends decoding for four seconds and resumes it. Optional `at=5` starts at five seconds. Look for `first new frame after waking` and `result: plays`. Playback errors, missing first frames, or missing requested copy/wake frames return a nonzero exit code.

The report includes CPU as a percentage of **one core**, process private memory, working set, and graphics memory. Keep the video, duration, adapter, and options with any measurements. Parsing and success criteria live in [WallpaperCheckCommand.cs](../src/Glimbar/Shell/Taskbar/WallpaperCheckCommand.cs).

## Launch and debug

Before starting a newly built EXE, exit the existing app normally from its tray menu. A second interactive instance exits when `Local\Glimbar.SingleInstance` is already held. Rebuild first if you previously used `UseAppHost=false`.

```powershell
dotnet build .\Glimbar.sln -c Release --artifacts-path $artifacts
& (Join-Path $artifacts 'bin\Glimbar\release\Glimbar.exe') --settings
```

`--settings` performs normal startup and opens Settings. Startup initializes the tray and background services and can repair shortcuts and startup registration. Use a separate Windows account when you need an independent user profile. Command parsing is in [StartupCommandLine.cs](../src/Glimbar/App/StartupCommandLine.cs); startup and single-instance handling are in [Program.cs](../src/Glimbar/App/Program.cs).

## Configuration, logs, and agent hooks

Unpackaged builds use `%APPDATA%\Glimbar\settings.json` and `%APPDATA%\Glimbar\glimbar.log`. Packaged logs may be redirected under `%LOCALAPPDATA%\Packages\<package family>\LocalCache\Roaming\Glimbar`; [GlimbarAppDataPaths.cs](../src/Glimbar/Windowing/GlimbarAppDataPaths.cs) resolves the effective log location.

Follow settings from `SettingsStore` in [AppSettings.Persistence.cs](../src/Glimbar/App/AppSettings.Persistence.cs) to `ApplySettings` in [IslandController.Settings.cs](../src/Glimbar/App/IslandController.Settings.cs). Persistent fields need stable JSON meanings and defaults. [GlimbarLocalization.cs](../src/Glimbar/Windowing/GlimbarLocalization.cs) selects `auto`, `en`, or `zh-Hans`; English source text is the translation key.

Set `GLIMBAR_LOOP_DEBUG=1` before startup to log loop timing and widget timer wakes/draws/submissions. In [IslandController.LoopDiagnostics.cs](../src/Glimbar/App/IslandController.LoopDiagnostics.cs), `mem=` comes from `GC.GetTotalMemory(false)` and describes managed memory. Widget scheduling is in [IslandController.WidgetRendering.cs](../src/Glimbar/App/IslandController.WidgetRendering.cs).

The AI agents settings page offers Claude Code, Codex, Antigravity, and named custom agents. Connecting a built-in agent edits its own hook file and keeps an existing file as `.glimbar-backup`. These files are outside Glimbar's settings directory. Hermes parsing and YAML editing remain in source, but there is currently no Hermes connection card. See [Architecture navigation](ARCHITECTURE.md#ai-智能体与-hermes-配置) for paths and the local endpoint.

## Export icons

The checked-in [Export-Icons.ps1](branding/Export-Icons.ps1) uses ImageMagick 7 with librsvg. It regenerates `src/Glimbar/Glimbar.Assets.logo-128.png` and `src/Glimbar/app.ico`, then optionally copies exports to the requested directory. Rebuild after exporting.

```powershell
.\docs\branding\Export-Icons.ps1 -OutputDirectory (Join-Path $artifacts 'branding')
```

Editable masters: [main mark](../src/Glimbar/Assets/Branding/Glimbar.svg) and [small-size mark](../src/Glimbar/Assets/Branding/tray/Glimbar.svg). The script uses the small-size master for ICO frames of 20 pixels and below.

## Publish a self-contained Windows x64 directory

```powershell
$publish = Join-Path $artifacts 'publish\Glimbar-win-x64'
dotnet publish .\src\Glimbar\Glimbar.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $publish
```

Ship the entire directory and its subdirectories, including the root `LICENSE` (AGPL-3.0-only), which is copied to build and publish output. A self-contained publish includes .NET; embedded web features still need WebView2 Runtime. Native SkiaSharp/HarfBuzz/WebView2 assets and the Everything SDK accompany the managed assemblies. Fonts and their licenses are in [Assets/Fonts](../src/Glimbar/Assets/Fonts); the Everything SDK license is copied as `Everything-License.txt` from [Assets/Everything/License.txt](../src/Glimbar/Assets/Everything/License.txt).

## Find the code

| Area | Entry point |
| --- | --- |
| Models, rules, formatting, protocols | [src/Glimbar.Core](../src/Glimbar.Core) |
| WPF, Skia, Direct3D, Windows integrations | [src/Glimbar](../src/Glimbar) |
| Settings, notifications, rendering, common extension paths | [Architecture navigation (Chinese)](ARCHITECTURE.md) |

Windows notification-center access requires package identity and user permission; in-app notifications work without packaging. Read [NotificationListenerService.cs](../src/Glimbar/Platform/Windows/NotificationListenerService.cs) before changing that integration.
