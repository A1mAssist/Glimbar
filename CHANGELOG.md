# Changelog

All notable changes to Glimbar are recorded here. Each published version also has a release note under [`docs/release-notes`](docs/release-notes).

## [Unreleased]

## [1.4.7] - 2027-01-02

### Changed

- Taskbar and menu bar panels reuse their hidden native window and glass backdrop between openings instead of rebuilding them. Closed panels release their content, timers and subscriptions; animation frames use actual elapsed time without changing the spring or visual effects.

### Fixed

- Panel tooltips follow the current theme and wrap long text instead of falling back to the stock WPF popup.
- The notification center gear opens Glimbar notification settings. The Do not disturb row keeps only its label and switch; takeover and unavailable-state explanations appear in tooltips instead of permanent links.
- Local notifications display their supplied app icons in both grouped and individual rows.
- PNG-backed notification icons are decoded before drawing instead of disappearing. Shared icon conversion also normalizes colour channels and transparency for notification cards and task view.
- Monochrome tray icons preserve circular badge outlines instead of mistaking them for rectangular backgrounds.
- The notification center and bell count the same Windows and local records. Read records remain in history, and clearing all includes older Windows records beyond the visible viewport.
- Notification takeover saves a user-encrypted copy before removing the Windows original. History survives restart or disabling mirroring, stays within 100 records and 7 days, and cannot reappear after a successful clear. Failed saves leave the Windows original intact.
- Do not disturb takeover journals the previous Windows profile, recovers after an interrupted session, and respects later manual profile changes instead of continuously forcing it back on.

## [1.4.6] - 2027-01-01

### Fixed

- The menu bar restores its reserved screen space after work-area changes or an Explorer restart, preventing maximized windows and their close buttons from being covered.
- If Windows refuses or times out reserving the menu bar's space, the bar stays hidden until a retry succeeds. Closing or disabling a bar cancels its stale queued reservations.
- Temporary Start-menu work areas preserve other bars' reserved edges, and late position callbacks cannot reclaim a taskbar's space after it has been released.
- AppBar position relays no longer block tray handling indefinitely when Explorer stops responding. Timed-out relays retain their buffers safely until the pending send finishes.

## [1.4.5] - 2027-01-01

### Added

- The first time you open Settings after an update, Glimbar shows what changed. Revisit this and earlier releases offline in **Settings → About → Updates → Changelog**.
- The notification center groups messages by app. Clear one group at a time or toggle Windows Do not disturb directly from the panel.
- Choose a clear, glass or acrylic Dock background independently of the taskbar. In menu bar mode, you can also give Launchpad its own Dock button.

### Changed

- Long messages fold after three lines and stay expanded through refreshes. The bell badge updates while the panel is open. Hover to see the full count.
- Volume and brightness controls take priority over keyboard hints. Interrupted notifications resume after you finish adjusting the controls.
- The desktop menu asks for confirmation before restarting or shutting down Windows.
- Glass backgrounds skip redundant GPU readbacks. Taskbar icons, window previews and animated island labels take less work to draw.

### Fixed

- Launchpad waits for the desktop background before showing the grid and no longer closes on a brief focus change when opened from the desktop menu.
- Fixed a GPU sensor initialization failure on graphics adapters with 4 GiB or more of video memory.

## [1.4.4] - 2026-12-30

### Changed

- The notification center keeps **Clear all** visible and disables it when the list is empty. Scrolling through long histories is smoother, especially when reversing direction.
- Notification titles, messages and Settings labels now display emoji in colour. The heart on the About page is red.
- Taskbar and menu bar panels animate more smoothly. Wi-Fi and mixer controls stay in place during background refreshes.

### Fixed

- The battery panel icon now shows the actual charge level and updates when you plug or unplug the device, even if the percentage stays the same.

## [1.4.3] - 2026-12-30

### Added

- **Compact Dock** folds all tray icons into one button while keeping apps on the taskbar.
- **Transparent menu bar** hides the top bar background and blur without changing dropdown appearance.

### Fixed

- Taskbar Peek preserves more detail when enlarging a window preview.
- The notification center opens and scrolls more smoothly with a long history.
- The taskbar sound panel shows output device names directly, so outputs with the same label are easier to tell apart.

## [1.4.2] - 2026-12-29

### Changed

