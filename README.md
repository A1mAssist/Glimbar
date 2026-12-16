<p align="center">
  <img src="src/Glimbar/Assets/Branding/Glimbar.svg" width="112" height="112" alt="Glimbar stacked-island logo">
</p>

<h1 align="center">Glimbar · 浮光</h1>

<p align="center">Music, notifications, files, and everyday controls — one island on your Windows desktop.</p>

<p align="center">
  <a href="LICENSE"><img alt="License: AGPL-3.0-only" src="https://img.shields.io/badge/license-AGPL--3.0--only-8B5CF6?style=flat-square"></a>
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows-11%20x64-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <img alt="Development version 0.1.0-dev" src="https://img.shields.io/badge/version-0.1.0--dev-64748B?style=flat-square">
</p>

<p align="center"><a href="README.zh-CN.md">简体中文</a> · English</p>

Glimbar puts a compact, expandable island at the top of your screen. Keep track of what's playing, check notifications and live activities, and reach the controls you use throughout the day. An optional taskbar, app launcher, desktop widgets, and extensions let you build the rest of the workspace around it.

**Current version: `0.1.0-dev`.** Build from source using the instructions below. There is no published release package or automatic update feed for this development version.

<p align="center">
  <a href="#what-you-can-do">Features</a> ·
  <a href="#interface-previews">Previews</a> ·
  <a href="#build-and-run">Build &amp; run</a> ·
  <a href="docs/DEVELOPMENT.md">Development</a> ·
  <a href="PRIVACY.md">Privacy</a>
</p>

## What you can do

| Area | What it brings to your desktop |
|---|---|
| **Dynamic island** | Media playback, notifications, live activities, and volume, brightness, and battery feedback in a compact capsule. Expand it for controls and widgets. |
| **Taskbar and Start** | An optional custom taskbar with grouped windows, previews, tray icons, and an app launcher. Media controls and clock seconds have separate switches. |
| **Search** | Find apps, Windows settings, recent files, and commands. Optional [Everything](https://www.voidtools.com/) integration adds indexed file results while retaining the existing search paths. |
| **Files and clipboard** | Keep files on a shelf, use clipboard history, and share files with a phone through its browser on the same network. No companion app is required. |
| **Widgets** | Clocks, weather, timers, system status, notes, and to-dos. Choose what appears in the island and on the desktop. |
| **Extensions** | Enable capture tools, performance monitoring, desktop visuals, a web workspace, streaming tools, online widgets, or AI agent activity when you need them. |

The island can stay hidden until hovered. An additional option lets music remain visible during playback. Interface language follows Windows by default, with English and Simplified Chinese available in Settings.

### Bring your tools into the island

- **Music:** control the current Windows media session and optionally fetch lyrics.
- **Capture center:** take screenshots, record your screen, and browse saved captures. Default shortcuts are `Ctrl+Alt+S` and `Ctrl+Alt+Shift+R`.
- **AI agents:** connect Claude Code, Codex, Antigravity, or a custom agent to show local activity. Connection can install hooks in the selected tool's configuration; see [Privacy](PRIVACY.md#agents-and-local-integrations).
- **Phone sharing:** open the generated link or QR code in the phone's browser. File transfer and clipboard sharing are separate controls; clipboard sharing is off by default.

Windows Notification Center access requires package identity and permission. An unpackaged source build can still display Glimbar's own notices and previews.

## Interface previews

These are offscreen renders produced by the current application code with sample data. The settings preview includes the live island preview and appearance controls. Click an image to open the full-resolution PNG.

<p align="center">
  <a href="docs/images/island-widgets-en.png"><img src="docs/images/island-widgets-en.png" width="680" alt="Expanded Glimbar island with clock, timer, weather, and system widgets"></a>
</p>

<p align="center">
  <a href="docs/images/settings-en.png"><img src="docs/images/settings-en.png" width="880" alt="Glimbar English appearance settings with a live island preview"></a>
</p>

## Build and run

Use **Windows 11 x64** and the **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**. Embedded web features also need the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Dependency restore requires internet access.

From PowerShell:

```powershell
git clone https://github.com/A1mAssist/Glimbar.git
Set-Location Glimbar
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
dotnet build ./Glimbar.sln -c Release --artifacts-path $artifacts
& (Join-Path $artifacts 'bin/Glimbar/release/Glimbar.exe') --settings
```

Keep the complete build output directory together: the application uses native libraries, fonts, and other resources beside the executable. A source build requires the .NET 10 Desktop Runtime; the SDK includes it on the development machine. See the [development guide](docs/DEVELOPMENT.md) for a self-contained publish command.

### First launch

1. Complete the welcome screen, then open Settings from the stacked-island icon beside the Windows clock.
2. Choose the island's appearance and widgets. Enable the custom taskbar or additional extensions as needed.
3. Install and run Everything if you want its file results. Its switch is under **Settings → Extensions → Tools → File search**; other search results remain available without it.

Settings, logs, and feature data are stored locally, primarily in `%APPDATA%\Glimbar`. Some enabled features contact external services or expose a sharing session to the local network. Read the [privacy policy](PRIVACY.md) for destinations, data locations, and controls.

### Remove a local build

Disable **Run at startup** if you enabled it, quit Glimbar from its tray menu, then remove the build folder. Saved preferences and feature data remain in `%APPDATA%\Glimbar`; delete that folder only when you also want to erase them. Captures, phone downloads, exported reports, and agent configuration changes need separate handling, described in [Privacy](PRIVACY.md#removal).

## Development

Glimbar uses **C# 14, .NET 10, WPF, SkiaSharp/HarfBuzz, Direct3D 12, and DirectComposition**. Web features use WebView2; taskbar and tray integration use ManagedShell. Dependency versions are centralized in [Directory.Packages.props](Directory.Packages.props).

| Start here | Contents |
|---|---|
| [Development guide](docs/DEVELOPMENT.md) | Build, targeted tests, offscreen previews, graphics checks, logging, icon export, and publishing. |
| [Architecture map](docs/ARCHITECTURE.md) · 简体中文 | Source ownership, rendering and state flows, settings entry points, and integration boundaries. |
| [Contributing](CONTRIBUTING.md) | Reporting issues, proposing changes, localization, and validation. |
| [Privacy policy](PRIVACY.md) | Local data, optional network requests, phone sharing, and agent hooks. |

`src/Glimbar.Core` holds models and shared logic, `src/Glimbar` contains the Windows application, and `tests/Glimbar.Tests` contains the xUnit tests.

## License

Glimbar is licensed under the **[GNU Affero General Public License v3.0](LICENSE), `AGPL-3.0-only`**. Copyright (c) 2026 A1mAssist. Contributions are accepted under the same license.

Bundled components retain their own terms: [Sora](src/Glimbar/Assets/Fonts/OFL-Sora.txt), [IBM Plex Mono](src/Glimbar/Assets/Fonts/OFL-IBMPlexMono.txt), [Remix Icon](src/Glimbar/Assets/Fonts/RemixIcon-License.txt), and the [Everything SDK](src/Glimbar/Assets/Everything/License.txt). Other dependencies retain their respective licenses.

<p align="center">Built for Windows, with care by <a href="https://github.com/A1mAssist">A1mAssist</a>.</p>
