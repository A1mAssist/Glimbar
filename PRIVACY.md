# Privacy policy

[简体中文](PRIVACY.zh-CN.md) · English

Last updated: January 2, 2027.

Glimbar is maintained by [A1mAssist](https://github.com/A1mAssist). It processes desktop information to display the island, taskbar, widgets, and selected integrations. There is no Glimbar account or cloud-sync service. Settings and history are stored locally; online features make the requests described below. Application logs and diagnostic reports are not automatically uploaded to the maintainer.

## Data processed on your computer

| Data | Use and handling |
|---|---|
| Media sessions | Read the current player, title, artist, artwork, timeline, and playback state to display and control music. Optional lyrics requests send track metadata to LRCLIB. |
| NetEase Cloud Music | While the desktop player is running, Glimbar reads its local playback log and, when needed, its play queue to identify the current track and playback state. These files stay on your computer. |
| Windows and apps | Read running windows, titles, executable paths, app icons, Start entries, tray state, and input language for taskbar, search, previews, and keyboard indicators. |
| Audio controls and Bluetooth | The optional mixer uses active playback sessions, app identities, volume and mute state, not audio recordings. Bluetooth controls read paired devices, connection state and available battery levels. Automatic headphone switching is opt-in and remembers the previous output in memory. |
| Task view and gestures | Task view uses local window previews and desktop names. It changes virtual desktops or moves windows only on your command. When gestures are enabled, Glimbar processes touchpad contacts in memory and checks Windows gesture assignments to avoid conflicts. It saves your mappings, not raw touch data or task view images. |
| Launchpad | Searches your local app list and processes the blurred desktop background in memory. Glimbar does not save search terms or desktop images from Launchpad. Turn it off in Settings → Launchpad. |
| Notifications | Windows notification mirroring is opt-in: Glimbar asks for notification access, and reads app identity, title, body, and timestamps only after you allow it. Ordinary mirroring uses memory. Optional takeover mode encrypts handled notifications with Windows DPAPI for the current user, keeping at most 100 records for 7 days. Notification text is not written to logs or settings, or sent anywhere. You can hide bodies, block apps, and clear saved notifications. Taskbar-flash alerts use the flashing window and its process identity to return you to the running app; they do not read chat content. Local integrations can also submit notices. |
| Clipboard and files | Clipboard history is off on new installations and starts capturing only after you turn it on. It can store copied text, file references, and images. Turning it off pauses new captures without deleting saved items; use Clear clipboard history to remove them. The file shelf and search process selected paths and file metadata. Everything queries use the installed local Everything application. |
| Widgets and settings | Save preferences, notes, to-dos, timers, manually chosen locations, web addresses, and integration settings. Automatic location coordinates are kept in memory for the current run and are not written to settings. Some settings can contain service tokens or private URLs. |
| Screen, camera, and audio | Selected capture, preview, wallpaper, audio-visualization, microphone, or camera features process their input for that feature. Saved captures remain in the selected output location unless you share them. |
| Agent events | Process hook payloads such as session IDs, working directories, tool activity, and transcript paths. Agent details can read local transcript excerpts. |
| Logs and crash data | Keep diagnostic information locally. Error details can include application titles, paths, account names within paths, and integration context. |

## Local data locations

Unpackaged builds primarily use `%APPDATA%\Glimbar`:

| Location | Contents |
|---|---|
| `settings.json` | Preferences and configured integrations. Editing the Launchpad layout saves app paths or IDs, their order, and folder names. |
| Optional entries in `settings.json` | Saving a workspace stores window handles, process IDs and start times, display IDs, scale, bounds and window states, not titles or previews. Remembering pinned shelf files stores paths, not copies. Switching it off clears the saved list. Per-display taskbar overrides use display IDs. |
| `glimbar.log`, `glimbar.log.old`, `crashes/` | Local logs and crash data. |
| `clipboard.dat`, `clipboard-images/` | Clipboard history and saved PNG images. Text history is protected with Windows DPAPI; the image files are stored separately. |
| `webicons/`, `start-pins.json`, safety-state files | Cached site icons, launcher pins, and recovery state. |

Windows package identity can redirect roaming data; packaged logs can appear under `%LOCALAPPDATA%\Packages\<package family>\LocalCache\Roaming\Glimbar`.

Velopack-managed copies keep their program files and downloaded update packages under `%LOCALAPPDATA%\Glimbar`; portable copies keep program and update state inside the extracted folder. Preferences and feature data remain in `%APPDATA%\Glimbar`.

Other default locations are:

- Phone uploads: `%USERPROFILE%\Downloads\Glimbar`.
- Screenshots: the Windows Pictures known folder, under `Screenshots`.
- Recordings: the Windows Videos known folder, under `Glimbar`.
- Exported diagnostics: `Glimbar-report-YYYYMMDD-HHmm.zip` on the desktop.

Windows known folders may be redirected, for example to OneDrive. Agent hook files live in the relevant agent's own configuration directory.

## Network requests

Providers receive the information needed for the selected feature, as well as ordinary connection metadata such as your IP address.

| Feature | Destination and request data | Control |
|---|---|---|
| Weather and location lookup | When a weather-related widget is enabled and Place is left empty, Glimbar gets this PC's coordinates through Windows location services and caches them for the current run. Open-Meteo forecast, air-quality, and geocoding services receive the chosen place or coordinates. Reverse geocoding can send coordinates to Windows Maps services, BigDataCloud, or OpenStreetMap Nominatim. | Pick a city in Settings to override automatic location; disable all weather-related widgets to stop location lookup and background refresh. If Windows location is off, pick a city manually. |
| Lyrics | `lrclib.net` receives title, artist, album, and duration to find matching lyrics. | Disable lyrics when you do not want these requests. |
| NetEase Cloud Music | When local track details are incomplete, Glimbar can send the song ID to `music.163.com`. It requests cover images from `music.126.net` or its subdomains. | These lookups are independent of lyrics. Quit the NetEase desktop player to stop tracking its playback. |
| Price and currency widgets | CoinGecko, Yahoo Finance, and Frankfurter receive the selected assets, symbols, or currency pairs. | Disable the corresponding widgets or extensions. |
| Calendars, site checks, and site icons | Configured subscription and website hosts receive requests for their feeds, availability, or icons. | Remove the configured sources or disable the feature. |
| Application updates | Installed and portable copies check public release feeds through Velopack according to the selected update source: **Automatic** (default), **GitHub**, or **Gitee**. Automatic mode contacts Gitee and GitHub in parallel and falls back to the other source if a download fails. GitHub and Gitee receive the current application version, update channel, and ordinary connection metadata; release feeds and notes are public. When **Update automatically** is off, an update package is downloaded only after you confirm it; otherwise it downloads in the background. | Installed and portable copies check once after startup and every few hours. You can choose the update source and check, download, or ignore updates in **Settings → About → Updates**. |

Links to GitHub, support pages, or provider sites open in the browser when selected.

## Phone sharing

Starting phone sharing opens an HTTP listener on the computer's network interfaces using a session port and a random token in the sharing URL. A phone on the same reachable network can use that link or QR code in a browser. No companion phone application is needed.

File transfer and clipboard sharing are independent. **Clipboard sharing is off by default.** Enabling it makes the shared clipboard content available through that session. Treat the complete URL and QR code as access credentials and stop sharing when finished. The local HTTP connection does not use TLS encryption; use it on a network you trust. Files received by the computer are saved locally.

## Agents and local integrations

The notification and agent receiver listens on **`127.0.0.1:47823`** by default, with a configurable port. It is a loopback endpoint for software on the same computer; agent reception and other local integration actions have separate settings. Requests carrying browser Origin or Fetch metadata are rejected.

The settings page offers Claude Code, Codex, Antigravity, Gemini CLI, GitHub Copilot CLI, Oh My Pi, Pi, Kiki, Kimi Code, Qwen Code, DeepSeek Harness, OpenCode, ZCode, and named custom agents. Connecting a built-in agent installs only Glimbar's managed hook, local extension, or plugin in that tool's configuration and preserves an existing file with the `.glimbar-backup` suffix when it changes one. Disconnecting removes the generated entries or managed bridge file. See the [architecture map](docs/ARCHITECTURE.md#ai-智能体配置) for the paths. Hook payloads and any available transcript previews are processed locally by Glimbar; the connected agent's own service requests remain governed by that tool.

## Diagnostics and sharing

**CPU temperature** is off by default. The optional helper reads CPU sensors locally through [PawnIO](https://pawnio.eu/), installed separately. Only the helper requests administrator access. Choose **Ask each time** for a prompt at each launch, or **Automatic** to authorize a per-user Windows task and a protected copy of the helper in Program Files. Glimbar runs the task at startup, including at sign-in. If the helper disconnects, Glimbar can run the same task again when a temperature reading is needed. It never reinstalls the task without confirmation. Switching away from Automatic removes the task and its copy after confirmation. The driver stays installed. Readings stay on this PC.

**Performance diagnostics** keeps up to 600 recent island frame timings in memory while enabled. Turning it off clears the samples. Export writes a JSON file to the desktop with timing statistics and slow-frame breakdowns, not screen contents, window titles, pointer coordinates or logs.

**Export settings** writes only selected appearance, accessibility, timing and display preferences to the JSON file you choose. It excludes credentials, access permissions, file paths, workspaces, personal content and the online lyrics switch. Import shows the changes before confirmation and keeps a local backup.

**Save report** creates a local ZIP containing recent application logs and available surface-safety state. The export applies the project's text redaction, but you should still review the files before sharing them. Local crash dumps are separate files and can contain process data.

Exporting does not upload the ZIP. A public GitHub issue makes anything you attach public. Shared files, screenshots, clipboard contents, and copied diagnostic text are disclosed to the recipient you choose.

## Removal

Disable startup, disconnect configured agents while Glimbar is still available, stop sharing, and quit from the tray before removing Glimbar. Disconnecting agents removes generated hooks; inspect any retained `.glimbar-backup` files separately.

- **Installed copy:** remove Glimbar in **Windows Settings → Apps → Installed apps**. Uninstall removes the application and update files under `%LOCALAPPDATA%\Glimbar`, Velopack shortcuts, and its matching startup entry. Saved preferences and feature data in `%APPDATA%\Glimbar` remain.
- **Portable copy:** delete the extracted folder after quitting. This removes the program and Velopack's portable state; saved preferences and feature data in `%APPDATA%\Glimbar` remain.

Deleting `%APPDATA%\Glimbar` after exit erases the application's saved preferences, history, web sessions, and caches in that folder. Captures, downloads, reports, an overridden web profile, and external agent files remain in their own locations. Remove those separately only if you no longer need them.

The encrypted takeover notification history is separate: clear it from Glimbar's notification center, or delete `%LOCALAPPDATA%/Glimbar/notification-history.dat` after quitting. Deleting a portable program folder or the roaming data folder does not remove this file.

For questions about data handling, contact [A1mAssist](https://github.com/A1mAssist). Use a public issue only for information you intend to publish. Update this policy whenever a change alters data storage or network behavior.

## Windows 10 taskbar cards

The island, taskbar card and bell share the authorized Windows notification feed. Change signals trigger refreshes with periodic checks as a fallback; notification database contents are not read. Startup establishes a baseline without replaying old notifications. Later updates and retractions apply in place. Clicking asks the app to open; clearing a Windows notification also removes its Windows original. Marking read clears Glimbar's own unread dot, not the notification itself. The card and badge use one combined snapshot of available Windows and local notifications; the badge counts records, not unread messages or collapsed app groups. Opening the card clears only the highlight.

Without takeover, Glimbar does not suppress Windows banners or persist Windows notification text. Optional **Take over Windows notifications** uses Windows Do Not Disturb and saves each handled notification before removing its Windows original. The current user's DPAPI-encrypted history is stored in `%LOCALAPPDATA%/Glimbar/notification-history.dat`, with at most 100 records from the last 7 days. Saved copies survive restart or turning mirroring off and can be cleared from the notification card. The island's smaller in-memory delivery queue is separate from this history. No notification text is uploaded.

Glimbar journals the original Do Not Disturb profile in its roaming data directory before changing it. Normal shutdown restores that profile; after an abnormal exit, the next start attempts recovery. A later manual profile change takes precedence, so Glimbar does not overwrite it or continuously force Do Not Disturb back on. You can revoke notification access in Windows Settings; saved Windows history is hidden while access is unavailable.

Opening the clock requests read-only access to the selected day's Windows appointments and displays any matching entries already available from the configured calendar subscription. Windows can deny access.

The control center queries nearby Wi-Fi networks, output devices, radio state and brightness locally. Windows handles credentials for new protected networks. These queries do not persist appointments or network lists or send them to an external service. The optional encrypted notification history described above is stored separately.