- CPU temperature now uses optional PawnIO sensor readings instead of Windows thermal zones. Choose **Ask each time** or **Automatic** under Performance monitoring → Hardware monitoring. Off by default; CPU usage and GPU readings need no helper.
- Performance monitoring samples only the metrics needed by visible views. In Automatic mode, the temperature helper reconnects on demand without another permission prompt.
- Settings switch to a dropdown when a row of options would overflow. The About card gives the title and description more room at the minimum window width.

### Fixed

- Island banners no longer intercept the mouse when they appear under a stationary pointer or during a drag. Move the pointer over a banner to pause, scroll or click it.
- The custom Alt+Tab switcher preserves preview proportions across window states and shows its animation reliably when held, even after the desktop has been idle or a game is in the background.

## [1.4.1] - 2026-12-28

### Added

- Choose Glimbar or Windows panels for the taskbar status area. Set how many tray icons stay in the menu bar and choose original colours or matching monochrome icons.
- Open quick actions or Wi-Fi on demand in Control Center. Dismiss individual or all visible notifications from the bell panel.
- Choose separately whether island notification banners appear in games.

### Fixed

- Hide duplicate island banners from the foreground chat app without removing them from notification history. Hide notification screen routing on single-display setups.
- Keep the performance strip visible in borderless fullscreen games and allow it to appear in exclusive fullscreen when Windows and the game permit overlays.
- Drop tray icons where the mouse button is released and make rapid taskbar clicks more reliable. Volume keys no longer change DDC/CI monitor brightness.
- Open glass panels without waiting on a slow backdrop and preserve enclosed highlights in monochrome tray icons on dark glass.

## [1.4.0] - 2026-12-27

### Added

- An optional top menu bar with the active app, system tray, input picker, clock and anchored controls. Use it alongside the Windows taskbar in Smart, Compact or Custom mode, or pair it with an app-only Glimbar Dock.
- A dedicated Menu Bar settings page with a live preview, status icon visibility, date and battery options, and automatic, light or dark dropdowns.

### Changed

- The menu bar adjusts contrast to the wallpaper. Dropdowns share a glass backdrop when switching between controls.
- Settings are grouped by desktop feature. The Launchpad preview uses system icons and follows the selected appearance.

### Fixed

- Island notification banners pause on hover and keep a stable click target. The activity manager only appears for multiple running activities.
- The secondary island tucks behind the main island in one motion. Input switch prompts fit their text and available screen width.
- The quiet-hours bell keeps its spacing next to the battery at fractional display scales.

## [1.3.0] - 2026-12-26

### Added

- Independent per-app volume and window cycling switches. Use the speaker badge to mute, the wheel for volume, and Shift+wheel to cycle windows when both switches are enabled. Controls also has a mixer, Bluetooth device actions and optional headphone routing.
- An activity manager for pinning, switching and hiding island activities, plus opt-in scenes for work, games, meetings and presentations. Day and night appearance presets can switch on a local schedule.
- Optional full-screen notification summaries, routing to free displays and temporary muting from the bell. Windows mirroring can use change signals with periodic fallback checks.
- Per-display taskbar scaling, icon proportion and auto-hide, plus a switch for reported app progress. Task view supports cross-display drops, six snap layouts and saving and restoring still-open windows.
- Launchpad folder group launch, desktop widget alignment and equal spacing, new pet reactions and optional persistence for pinned shelf files.
- Bilingual settings search, reviewed preference transfer and optional local frame timing reports.
- Volume and brightness feedback can appear over a full-screen app without opening the rest of the island.

### Changed

- The compact agent island now sizes itself to the visible content and active sessions.
- Reuse Launchpad pages, search tiles, taskbar icons and window thumbnails. Coalesce media refreshes and publish track information without waiting for artwork.
- Defer nonessential startup work, release unused watchers and refresh display and audio state after resume. Static panels no longer redraw for every activity on another display.
- Reuse glass shader parameters and Christmas rendering resources, release seasonal caches when switching themes, and preserve captured acrylic backgrounds under their tint.

### Fixed

- Clicking a chat flash alert returns to its source window. WeChat and QQ notifications use the running window or its verified tray callback instead of launching another client.
- Glass tint follows the slider, and native blur follows the moving outlines of both the main and companion islands.

## [1.2.0] - 2026-12-24

### Added

