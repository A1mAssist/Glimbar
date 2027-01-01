# Developing Glimbar

English · [简体中文](DEVELOPMENT.zh-CN.md) · [README](../README.md) · [Architecture navigation (Chinese)](ARCHITECTURE.md)

Use this guide to build Glimbar, inspect its behavior, and produce a local release. Run the PowerShell commands from the repository root.

## Requirements

- Develop on Windows x64 with the .NET 10 SDK. The desktop project targets `net10.0-windows10.0.19041.0`; Glimbar's desktop experience is validated on **Windows 10 22H2 (build 19045)** and **Windows 11 x64**. These are the minimum and recommended validation baselines; older Windows 10 builds, including the 19041 target-framework baseline, have not been fully validated.
- Framework-dependent builds need the .NET 10 Desktop Runtime.
- The first build restores packages from NuGet. Versions are centralized in [Directory.Packages.props](../Directory.Packages.props).
- Icon export needs ImageMagick 7 with librsvg.
- Release packaging needs Velopack CLI `1.2.161` (`dotnet tool install --global vpk --version 1.2.161`).

### Windows 10 compatibility

Windows 10 support is validated against build 19045. Keep these fallbacks and known limits when changing the corresponding areas:

- [`AcrylicWindowTarget.IsSupported()`](../src/Glimbar/Platform/Graphics/AcrylicWindowTarget.cs) returns false below build 22000 (except test mode). [`ThemePalette`](../src/Glimbar/Platform/Graphics/ThemePalette.cs) hides Acrylic and maps a saved `acrylic` selection to `Black`; do not substitute legacy AccentPolicy blur.
- [`WindowCaptureService.IsCaptureSupported()`](../src/Glimbar/Platform/Graphics/WindowCaptureService.cs) disables window-level borderless capture below build 22000. Glass falls back to ordinary screen capture in [`ScreenCaptureService`](../src/Glimbar/Platform/Graphics/ScreenCaptureService.cs) (desktop duplication or GDI screen copy); without a frame, the renderer draws the theme's solid tint. Capture and recording appearance may differ from Windows 11.
- [`TrayIconVisibilityReader`](../src/Glimbar/Shell/Taskbar/TrayIconVisibilityReader.cs) reads legacy `TrayNotify\IconStreams` visibility on Windows 10 through [`TrayIconStreamsReader`](../src/Glimbar.Core/Taskbar/Model/TrayIconStreamsReader.cs). Legacy history has no reliable icon bitmap or click identity, so [`HiddenTrayIconResolver`](../src/Glimbar/Shell/Taskbar/HiddenTrayIconResolver.cs) does not reconstruct missing tray icons from it, and tray order falls back to ManagedShell's order instead of guessing from `IconStreams`.
- Windows Notification Center mirroring is not included; Glimbar's own notices, script notifications, and local-integration notifications are unaffected.
- With the multi-monitor taskbar, [`IslandController.StartMenu`](../src/Glimbar/App/IslandController.StartMenu.cs) uses Glimbar Start at the clicked bar by default when Glimbar Start is on. When Glimbar Start is off, native Windows Start uses its default Windows placement (usually the primary display); native Windows Start placement on a secondary display is not supported on Windows 10.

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

The AI agents settings page offers Claude Code, Codex, Antigravity, Gemini CLI, GitHub Copilot CLI, Oh My Pi, Pi, Kiki, Kimi Code, Qwen Code, DeepSeek Harness, OpenCode, ZCode, and named custom agents. Connecting a built-in agent edits its own hook/config file or installs a marked local JS extension/plugin and keeps an existing config file as `.glimbar-backup`. These files are outside Glimbar's settings directory. See [Architecture navigation](ARCHITECTURE.md#ai-智能体配置) for paths and the local endpoint.

## Export icons

The editable SVG masters are the [main mark](../src/Glimbar/Assets/Branding/Glimbar.svg) and [small-size mark](../src/Glimbar/Assets/Branding/tray/Glimbar.svg). `src/Glimbar/Glimbar.Assets.logo-128.png` and `src/Glimbar/app.ico` are generated offline from them by the maintainer with ImageMagick 7 (librsvg); ICO frames of 20 pixels and below use the small-size master. Rebuild after replacing the icons.

