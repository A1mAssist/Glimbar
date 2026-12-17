# Changelog

All notable changes to Glimbar are recorded here. Each published version also has a release note under [`docs/release-notes`](docs/release-notes).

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