- **Live taskbar preview in Settings.** The Taskbar page now mirrors the Dock effect, island/notch style, edge, size, theme, tray, media, focus timer, clock seconds, input language, and Launchpad controls as they change, with a looping Dock magnification preview.
- **Native Windows glass backdrops.** On Windows 11, Glass surfaces for the island and custom taskbar are drawn over a live Windows blurred underlay instead of replaying captured screen frames. The backdrop follows the exact rounded, notched, companion-island, and Dock-swell contours. Windows 10 keeps the screen-capture fallback.

### Changed

- Monitor selection and per-monitor layout controls are hidden on single-display systems.

### Fixed

- Horizontal touchpad swipes no longer drop when fingers move unevenly, and multi-window ring switching follows the swipe across cards and commits to the settled card.
- When Windows closes apps for servicing, Glimbar exits cleanly and registers to restart after servicing.
- Native glass backdrops no longer extend beyond the island or taskbar outline, including notch, companion-island, and Dock-swell shapes.

## [1.1.9] - 2026-12-24

### Changed

- Taskbar Dock magnification now uses a matching high-resolution icon from the app executable instead of enlarging the 24–36 px tray picture. Icons carrying live status badges keep the real tray picture, and remaining icons use a smoother single-pass upscale.
- Brightness and volume HUDs now show a numeric percentage in both horizontal and vertical capsules. Horizontal and side HUDs were widened slightly to fit the readout.
- Launchpad gains a Settings → Launchpad → Icon size slider (70–130%) that scales app icons and labels together. Paging follows touchpad movement directly and settles with a spring, while the glass backdrop copy pauses during swipes.

### Fixed

- Re-watching the guided tour from Settings no longer makes the island flash behind the tour; tour visibility is applied together with the island placement update.
- A restored tray icon only becomes a live icon when the app sends an add or modify message carrying an actual icon image. Tooltip and version-only updates no longer replace the restored snapshot or feed it into the live icon cache.
- Restoring a missing tray icon keeps the last real live picture when one is available, and the high-resolution dock icons are never written back over that recovery cache.

## [1.1.8] - 2026-12-23

### Added

- The guided tour now showcases Launchpad and Task View in dedicated animated scenes, using installed app icons where available, while the welcome wizard stays at its original three pages.

### Fixed

- Notification settings now enable, dim, and reset takeover and body-hiding controls with notification access, mirroring, and Focus Assist state. Blocked-app lists only show installed or running apps, including saved blocks when the app returns.
- Codex hooks configured with the shorter one-second timeout are recognized as Glimbar-managed hooks, updated in place when the port changes, and removed without duplicates.
- Unavailable settings rows now disable the whole row instead of leaving a dim but clickable control.

## [1.1.7] - 2026-12-23

### Added

- Full-screen Launchpad with a dedicated Settings page, paged app grid, keyboard navigation, search by name or pinyin initials, and drag-and-drop folders. Use **Add app** to find an installed app or enter a file path. The default shortcut is `Ctrl+Alt+Space`, unless another Glimbar action already uses it.
- Optional Task View with per-monitor window previews and a shortcut independent of Win+Tab. Compatible Windows 11 builds also support managing virtual desktops and dragging windows between them.
- Configurable three- and four-finger swipes and taps on Precision Touchpads. The settings page shows whether Windows or Glimbar handles each group. Win+Tab replacement and gestures are separate and off by default.
- NetEase Cloud Music playback detection from the desktop player's local log and queue, with track details, artwork, play/pause and track switching even when Windows has no usable media session.

### Changed

- Launchpad follows horizontal scrolling and responds immediately when scrolling reverses. Search reuses indexed names, matching tiles and pending icon loads.
- Reduced taskbar redraws, icon conversion work and repeated notification checks. Optimized Start search and wallpaper crop detection.
- The system stats widget now shows three rows. Click it for hardware details. Taskbar context menus use icons that reflect the current action.
- Agent island outlines follow avatar colors. Volume and brightness indicators animate as their levels change.

### Fixed

- Taskbar Peek uses a non-activating overlay instead of making other apps topmost. Only the thumbnail image triggers Peek, not its border or playback controls.
- The taskbar shortcut hook ignores injected keystrokes so it does not intercept shortcuts synthesized by gesture handlers.
- After cleanup, the desktop app now uses the same direct exit as an update, preventing a late shutdown hang from leaving the app and its taskbar guard running.

## [1.1.6] - 2026-12-21

### Added