## Publish a Velopack release

The release version has one source: `<Version>` in [Directory.Build.props](../Directory.Build.props). The release workflow, `vpk` 1.2.161, and both projects read the same value.

Pushing a `vX.Y.Z` tag that matches `Directory.Build.props` runs [`.github/workflows/release.yml`](../.github/workflows/release.yml). The workflow installs Velopack CLI `1.2.161`, generates a framework-dependent Windows x64 payload, runs `vpk pack` with `net10.0-x64-desktop` as its runtime requirement, renames the installer and portable archive to include the version, updates `assets.win.json` so `vpk upload github` uploads those versioned names, verifies the full package hash in `releases.win.json`, writes `SHA256SUMS.txt`, uploads the outputs as workflow artifacts, and publishes the GitHub Release and update feed. It also attaches `SHA256SUMS.txt` and `assets.win.json`. A manual workflow run only packs and uploads workflow artifacts; it does not create a GitHub Release.

Stable releases are also mirrored to [Gitee](https://gitee.com/A1mAssist/Glimbar/releases). Gitee never rebuilds: it syncs `main`, the release tag, notes, and the seven GitHub Release assets after SHA-256 verification. The local mirror script and credential helper stay in the ignored `scripts/` directory and authenticate through AskKey's `Gitee` credential (`GITEE_ACCESS_TOKEN`).

Gitee mirror uploads use rolling cleanup by default; do not pass `--no-rotate` for normal releases. Within the 1 GiB attachment quota, retire the oldest complete stable mirrors whose manifests match GitHub and whose original downloads remain available. Keep at least the two most recent complete stable mirrors, all GitHub originals, and Gitee tags and release notes. Reserve room for the next release when possible; defer cleanup until the new mirror passes verification unless space is required to upload it. This is the standing release policy and needs no per-release confirmation.

The release output contains:

- `Glimbar-<version>-win-Setup.exe`: per-user Velopack installer with Desktop and Start Menu shortcuts; it installs the .NET 10 Desktop Runtime first when missing.
- `Glimbar-<version>-win-Portable.zip`: framework-dependent portable copy with its own Velopack update state; the machine must already have the .NET 10 Desktop Runtime.
- `Glimbar-<version>-full.nupkg`: update package consumed by Velopack.
- `releases.win.json`, `assets.win.json`, and `RELEASES`: fixed-name update feed and asset manifests required by Velopack.
- `SHA256SUMS.txt`: SHA-256 checksums for every other generated file.

If `docs/release-notes/<version>.md` exists, the workflow passes it to `vpk pack` so the notes are embedded in the update feed. `THIRD-PARTY-NOTICES.txt`, `licenses/`, `LICENSE`, font licenses, and `Everything-License.txt` are copied into the published payload by [Glimbar.csproj](../src/Glimbar/Glimbar.csproj).

`Program.Main` calls `VelopackApp.Build()...Run()` before command parsing and the single-instance mutex. `vpk pack` verifies that entry point; keep it in place. Installed and portable copies use [GlimbarUpdateService.cs](../src/Glimbar/Services/Updates/GlimbarUpdateService.cs) to check the selected update source (Automatic, GitHub, or Gitee) once after startup and from **Settings → About → Updates**. Local `bin` builds are not Velopack-managed, so their Updates row is disabled.

Pushing to `main` or opening a pull request runs the Release build check in [`.github/workflows/build.yml`](../.github/workflows/build.yml).

## Find the code

| Area | Entry point |
| --- | --- |
| Models, rules, formatting, protocols | [src/Glimbar.Core](../src/Glimbar.Core) |
| WPF, Skia, Direct3D, Windows integrations | [src/Glimbar](../src/Glimbar) |
| Settings, notifications, rendering, common extension paths | [Architecture navigation (Chinese)](ARCHITECTURE.md) |

In-app, script, and local-integration notices are rendered by the island. Windows Notification Center mirroring is not included.
