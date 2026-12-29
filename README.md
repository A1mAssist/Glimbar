<p align="center">
  <img src="src/Glimbar/Assets/Branding/Glimbar.svg" width="112" height="112" alt="Glimbar stacked-island logo">
</p>

<h1 align="center">Glimbar</h1>

<p align="center">Music, notifications, files, and everyday controls — one island on your Windows desktop.</p>

<p align="center">
  <a href="LICENSE"><img alt="License: AGPL-3.0-only" src="https://img.shields.io/badge/license-AGPL--3.0--only-8B5CF6?style=flat-square"></a>
  <img alt="Windows 10 22H2 / Windows 11 x64" src="https://img.shields.io/badge/Windows-10%2022H2%20%2F%20Windows%2011%20x64-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <img alt="Version 1.4.3" src="https://img.shields.io/badge/version-1.4.3-8B5CF6?style=flat-square">
</p>

<p align="center"><a href="README.zh-CN.md">简体中文</a> · English</p>

Glimbar puts a compact, expandable island at the top of your screen. Keep track of what's playing, check notifications and live activities, and reach the controls you use throughout the day. An optional taskbar, app launcher, desktop widgets, and extensions let you build the rest of the workspace around it.

**Current version: `1.4.3`.** Download the Windows x64 installer or portable package from [GitHub Releases](https://github.com/A1mAssist/Glimbar/releases/latest) or the [Gitee mirror](https://gitee.com/A1mAssist/Glimbar/releases), or build from source using the instructions below. Installed and portable copies use [Velopack](https://velopack.io/) to check for updates and apply them from **Settings → About → Updates**.

<p align="center">
  <a href="#what-you-can-do">Features</a> ·
  <a href="#interface-previews">Previews</a> ·
  <a href="#download-and-install">Download</a> ·
  <a href="#build-and-run">Build &amp; run</a> ·
  <a href="docs/DEVELOPMENT.md">Development</a> ·
  <a href="CHANGELOG.md">Changelog</a> ·
  <a href="PRIVACY.md">Privacy</a>
</p>

## What you can do

| Area | What it brings to your desktop |
|---|---|
| **Dynamic island** | Media playback, Glimbar notices and local-integration notifications, live activities, and volume, brightness, and battery feedback in a compact capsule. Expand it for controls and widgets. |
| **Resting pets** | Choose a cat, dog, bunny, fox, or panda for the resting island, with seven coat colours and an optional name. Pets sit, wander, look around, nap, and react to clicks, hover, and notices; Settings shows a live preview. |
| **Taskbar and Start** | An optional custom taskbar with grouped windows, previews, tray icons, and an app launcher. Choose **Compact Dock** to fold tray icons into one button. Media controls and clock seconds have separate switches. |
| **Menu Bar** | Turn it on independently in **Settings → Menu Bar**. With the Windows taskbar, **Smart** temporarily auto-hides it until you point to the bottom edge, **Compact** keeps only Control Center on the right, and **Custom** lets you choose status icons and clock details. Enable **Transparent menu bar** to hide its background and blur without changing the dropdowns. Some apps may only appear in the Windows system tray. With the Glimbar taskbar, the Dock keeps only apps. |
| **Launchpad** | Press `Ctrl+Alt+Space` to browse apps in full screen, even without the custom taskbar. Search by name or pinyin initials, or drag one app onto another to create a folder. **Settings → Launchpad** lets you open it, show its taskbar button, or configure a shortcut or gesture. |
| **Task view and gestures** | See windows on each monitor and assign three- and four-finger gestures on a Precision Touchpad. **Settings → Windows & gestures → Task view & gestures** lets you opt into gestures and Win+Tab separately. |
| **Search** | Find apps, Windows settings, recent files, and commands. Optional [Everything](https://www.voidtools.com/) integration adds indexed file results while retaining the existing search paths. |
| **Files and clipboard** | Keep files on a shelf, use clipboard history, and share files with a phone through its browser on the same network. No companion app is required. |
| **Widgets** | Clocks, weather, timers, system status, notes, to-dos, and proxy control. Choose what appears in the island and on the desktop. |
| **Extensions** | Enable capture tools, performance monitoring, desktop visuals, online widgets, or AI agent activity when you need them. |

The island can stay hidden until hovered. Under maximized windows it can stay visible, shrink to a thin strip, or hide until you point at its edge. An additional option lets music remain visible during playback. Interface language follows Windows by default, with English and Simplified Chinese available in Settings.

### Quick actions

Press `Ctrl+F` in Settings to search in English, Chinese, or both. Press Enter to jump to a result. Try the setting names in bold below.

- **CPU temperature** (Performance monitoring → Hardware monitoring, off by default): install [PawnIO](https://pawnio.eu/) if prompted. On a Windows administrator account, choose **Ask each time** or authorize **Automatic** once for prompt-free startup. In Automatic mode, Glimbar also tries to reconnect a disconnected helper when temperature is needed, without another prompt. Unavailable readings are hidden.
- **Per-app volume** (Taskbar & Dock, off by default): scroll over a playing app to adjust it, or click its speaker to mute. The arrow on the mute tile in Controls opens the mixer even without the custom taskbar. **Scroll to switch windows** works independently. With both on, hold Shift while scrolling to switch windows.
- **Switch to headphones automatically** (Live activities, off by default): switch outputs when headphones connect and try to restore the previous device on disconnect. Choosing an output manually cancels restoration. The Bluetooth list shows reported battery levels and links to Windows Settings when the driver cannot connect directly.
- **Activity manager**: when two or more activities are running, expand the island to switch, pin or hide them without stopping them. **Smart scenes** is off by default. Auto prioritizes full-screen slides, games, calls and focus timers, in that order. Meetings hide Windows notification bodies; presentations hide the island and desktop widgets. Your usual preferences return afterwards.
- **Use free screens for notifications** and **Summarize missed alerts after full screen** are off by default. With Windows mirroring enabled, choose a free secondary display for alerts or catch up on missed unread notifications afterwards. Right-click the bell to mute island alerts for 15 minutes, an hour, or until the current app exits.
- **Appearance presets**: save day and night looks and switch by local time. You can override taskbar size, icon proportion and auto-hide for each display. **App progress** shows only states the app reports to Windows.
- **Remember pinned files** is off by default. Pin files with the shelf's pin button, or open a Launchpad folder and choose **Launch all** to start a group of apps. Desktop widgets snap to alignment and equal spacing; hold Alt to bypass snapping. Resting pets follow the pointer and react to device changes and completed tasks.
- **Export settings** and **Import settings** transfer appearance, accessibility and related preferences with a preview before applying. **Performance diagnostics** is off by default. Turn it on to export a timing breakdown for the last 600 frames.

### Bring your tools into the island

- **Music:** control the current Windows media session and optionally fetch lyrics. For NetEase Cloud Music, Glimbar can also read playback details from the desktop player’s local log and queue when Windows does not show the track. See [network requests](PRIVACY.md#network-requests) for metadata and artwork lookups.
- **Capture center:** take screenshots, record your screen, and browse saved captures. Default shortcuts are `Ctrl+Alt+S` and `Ctrl+Alt+Shift+R`.
- **AI agents:** connect Claude Code, Codex, Antigravity, Gemini CLI, GitHub Copilot CLI, Oh My Pi, Pi, Kiki, Kimi Code, Qwen Code, DeepSeek Harness, OpenCode, or ZCode, and add custom agents to show local activity. Connection installs Glimbar's managed hook, local extension, or plugin in the selected tool's configuration; see [Privacy](PRIVACY.md#agents-and-local-integrations).
- **Proxy control:** view connection status, traffic, modes, and node switching for Clash Verge Rev, Clash Party, Clash Nyanpasu, and FlClash in an island card or desktop widget.
- **Phone sharing:** open the generated link or QR code in the phone's browser. File transfer and clipboard sharing are separate controls; clipboard sharing is off by default.

- **Notifications:** optionally mirror Windows notifications onto the island after you grant Glimbar notification access in Windows Settings. Each notification keeps its own identity, updates and removals in place, and can be opened, marked read, snoozed for 10 minutes, or dismissed from the expanded card. Focus Assist, lock screen, fullscreen apps, and hidden windows keep alerts quiet. A hide-body option and a per-app block list are available. An optional **Take over Windows notifications** mode holds Windows' Do Not Disturb on while mirroring, shows each toast on the island, then removes that toast from Windows' notification center and restores the previous Do Not Disturb state when turned off or when Glimbar quits. When a supported chat app (WeChat, QQ, WeCom, Feishu, DingTalk, WhatsApp, Telegram, Discord, Slack, Signal, Messenger, Microsoft Teams, LINE, Viber, Zalo, KakaoTalk, Element) flashes its taskbar button for a new message, the island shows a content-free "new message" alert with the app's real icon; Glimbar never reads those chats. If the app also sends a Windows toast, the toast takes precedence and the flash alert is skipped. Click a WeChat or QQ alert to return to the running client. If Glimbar cannot identify the right window or tray icon, it won’t launch a second copy.
- **System and devices:** plug/unplug power, low battery on Bluetooth and controller peripherals, USB drives, and input-language switches are detected by events and can show a short HUD. Brightness keys and lock keys show their level, external monitors follow DDC brightness, and performance stats now include VRAM, disk activity, per-process top lists, GPU power and fan speed, and an optional per-player audio visualizer that falls back to the system mix.
- **Island behavior:** choose top, left, right, or bottom-above-the-taskbar placement from Settings. With **All monitors** enabled, each screen can follow the global layout or keep its own position and edge. Optional minimal thin strip, OLED pixel shift, configurable hover delays, event-driven topmost recovery, and avoidance of window and browser-tab close buttons are also available.
- **App rules:** rules can match executable path, publisher, window class, and monitor in addition to process name; the most specific matching rule wins.

## Interface previews

These previews combine offscreen renders from the current application code with sample data and a sample desktop wallpaper. The desktop view shows the expanded island, desktop widgets, and the Glimbar taskbar together; the settings view shows the live resting pet preview and appearance controls. Click an image to open the full-resolution PNG.

<p align="center">
  <a href="docs/images/desktop-preview-en.png"><img src="docs/images/desktop-preview-en.png" width="960" alt="Glimbar desktop preview with an expanded island, desktop widgets, and a custom taskbar with tray icons and media controls"></a>
</p>

<p align="center">
  <a href="docs/images/settings-en.png"><img src="docs/images/settings-en.png" width="880" alt="Glimbar English appearance settings with a live resting pet preview"></a>
</p>

## Download and install

### Recommended: installer

Download `Glimbar-1.4.3-win-Setup.exe` from [GitHub Releases](https://github.com/A1mAssist/Glimbar/releases/latest) or the [Gitee mirror](https://gitee.com/A1mAssist/Glimbar/releases). It installs Glimbar for your Windows user and creates Desktop and Start Menu shortcuts. Setup installs the .NET 10 Desktop Runtime first when it is missing. The minimum and recommended validation baseline is **Windows 10 22H2 (build 19045)** or **Windows 11 x64**. Older Windows 10 builds, including the `19041` target-framework baseline, have not been fully validated.

The current builds are unsigned, so Windows SmartScreen may ask for confirmation the first time you run them.

### Portable

Download `Glimbar-1.4.3-win-Portable.zip` from either release host, extract it into its own empty folder (for example `D:\Apps\Glimbar`), and run `Glimbar.exe` there. Keep all files and subfolders together. Portable releases are framework-dependent and require the .NET 10 Desktop Runtime to be installed already; if it is missing, install the runtime or use Setup.

### Updates

Glimbar uses Velopack to check for updates after startup and every few hours, and shows a notice on the island when a new version is available. Open **Settings → About → Updates** to choose the update source — **Automatic** (default), **GitHub**, or **Gitee** — and to check, download, and restart into a newer version. Automatic queries Gitee and GitHub in parallel, uses the newer release (Gitee when the versions match), and falls back to the other source if a download fails. GitHub uses the public release feed directly instead of GitHub's rate-limited REST API; Gitee mirrors stable releases from the verified GitHub assets. Automatic checks can be turned off without disabling manual checks. With **Update automatically** enabled, new versions download in the background and install when you quit Glimbar; otherwise Glimbar downloads only after you choose **Download update** and restarts when you choose **Restart and update**. Each release includes the installer, portable archive, update packages, feed, and checksum list. See the [1.4.3 release notes](docs/release-notes/1.4.3.md).

**Upgrading to 1.4.3:** Open **Settings → About → Updates** or use the island notice. If an earlier copy still holds the installation folder after closing, restart Windows and run `Glimbar-1.4.3-win-Setup.exe`. Your settings stay in `%APPDATA%\Glimbar`.

If you are upgrading from 1.1.5 or earlier with Agents enabled, restart or reload the affected agent hosts (such as Codex or DeepSeek Harness) after the first launch. Glimbar refreshes its managed hooks, including older Codex curl hooks. If 1.0.8 fails to apply an update on exit, run the installer manually once. Versions 1.0.6 and 1.0.7 use the legacy GitHub updater; the update-source selector and dual-source fallback are available starting with 1.0.8.

### Task view and touchpad gestures

Drag a preview to another display or onto one of the six snap layouts at the bottom. **Save workspace** and **Restore workspace** at the top right move only the original windows that are still open. Closed apps are not relaunched. If a display is missing, its windows move to the primary display.

In **Settings → Windows & gestures → Task view & gestures**, the Win+Tab and touchpad switches are independent and off by default. To try the overview without replacing Win+Tab, bind **Open Glimbar task view** under **Keys**. Each display shows its own windows. Pick a preview to switch, use its × to close the window, or press Esc to go back. On compatible Windows 11 builds you can also create, rename, switch and remove desktops, or drag a window onto another desktop. The Windows task view button remains available on all builds.

For a Precision Touchpad, enable **Touchpad gestures**, select three or four fingers, then open Windows touchpad settings. Set only the group you want Glimbar to handle (**Swipes** or **Taps**) to **Nothing**. Disabling one direction is not enough. Glimbar shows who handles each group and never changes the Windows assignments. To return a group to Windows, restore its action there.

By default, swipe up for task view and down to leave it or show the desktop. Swipe sideways with three fingers to switch windows or four to switch desktops. Tap with three fingers for search or four for notifications. You can change all ten actions. Reverse the swipe before lifting to cancel.

### Windows 10 22H2 support and limitations

Windows 10 support is validated on **Windows 10 22H2 (build 19045)**. The desktop project targets `net10.0-windows10.0.19041.0`, but older Windows 10 builds, including build 19041, are not fully validated. On Windows 10, Glimbar applies these fallbacks and has these known limits:

- **Acrylic:** The Acrylic surface is hidden, and saved Acrylic selections resolve to **Black**. Glimbar does not switch to the legacy AccentPolicy blur.
- **Glass capture and recordings:** Window-level borderless capture is disabled on Windows 10 because Windows draws a border around captured windows. To render the background behind Glass, Glimbar uses ordinary screen capture (DXGI Desktop Duplication, with GDI screen copy as fallback) instead of per-window capture. When screen capture is unavailable, the theme falls back to its plain solid tint. Glass and Candy glass can look different in screenshots, recordings, streams, and screen sharing than they do on Windows 11.
- **System tray:** On Windows 10, tray visibility is read from the legacy `TrayNotify\IconStreams` history. That history does not provide a usable icon picture or verified click target, so Glimbar keeps ManagedShell's tray order and does not reconstruct missing tray icons from legacy history.
- **Windows notifications:** mirroring uses the Windows notification listener and works on both Windows 10 22H2 and Windows 11 once notification access is allowed for Glimbar. The first snapshot after startup is only a baseline, so old notifications are not replayed. Taskbar-flash alerts for supported chat apps use the flashing window and its process identity, without notification access or chat content.
- **Multi-monitor Start:** With the custom taskbar on multiple displays, Windows 10 uses Glimbar Start by default so Start opens at the clicked taskbar. If Glimbar Start is turned off, Glimbar falls back to native Windows Start, which opens at Windows' default location (usually the primary display); placing native Windows Start on a secondary display is not supported on Windows 10.

## Build and run

Use the **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** on **Windows 10 22H2 (build 19045) or Windows 11 x64**. These are the minimum and recommended validation baselines; older Windows 10 builds, including the `19041` target-framework baseline, are not fully validated. Dependency restore requires internet access.

From PowerShell:

```powershell
git clone https://github.com/A1mAssist/Glimbar.git
Set-Location Glimbar
$artifacts = Join-Path $env:TEMP 'Glimbar-build'
dotnet build ./Glimbar.sln -c Release --artifacts-path $artifacts
& (Join-Path $artifacts 'bin/Glimbar/release/Glimbar.exe') --settings
```

Keep the complete build output directory together: the application uses native libraries, fonts, and other resources beside the executable. A source build requires the .NET 10 Desktop Runtime; the SDK includes it on the development machine. See the [development guide](docs/DEVELOPMENT.md) for release packaging.

### First launch

1. Complete the welcome screen, then open Settings from the stacked-island icon beside the Windows clock.
2. Choose the island's appearance and widgets. Enable the custom taskbar or additional extensions as needed.
3. Install and run Everything if you want its file results. Its switch is under **Settings → Tools → File search**; other search results remain available without it.

Settings, logs, and feature data are stored locally, primarily in `%APPDATA%\Glimbar`. Some enabled features contact external services or expose a sharing session to the local network. Read the [privacy policy](PRIVACY.md) for destinations, data locations, and controls.

### Uninstall

- **Installed copy:** quit Glimbar from its tray menu, then remove Glimbar in **Windows Settings → Apps → Installed apps**. Uninstall removes the application files, Velopack shortcuts, and a matching startup entry.
- **Portable copy:** disable **Run at startup** if you enabled it, quit Glimbar from its tray menu, then delete the extracted folder.

Saved preferences and feature data remain in `%APPDATA%\Glimbar` after either copy is removed; delete that folder only when you also want to erase them. Captures, phone downloads, exported reports, and agent configuration changes need separate handling, described in [Privacy](PRIVACY.md#removal).

## Development

Glimbar uses **C# 14, .NET 10, WPF, SkiaSharp/HarfBuzz, Direct3D 12, and DirectComposition**. Taskbar and tray integration use ManagedShell. Dependency versions are centralized in [Directory.Packages.props](Directory.Packages.props).

| Start here | Contents |
|---|---|
| [Development guide](docs/DEVELOPMENT.md) | Build, rendering checks, logging, icon export, and publishing. |
| [Architecture map](docs/ARCHITECTURE.md) · 简体中文 | Source ownership, rendering and state flows, settings entry points, and integration boundaries. |
| [Changelog](CHANGELOG.md) | Release history grouped by version, based on the project's commit history. |
| [Contributing](CONTRIBUTING.md) | Reporting issues, proposing changes, localization, and validation. |
| [Privacy policy](PRIVACY.md) | Local data, optional network requests, phone sharing, and agent hooks. |

`src/Glimbar.Core` holds models and shared logic, and `src/Glimbar` contains the Windows application.

## License

Glimbar is licensed under the **[GNU Affero General Public License v3.0](LICENSE), `AGPL-3.0-only`**. Copyright (c) 2026 A1mAssist. Contributions are accepted under the same license.

Bundled components retain their own terms: [Sora](src/Glimbar/Assets/Fonts/OFL-Sora.txt), [IBM Plex Mono](src/Glimbar/Assets/Fonts/OFL-IBMPlexMono.txt), [Remix Icon](src/Glimbar/Assets/Fonts/RemixIcon-License.txt), and the [Everything SDK](src/Glimbar/Assets/Everything/License.txt). Packages also include [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and the [licenses](licenses) directory, covering ManagedShell (Apache-2.0), MIT-licensed libraries such as Velopack, NAudio, QRCoder, SkiaSharp and HarfBuzzSharp, and the .NET Runtime notices.

<p align="center">Made with ❤ in C# by <a href="https://github.com/A1mAssist">A1mAssist</a>.</p>

## AI Usage

<p align="center">
  <img src="docs/images/ai-usage-dark.svg" width="560" alt="AI usage: $2,425.01* (* if billed at full API rate)">
</p>