- Opt-in Windows notification mirroring on the island: one shared, permission-gated listener feeds the island notices, the Win10 taskbar card, and the bell badge. Notifications keep a stable identity, update and retract in place, open their app on click, and can be marked read, snoozed for 10 minutes, or removed (which also clears them from Windows). Focus Assist, lock screen, fullscreen apps, and hidden windows keep alerts quiet; bodies can be hidden and apps blocked individually. Mirrored notices show the app's real icon (falling back to the message glyph when no icon can be resolved). An optional **Take over Windows notifications** mode holds Windows' Do Not Disturb on while mirroring, shows each new toast on the island, then removes that toast from Windows' notification center and restores the previous Do Not Disturb profile when turned off or when Glimbar quits.
- Content-free "new message" island alerts when a supported chat app flashes its taskbar button (WeChat, WeCom, Feishu, DingTalk, WhatsApp, Telegram, Discord, Slack, Signal, Messenger, Microsoft Teams, LINE, Viber, Zalo, KakaoTalk, Element); no chat content is read and the alert uses the app's real icon. When the same app also sends a mirrored Windows toast, the richer toast takes precedence and the flash-only alert is suppressed. Deduplication is event-driven: a pending flash alert is cancelled as soon as the matching Windows toast arrives.
- Independent **New message alerts** toggle; it only reads the taskbar flashing state and works without Windows notification access.
- Event-driven power plug/unplug, low-battery HUD for Bluetooth and controller peripherals, USB attach/remove HUD, input-language switch capsule, brightness-key and lock-key HUDs, DDC brightness follow-up for external monitors.
- Performance stats for VRAM, disk activity, per-process top lists, GPU power and fan speed, honest "unavailable" states, and an optional per-player audio-spectrum target with automatic fallback to the system mix.
- Bottom island placement sits above the taskbar.
- Per-monitor island placements: with **All monitors** enabled, each screen can follow the global layout or keep its own position and edge; the override survives monitor reconnect.
- Always-minimal thin strip, OLED pixel shift, separately configurable hover delays, window and browser-tab close-button avoidance, and event-driven topmost recovery.
- Expanded app rules matching executable path, publisher, window class, and monitor, with the most specific rule winning and a match-details editor.

### Changed

- Display changes reuse existing island windows in place instead of recreating them, preserving expanded state, pet sessions, and glass capture.
- Notification delivery goes through one queue and rate limiter; stacked HUD indicators are used for consecutive notices, and new arrivals no longer scroll the notification list back to the top.
- Glass capture is clipped to the island while the pointer is actually inside it and retries with backoff instead of disabling itself for the session.
- Windows 10 falls back to a working acrylic surface for island glass, and peripheral battery entries stay visible as stale when devices disconnect.
- Windows notifications and new-message alerts now have their own **Notifications** page in Settings; island placement settings are split into Placement, Visibility, and Hover & motion sections, with clearer descriptions for the new options.
- Input-switch HUDs show the input method name alongside a neutral Chinese/English mode glyph, center the text, and use the neutral foreground instead of accent-colored badge text. The capsule appears only while the taskbar is off screen, and the island keyline stays neutral for the HUD's lifetime.
- Balanced microphone and input-switch HUD spacing and alignment.
- Updated Kiki to the official paper-crane brand mark.
- Recalibrated agent avatar colors and made working-agent island keylines use the active theme accent.
- Windows notification mirroring ignores desktop toasts from an app already reporting through a connected Glimbar agent bridge, avoiding duplicate agent-completion alerts.

### Fixed

- Battery and controller sampling backs off when the battery panel is hidden or the session is locked, and controller sampling runs at lower priority.
- Radio failures are logged instead of silently hiding the Bluetooth button, and the FPS permission requirement is explained where it is needed.
- Razer Blade laptop keyboard interfaces are no longer mistaken for low-battery peripherals, so the laptop no longer pops a "Razer Blade · 0%" alert at startup; its battery stays on Windows power status. One-off low readings from real peripherals are also ignored until a second sample confirms them.
- Dismissing a HUD over compact media no longer briefly reveals another compact state during the exit animation.
- Prevented the input-switch HUD from showing the Chinese layout name without its Chinese/English mode indicator while Windows is still reporting the new mode.
- Recognized and upgraded previously installed managed Codex curl hooks in place, while leaving custom hooks untouched; newly written Codex hooks now exit cleanly when the local endpoint is offline.
- Glimbar now remembers pictures from live tray icon updates and prefers them over Windows' saved history when restoring a missing tray icon. Once an app has shown its active icon, later recovery keeps it instead of reverting to an old snapshot such as QQ's gray logged-out penguin.
- Rejected mostly blank taskbar preview captures, including black client areas with only frame highlights drawn, so a stale empty thumbnail is no longer cached.
- Corrected Start menu shortcut path handling and pinned-app labels.

