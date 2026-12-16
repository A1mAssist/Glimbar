# Privacy policy

[简体中文](PRIVACY.zh-CN.md) · English

Last updated: December 16, 2026.

Glimbar is maintained by [A1mAssist](https://github.com/A1mAssist). It processes desktop information to display the island, taskbar, widgets, and selected integrations. There is no Glimbar account or cloud-sync service. Settings and history are stored locally; online features make the requests described below. Application logs and diagnostic reports are not automatically uploaded to the maintainer.

## Data processed on your computer

| Data | Use and handling |
|---|---|
| Media sessions | Read the current player, title, artist, artwork, timeline, and playback state to display and control music. Optional lyrics requests send track metadata to LRCLIB. |
| Windows and apps | Read running windows, titles, executable paths, app icons, Start entries, tray state, and input language for taskbar, search, previews, and keyboard indicators. |
| Notifications | Read notification content when the Windows notification listener is available and authorized. Local integrations can also submit notices. |
| Clipboard and files | Clipboard history can store copied text, file references, and images. The file shelf and search process selected paths and file metadata. Everything queries use the installed local Everything application. |
| Widgets and settings | Save preferences, notes, to-dos, timers, configured locations, web addresses, and integration settings. Some settings can contain service tokens or private URLs. |
| Screen, camera, and audio | Selected capture, preview, wallpaper, audio-visualization, microphone, or camera features process their input for that feature. Saved captures remain in the selected output location unless you share them. |
| Agent events | Process hook payloads such as session IDs, working directories, tool activity, and transcript paths. Agent details can read local transcript excerpts. |
| Logs and crash data | Keep diagnostic information locally. Error details can include application titles, paths, account names within paths, and integration context. |

## Local data locations

Unpackaged builds primarily use `%APPDATA%\Glimbar`:

| Location | Contents |
|---|---|
| `settings.json` | Preferences and configured integrations. |
| `glimbar.log`, `glimbar.log.old`, `crashes/` | Local logs and crash data. |
| `clipboard.dat`, `clipboard-images/` | Clipboard history and saved PNG images. Text history is protected with Windows DPAPI; the image files are stored separately. |
| `webplayer/`, `webplayer-page/`, `extensions/` | WebView2 profile data, generated player resources, and installed browser-extension files. The web profile can include cookies and login state. |
| `webicons/`, `start-pins.json`, safety-state files | Cached site icons, launcher pins, and recovery state. |

The development override `GLIMBAR_WEBPLAYER_DATA` can move the web profile. Windows package identity can redirect roaming data; packaged logs can appear under `%LOCALAPPDATA%\Packages\<package family>\LocalCache\Roaming\Glimbar`.

Other default locations are:

- Phone uploads: `%USERPROFILE%\Downloads\Glimbar`.
- Screenshots: the Windows Pictures known folder, under `Screenshots`.
- Recordings: the Windows Videos known folder, under `Glimbar`.
- Exported diagnostics: `Glimbar-report-YYYYMMDD-HHmm.zip` on the desktop.

Windows known folders may be redirected, for example to OneDrive. Agent hook files live in the relevant agent's own configuration directory.

## Network requests

Providers receive the information needed for the selected feature, as well as ordinary connection metadata such as your IP address. Websites loaded in WebView2 and installed browser extensions follow their own data-handling rules.

| Feature | Destination and request data | Control |
|---|---|---|
| Weather and location lookup | Open-Meteo forecast, air-quality, and geocoding services receive the configured place or coordinates. Automatic location uses Windows location access; reverse geocoding can send coordinates to Windows Maps services, BigDataCloud, or OpenStreetMap Nominatim. | Select a location or use automatic location when permitted; disable weather features to stop their background refresh. |
| Lyrics | `lrclib.net` receives title, artist, album, and duration to find matching lyrics. | Disable lyrics when you do not want these requests. |
| Price and currency widgets | CoinGecko, Yahoo Finance, and Frankfurter receive the selected assets, symbols, or currency pairs. | Disable the corresponding widgets or extensions. |
| Streaming tools | Twitch and YouTube receive configured channel/live-chat requests. OBS control connects to your configured WebSocket endpoint. | Disconnect or disable the streaming integration. |
| Calendars, site checks, and site icons | Configured subscription and website hosts receive requests for their feeds, availability, or icons. | Remove the configured sources or disable the feature. |
| Web workspace and web search | The pages you open receive normal browser requests. Launcher web searches open Google with your query. | Choose whether to open a site or submit a web search; manage browser extensions and site sessions separately. |

This development version has no configured automatic application-update feed. Links to GitHub, support pages, or provider sites open in the browser when selected.

## Phone sharing

Starting phone sharing opens an HTTP listener on the computer's network interfaces using a session port and a random token in the sharing URL. A phone on the same reachable network can use that link or QR code in a browser. No companion phone application is needed.

File transfer and clipboard sharing are independent. **Clipboard sharing is off by default.** Enabling it makes the shared clipboard content available through that session. Treat the complete URL and QR code as access credentials and stop sharing when finished. The local HTTP connection does not use TLS encryption; use it on a network you trust. Files received by the computer are saved locally.

## Agents and local integrations

The notification and agent receiver listens on **`127.0.0.1:47823`** by default, with a configurable port. It is a loopback endpoint for software on the same computer; agent reception and other local integration actions have separate settings. Requests carrying browser Origin or Fetch metadata are rejected.

The settings page offers Claude Code, Codex, Antigravity, and named custom agents. Connecting a built-in agent installs Glimbar hook entries in that tool's configuration and preserves an existing file with the `.glimbar-backup` suffix. Disconnecting removes the generated entries. See the [architecture map](docs/ARCHITECTURE.md#ai-智能体与-hermes-配置) for the paths. Hook payloads and transcript previews are processed locally by Glimbar; the connected agent's own service requests remain governed by that tool.

## Diagnostics and sharing

**Save report** creates a local ZIP containing recent application logs and available surface-safety state. The export applies the project's text redaction, but you should still review the files before sharing them. Local crash dumps are separate files and can contain process data.

Exporting does not upload the ZIP. A public GitHub issue makes anything you attach public. Shared files, screenshots, clipboard contents, and copied diagnostic text are disclosed to the recipient you choose.

## Removal

Disable startup, disconnect configured agents while Glimbar is still available, stop sharing, and quit from the tray before removing a local build. Disconnecting agents removes generated hooks; inspect any retained `.glimbar-backup` files separately.

Deleting `%APPDATA%\Glimbar` after exit erases the application's saved preferences, history, web sessions, and caches in that folder. Captures, downloads, reports, an overridden web profile, and external agent files remain in their own locations. Remove those separately only if you no longer need them.

For questions about data handling, contact [A1mAssist](https://github.com/A1mAssist). Use a public issue only for information you intend to publish. Update this policy whenever a change alters data storage or network behavior.