## [1.1.5] - 2026-12-20

### Changed

- Media track changes now publish the new title, artist, playback state, and timeline immediately while album art loads asynchronously; the cover flip starts once the matching artwork is ready.
- Skip and play/pause actions optimistically update the island timeline, playback state, and compact visualizer immediately, then reconcile with the player without stale timeline reports overwriting pending transitions.
- Kept the compact media visualizer warm and snapped it to current audio bands when playback starts after a gap, removing the first-frame visualizer delay.
- Fullscreen, covered, and maximized hidden cards now keep their full width and unfold downward when opening, and retract upward when closing instead of morphing through a compact island.

### Fixed

- Stopped media-session recovery probes from replacing a healthy Windows media wrapper during normal track, timeline, or control updates.
- Resynced the media wrapper after real track changes and kept external track metadata and timelines fresh while artwork and player state settle.

## [1.1.4] - 2026-12-20

### Fixed

- Prevented closed apps from leaving ghost buttons in the taskbar by removing destroyed or reused window handles from ManagedShell's window list.
- Kept pinned taskbar apps on their pinned icons and Shell entries on their Shell icons; only unpinned file-backed windows use their published custom icon, preserving File Explorer and WinRAR icons correctly.
- Recovered media playback state when Windows returned a stale session wrapper that still reported track metadata but stopped updating playback state.
- Restored Show Desktop from the taskbar and taskbar menu, and restored the Win+D shortcut, when the custom taskbar is active.

## [1.1.3] - 2026-12-20

### Changed

- Reduced media polling to a lightweight heartbeat with less frequent full metadata and artwork checks, stopped reopening unchanged artwork streams, and added a cooldown before rebuilding repeatedly failing media managers.
- Removed blocking runtime Gen2 garbage collections, keeping a single collection before warm-up.
- Made fullscreen island expansion start directly at its final card geometry instead of briefly passing through a smaller shape.
- Animated taskbar icons with spring motion while pinned icons are reordered, settling smoothly on drop or cancel.
- Clarified the missing agent transcript notice to say Glimbar did not receive any message content to display.
- Switched generated DeepSeek Harness, Oh My Pi, Pi, and OpenCode bridges to native Node HTTP/HTTPS requests without browser fetch headers.

### Fixed

- Kept the taskbar visible while Windows system panels and menus are open over a fullscreen window.
- Fixed taskbar preview peeking above fullscreen windows.
- Reused the Windows media session manager and released its subscriptions to prevent leaks that could remove the Spotify media integration and tray icon.
- Fixed local agent bridge events being rejected with HTTP 403 when Node fetch sent browser-like request headers.

## [1.1.2] - 2026-12-20

### Changed

- Track changes now show the new title and artist immediately without waiting for artwork, and keep the text and artwork from the same track.
- Staged the speaker glyph through muted and one-, two-, and three-wave states.
- Removed repeated expanded-media snapshot rebuilds to keep the music card smoother.
- Smoothed the taskbar's app-attention animation across system flash toggles.

### Fixed

- Restored native Windows minimize and restore animations so they land on the correct Glimbar taskbar button instead of following the hidden Explorer taskbar.
- Restored pinned taskbar icons and notification-area tray icons on startup and refresh, and handled tray callbacks inside Glimbar instead of blocking on Explorer.
- Fixed dark square corner artifacts around animated island surfaces.
- Fixed taskbar preview peeking from card borders and media controls; peeking now starts only over the preview picture, and stale thumbnails no longer keep the wrong crop.
- Fixed custom taskbar icons not matching the icon a window publishes, including WinRAR custom icons.
- Recovered stale Windows 11 media sessions and fixed the compact media pill's artwork-inset measurement.
- Fixed the settings preview-mode toggle thumb alignment and accent-text contrast on light themes.

## [1.1.1] - 2026-12-19

### Added

- Added smooth speaker glyph transitions across the island, HUD, quick settings, and taskbar sound cards.

### Changed

- Reduced runtime overhead across island rendering, taskbar overlays, background maintenance, screenshot detection, controller battery polling, and agent transcript tracking; added rendering cache and maintenance cadence regression tests.
- Compact media pills now hug their centered track title and include the artist only when both fit, while keeping that layout stable during hover, expand/collapse, and track-change animations.
- Smoothed expanded media transitions with stable cached layers.
- Kept the island activity keyline fully inside the island outline.
- Settings navigation now uses a dedicated island icon.

### Fixed

- Removed the opaque dark plate visible behind the tray context menu during its pop-in animation.
- Preserved the volume level while muted so adjusting volume or unmuting no longer loses the previous level.
- Fixed the taskbar dock magnification being clipped by the resting taskbar frame.

## [1.1.0] - 2026-12-19

### Fixed

- Made automatic updates install reliably: the downloaded package is now handed to Velopack's updater before shutdown cleanup runs, so cleanup errors, stalls, or the shutdown watchdog can no longer block an update.
- Skipped exit-time automatic updates while Windows is signing out or shutting down.
- Offered a downloaded update as ready when the remote update check fails, instead of requiring a successful online check.
- Made settings close-timer shutdown dispatcher-safe so it cannot abort the rest of cleanup, and added Velopack information logs plus clearer ready-versus-available update log messages.

### Notes

- Glimbar 1.0.8 can crash during shutdown before applying an update. Install 1.1.0 manually once from 1.0.8; 1.0.9 and newer update normally.

## [1.0.9] - 2026-12-19

### Added

- Added activity keylines to the Dynamic Island: media uses a neutral rim, while timers, calls, recording, downloads, exports, and AI agents use status or accent colors, and the rim fades toward neutral when the island expands.
- Added an optional taskbar focus timer with left-click pause/resume and a right-click menu to reset or hide it.

### Changed

- Smoothed the media island's expand and collapse transitions.
- Settings preview now picks one track per preview session, keeps it while switching pages, preloads artwork in the background, and builds the color wheel only when needed.
- Renamed the Chinese installed-build badge from 已安装 to 安装版.

### Fixed

- Fixed third-party screenshot overlays being covered by the island: Glimbar hides during an active capture session and waits for the pointer to leave before showing again.
- Fixed taskbar preview peeking triggering from card borders and media controls; peeking now starts only over the preview picture.
- Fixed shutdown hangs and stale background instances blocking startup by recovering the single-instance lock from unresponsive or stale desktop processes.
- Restored Chromium-based tray icons such as Spotify from saved snapshots on their real owner window, remembered the last live HWND, and removed restored duplicates as soon as the app registers a live icon again.

## [1.0.8] - 2026-12-19

### Added

- Added an **Update source** setting with **Automatic** (default), **GitHub**, and **Gitee** choices. Automatic mode queries both hosts in parallel, selects the newer release (preferring Gitee on a tie), and retries the other source if a download fails.
- Added a public Gitee release mirror for stable builds. It mirrors `main`, release tags, release notes, and the seven verified release assets from GitHub without rebuilding.

### Fixed

- Fixed update checks failing with HTTP 403 when GitHub's anonymous REST API quota is exhausted. GitHub updates now read the public `releases.win.json` feed directly, and Gitee downloads use `.partial` files with length and SHA-256 verification before replacing the final package.

### Notes

- Glimbar 1.0.6 and 1.0.7 still use the legacy GitHub updater. After upgrading to 1.0.8, the update-source selector and dual-source fallback are active.

## [1.0.7] - 2026-12-19

### Added

- Added Windows 10 horizontal taskbar cards for Control Center, output devices, calendar, and notifications, with mouse and Escape dismissal and calendar lunar-date and ISO-week support. Windows 11 and vertical-taskbar routing remain unchanged.
- Recognized active third-party screenshot tools so the island stays closed while a capture overlay is open and waits for the pointer to leave before reappearing.

### Changed

- Improved screen recording with higher adaptive bitrate scaling, the Windows 11 capture border turned off, smoother audio limiting, and diagnostics for hardware encoders, delivered frame rate, queued samples, and backpressure.
- Switched release packages to framework-dependent builds: Setup installs the .NET 10 Desktop Runtime when missing, while the portable archive requires it to be installed already.
- Switched the virtualized launcher list to pixel scrolling.
- Used official brand icons for every supported AI agent, tightened the compact agent pill avatar, and gave companion media artwork breathing room.
- Animated the tray chevron rotation when its flyout opens.
- Split major coordinators, renderers, capture backends, and clipboard services into focused ownership units for maintainability.

### Fixed

- Asked missing tray apps to register their icon again before restoring it, and refreshed live Explorer tray state after recovery so stale, duplicate, or inert tray entries are dropped.
- Ended AI agent sessions when their process exits or its PID is reused, so finished sessions no longer stay marked as working.
- Fixed restarts and exits hanging while applying Velopack updates.
- Fixed z-order flicker while peeking taskbar preview windows.

## [1.0.6] - 2026-12-18

### Changed

- Animated the proxy widget mode switch and sized mode buttons from their translated labels so text is no longer clipped.
- Normalized the compact media spectrum bands and aligned the compact visualizer.
- Compact media artwork now flips between the current and next track, and companion media artwork matches the compact island.
- Removed the legacy widget resize grip and size badge.

### Fixed

- Fixed the island overlay swallowing clicks outside its interactive area and corrected island hit testing.
- Fixed taskbar preview cards not peeking their window on hover, and made preview media controls independent of the taskbar pill.
- Trimmed the system window border from taskbar preview thumbnails, removing the white edge around windows.
- Kept the taskbar visible while the Start menu is open.
- Recovered Codex completion when the Stop hook is missed, so finished sessions no longer stay marked as working.
- Fixed agent panel priority and aligned brand avatars.

## [1.0.5] - 2026-12-18

### Added

- Added proxy control as an island card and desktop widget for Clash Verge Rev, Clash Party, Clash Nyanpasu, and FlClash, with live connection status, traffic, modes, and node switching. Supported clients are detected automatically, with an optional fallback controller address and encrypted secret in Settings.
- Added local integrations for Oh My Pi, Pi, Kiki, DeepSeek Harness, OpenCode, ZCode, Gemini CLI, GitHub Copilot CLI, Qwen Code, and Kimi Code through Glimbar-managed hooks, local extensions, or plugins. Codex sessions now show their thread titles, and working agent avatars receive a glass rim light.
- Added primary and companion island activities, while notch mode keeps a single island activity. Capture cards can now be dragged out of the island to other apps.
- Added a real six-band FFT spectrum to the compact media island, captured from Windows output through WASAPI loopback and driven by playback state.
- Added Windows-style window peeking when hovering taskbar preview cards without activating the window, forwarding of tray hover previews, and animated tray icon reordering while dragging.
- Added automatic update options: **Check for updates automatically** can be disabled without losing manual checks, and **Update automatically** downloads new versions in the background and installs them when you quit Glimbar instead of restarting mid-session.

### Changed

- Replaced the remaining default WPF controls and scrollbars with Glimbar's own styling.
- Refined settings option rows, simplified the do-not-disturb taskbar icon, and kept agent action buttons inside card padding.
- Made the compact media visualizer animation snappier.
- Optimized rendering hot paths across the island, taskbar overlays, widgets, media, and glass effects.

### Fixed

- Fixed app window activation from agent cards and notifications, including packaged Codex windows.
- Fixed the Settings close button hover highlight.

## [1.0.4] - 2026-12-17

### Added

- Added automatic update checks after startup and every six hours for installed and portable copies. A new version appears as an island notice that opens **Settings → About → Updates**; a downloaded update waiting for a restart is recognized as well, and each version is announced once per run.
- Added a refreshed About page with a version card, automatic-update details, an app-data folder shortcut, and links to GitHub, the changelog, license, and privacy policy.
- Added animated open, close, minimize, and taskbar-restore transitions for the Settings window; maximize and restore switch directly. The motion respects the animation-speed and reduced-motion settings.
- Expanded the Glimbar tray menu with Phone Share when enabled, a Quick Launch submenu for pinned launcher apps, Restart Glimbar, and Restart and update when a downloaded update is pending.
- Added visual choice cards for pets, island surfaces, and progress bars in Settings, with keyboard navigation and live previews.

### Changed

- Streamlined the Glimbar tray menu around quick actions and Settings.
- Refined Settings option pills with compact sizing, a softer focus-aware selection style, and improved wrapping.
- Album palette extraction is now area-led: large colour regions choose the palette, tiny saturated details no longer dominate, and neutral covers keep a vivid accent.
- Trimmed unused .NET framework satellite-language resources from release packages, keeping English and Simplified Chinese.

### Fixed

- Fixed tray popup placement while custom taskbar slots animate, and corrected the icon-size and location callback used for Explorer tray icons.
- Preserved the settings page layout and selection state when option pills wrap or resize.

## [1.0.3] - 2026-12-17

### Added

- Added five resting-island pets — cat, dog, bunny, fox, and panda — with seven coat colours, optional names, idle movement, sleep and stretch animations, and click, hover, and notification reactions. Settings includes a live pet preview.
- Added a maximized-window behaviour for the island: stay visible, collapse to a slim strip, or hide until you point at its edge.
- Added animated settings controls and option indicators that respect reduced motion and animation speed.

### Changed

- Streamlined settings labels and option guidance.
- Compact media artist text now appears only when the full name fits.
- Improved Start menu opening performance.
- Cover-colour visualizers now fall back cleanly for very dark or monochrome artwork.
- Reordered overflow tray icons correctly while dragging.

### Fixed

- Restored Spotify's tray icon after Glimbar rebuilds its tray by accepting user-defined callback messages through `0xFFFF`; existing cached click behaviours remain compatible.
- Hidden and recovered tray icons now match their executable path and live identity; unrecoverable clickless history entries are skipped, and Explorer tray icons are copied before conversion to prevent ghost or mismatched icons.
- Fixed the taskbar remaining hidden after closing a foreground window.
- Recovered stale Windows 10 media sessions after missed playback events, serialized selection refreshes, and handled stale-manager and multi-session recovery errors.
- Removed the legacy settings-window morph and made the replacement controls honour reduced motion and animation speed.

### Removed

- Removed the unavailable Windows Notification Center mirroring controls, listener backend, and related documentation. Glimbar's own notices and local-integration notifications remain available.

## [1.0.2] - 2026-12-17

### Added

- Added Windows 10 22H2 compatibility across shell integration: quick settings and notification fallbacks, the Windows Start key, legacy tray-icon visibility history, pinned Start apps from XML exports, and Edge secondary Start tiles.
- Added a visualizer colour setting.
- Automatic weather location now uses Windows location when available; choosing a city in Settings remains available as a fallback.
- The island now animates away and back while Windows' snap flyout covers it.
- Media controls now adjust system output volume and keep the volume HUD out of the way while the media panel is being used.
- Taskbar window previews now include media transport controls.
- Glimbar Start can unpin apps from Windows Start through the shell's native unpin command.
- Desktop widgets now snap while being dragged and have improved resize handling and arrangement controls.

### Changed

- Refined the Settings navigation hierarchy, grouping, labels, and in-page guidance.
- Removed the liquid-morph animation when closing Settings.
- Taskbar window previews now scale to each source window's aspect ratio instead of using a fixed 16:9 card.
- Matched desktop widget context menus to Glimbar's own menu styling.
- Smoothed the onset of taskbar attention pulses.
- Replaced the stretched album-art backdrop with perceptual palette gradients derived from the artwork.
- Refreshed the README desktop and Settings preview images.
- Documented Windows 10 support baselines and compatibility limits in the README and development guides.

### Fixed

- The Windows-logo context menu now labels its desktop action **Show desktop** instead of “Desktop” and uses the shared desktop-toggle path.
- Added Minimize and Maximize/Restore controls to the Settings window alongside Close, with state-aware icons and tooltips and correct margins when a custom-framed window is maximized.
- Fixed tray hover popups, tooltips, and tray drag ordering.
- Fixed the music flip transition drawing the incoming cover on both halves; the outgoing half now shows the current track and the second half shows the next track.
- Fixed the clipped right edge of the scrolling track-title fade.
- Improved the compact media visualizer.
- Kept the taskbar hidden when fullscreen content returns to the foreground.

## [1.0.1] - 2026-12-17

### Changed

- Rebuilt the guided tour with live production rendering of the island and taskbar in one native full-screen layer, including highlighting, smooth page transitions, reliable keyboard navigation, and reliable exiting.
- Added version numbers to installer and portable archive filenames.

## [1.0.0] - 2026-12-17

### Added

- First public release of Glimbar: dynamic island, music and lyrics, notifications and live activities, files and clipboard tools, controls, search, widgets, optional taskbar and Start launcher, and extensions.
- Added the Velopack installer, portable package, update feed, and GitHub Releases update checks.
- Added privacy, third-party notices, and release documentation.
