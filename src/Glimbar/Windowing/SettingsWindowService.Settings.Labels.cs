using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	internal readonly record struct SettingText(string Title, string Description = "", string Note = "");

	// The page builders and search share the same translation keys, including conditional descriptions.
	private static class Labels
	{
		// General
		public static readonly SettingText Language = new("Language",
			"Language for the island, notices and this window.");
		public static readonly SettingText MaximizedWindow = new("Under maximized windows",
			"Choose whether the island stays visible, shrinks to a thin strip, or hides until you point at its edge.");
		public static readonly SettingText AppRulesLink = new("Rules for one app",
			"Set what the island does while a chosen app is in front.");
		public static readonly SettingText Tour = new("Glimbar tour",
			"Replay the quick tour of the island and its main features.");
		public static readonly SettingText OpenTab = new("When the island opens",
			"Choose which card the island shows when it opens.",
			"Last tab remembers where you were, even after a restart. Music opens the music card, or widgets when nothing is playing; disabled tabs are skipped.");
		public static readonly SettingText RunAtStartup = new("Run at startup", "Start Glimbar when you sign in to Windows.");
		public static SettingText ProcessorDrawing(bool defaultsToProcessor) =>
			new("Draw with the processor",
				"Use the CPU to avoid graphics glitches; takes effect after restarting.",
				defaultsToProcessor
					? "Use this if a black box or flicker appears around the island. On by default for NVIDIA RTX 50 cards; it uses more CPU and applies after restarting Glimbar."
					: "Use this if a black box or flicker appears around the island. It uses a little more CPU and applies after restarting Glimbar.");

		// Accessibility
		public static readonly SettingText TextSize = new("Text size",
			"Size of text in Settings and Glimbar's other windows.");
		public static readonly SettingText HigherContrastText = new("Higher contrast text",
			"Brighten secondary text in Settings and on the island.");
		public static readonly SettingText ReduceMotion = new("Reduce motion",
			"Remove opening bounces and change pulses.");
		public static readonly SettingText KeepNoticesLonger = new("Keep notices longer",
			"Show standard notifications for 4 seconds instead of 2.5. Hover to pause. Reminders last twice as long.");

		// Appearance
		public static SettingText GlassBlur => GlassBackdropUnderlay.IsSupported
			? new("Glass tint", "Higher values deepen the tint. Windows controls the blur.",
				"This slider also adjusts blur for captured backgrounds and desktop widgets.")
			: new("Glass blur", "Higher values blur more of the detail behind the island and desktop widgets.");
		public static readonly SettingText DesktopSnow = new("Snow on the desktop",
			"Let snow fall over the desktop, widgets and taskbar with the Christmas look.");
		public static readonly SettingText DistanceFromTop = new("Distance from top",
			"Gap between the island and the nearest screen edge. Notch always hangs from the edge.");
		public static readonly SettingText Pet = new("Pet",
			"Choose which pet lives on the resting island.",
			"Move the pointer near the island to lead your pet to an edge for a nap. It reacts to device changes and completed tasks.");
		public static readonly SettingText PetColor = new("Pet colour",
			"Choose a coat colour that stands out on the island surface.");
		public static readonly SettingText PetName = new("Pet name",
			"Name the pet shown on the resting island.",
			"Up to 16 characters. Leave blank for no name.");
		public static readonly SettingText Shape = new("Shape",
			"Choose a floating Island or an edge-hanging Notch.");
		public static readonly SettingText Size = new("Size", "The pill, the card and its text scale together.");
		public static readonly SettingText OpenSize = new("Open size",
			"Scale the open card; the resting pill stays the same.");
		public static readonly SettingText Motion = new("Motion",
			"Balance motion smoothness against power use.");
		public static readonly SettingText OledPixelShift = new("OLED pixel shift",
			"Shift the island a few pixels now and then to help prevent burn-in on OLED screens.");
		public static readonly SettingText Visualizer = new("Visualizer",
			"Pick pixel bars or smooth bars beside the artwork.");
		public static readonly SettingText VisualizerColor = new("Visualizer colour",
			"Use the theme accent or colours from the cover artwork.");
		public static readonly SettingText Corners = new("Corners",
			"Adjust how round the pill, card and drawers are.");
		public static SettingText Surface => new("Surface style",
			"Choose the island's material, colour and transparency.");
		public static string SurfaceCapture(bool captureEnabled) => GlimbarLocalization.Translate(SurfaceCaptureKey(captureEnabled));
		public static string SurfaceCaptureKey(bool captureEnabled) => captureEnabled
			? "Screenshots, recordings, streams and screen sharing show the glass as you see it."
			: "Screenshots with PrtScn or Win+Shift+S show the glass. Without Windows capture permission, recordings and screen sharing leave it out and a graphics-card recorder draws it black. Choose another surface to show the island in video.";
		public static readonly SettingText Accent = new("Accent", "Colours the visualizer, progress and level bars.");
		public static readonly SettingText AccentCustom = new("Custom colour", "Pick any colour for the accent.");
		public static readonly SettingText RestingFace = new("When resting, show",
			"Choose what the island shows while nothing is active.",
			"Music, calls, downloads and timers still take it over.");
		public static readonly SettingText Background = new("Background",
			"Use cover-coloured streaks or the plain island surface behind the music card.");
		public static readonly SettingText ProgressBar = new("Progress bar",
			"Choose the playback progress animation on the music card.");

		// Island
		public static readonly SettingText EdgeMargin = new("Edge margin",
			"Gap from the side edge when the island sits at the top left or right.");
		public static readonly SettingText HeightOnTheSide = new("Height on the side",
			"Set the island's vertical position on a side; the middle stays clearest.");
		public static readonly SettingText Monitor = new("Monitor",
			"Choose which screen shows the island.",
			"Every screen gives each display its own island. If a selected screen is unplugged, the island moves to the main display.");
		public static readonly SettingText AdjustScreen = new("Screen to adjust",
			"Choose which screen's layout to edit when the island is on every screen.");
		public static readonly SettingText ScreenLayout = new("This screen's layout",
			"Follow the global placement, or give this screen its own position and edge.");
		public static readonly SettingText Position = new("Position",
			"Choose the top or bottom edge, or a side of the screen.");
		public static readonly SettingText HorizontalPosition = new("Horizontal position",
			"Placement along the top or bottom edge.");
		public static readonly SettingText HiddenUntilHover = new("Hidden until hover",
			"Show the island only when you point at its edge.",
			"Volume, notifications, reminders and active calls or recordings still show.");
		public static readonly SettingText ShowMediaWhenHidden = new("Show music while hidden",
			"Keep the island visible while music plays in hover-only mode.");
		public static readonly SettingText OpenDelay = new("Open delay",
			"Wait before opening while the pointer rests on the island; waits a little longer over browser tabs and games.");
		public static readonly SettingText MinimalStrip = new("Always slim strip",
			"Show the island as a thin strip while nothing is active; point at it to open.");
		public static readonly SettingText AvoidWindowControls = new("Avoid window buttons",
			"Move the island aside when it would cover a window's close button or a browser tab's close button.");
		public static readonly SettingText SlimOpenDelay = new("Slim strip delay",
			"Wait before opening from the slim strip.");
		public static readonly SettingText OverlayOpenDelay = new("Overlay delay",
			"Wait before opening the performance strip when the pointer rests on it.");
		public static readonly SettingText ReverseScrolling = new("Reverse scrolling on the island",
			"Reverse wheel scrolling on the island's tabs, lists and volume. Use this if Windows or your mouse software already reverses the wheel.");
		public static readonly SettingText AnimationSpeed = new("Animation speed",
			"Choose how quickly the island and taskbar open, close and change shape.");
		public static readonly SettingText Volume = new("Volume", "Show volume changes in the island.");
		public static SettingText VolumePopup(bool missing) =>
			new("Hide Windows' volume popup", missing
				? "Windows has not exposed its volume popup yet; change volume once to retry."
				: "Use the island as the only volume and brightness readout.");
		public static readonly SettingText Brightness = new("Brightness", "Show screen brightness changes.");
		public static readonly SettingText Battery = new("Battery", "Charging, unplugged and low battery.");
		public static readonly SettingText BluetoothDevices = new("Bluetooth devices",
			"Show Bluetooth connections and reported battery levels.");
		public static readonly SettingText AutoSwitchHeadphones = new("Switch to headphones automatically",
			"Use headphones when they connect and restore the previous output when they disconnect. Choosing an output yourself cancels the switch back.");
		public static readonly SettingText PeripheralLowBattery = new("Device battery alerts",
			"Show a readout when a connected controller, keyboard or mouse battery runs low.");
		public static readonly SettingText UsbDevices = new("USB drives",
			"Show a readout when a USB drive is plugged in or removed.");
		public static readonly SettingText InputSwitcher = new("Input switcher",
			"Show a brief capsule with the language mode and input method name when the keyboard language or input method changes and the taskbar isn't on screen.");
		public static readonly SettingText CapsLockAndNumLock = new("Caps Lock and Num Lock",
			"Show Caps Lock, Num Lock and Scroll Lock changes.");
		public static readonly SettingText SensorIndicator = new("Sensor indicator",
			"Show a dot while the microphone, camera or screen capture is active.");
		public static readonly SettingText ActivityManager = new("Activity manager",
			"When two or more activities are running, expand the island to switch, pin or hide them without stopping them.");
		public static readonly SettingText Downloads = new("Downloads",
			"Show downloads arriving and a readout when each finishes.");
		public static readonly SettingText Lyrics = new("Lyrics",
			"Show synced lyrics under the progress bar.",
			"To find them, the song's title, artist, album and length go to LRCLIB once per song. Off, nothing about what you play leaves this PC.");
		public static readonly SettingText SongTitle = new("Song title in the closed pill",
			"Show the song and artist while music plays in the closed pill; the island grows a little wider to fit them.");
		public static readonly SettingText TimeLeft = new("Time left",
			"Show Windows' estimate beneath the battery percentage.");
		public static readonly SettingText MusicFrom = new("Music from",
			"Choose which apps can show the music card.");
		public static readonly SettingText IgnoreTheseApps = new("Ignore these apps",
			"Apps that never light the microphone, camera or screen-sharing dot.");
		public static readonly SettingText HideFromCaptures = new("Hide from screenshots and recordings",
			"Hide the island from screenshots, recordings and screen sharing.");
		public static readonly SettingText GlassInRecordings = new("Glass in screenshots and recordings",
			"Show the glass in screenshots, recordings and Instant Replay.",
			"Windows asks once for permission to capture individual windows behind the glass.");

		// Taskbar
		public static readonly SettingText AutoHideOnSide = new("Auto-hide on a side",
			"Hide the taskbar while the island is on a side; point down to reveal it.");
		public static readonly SettingText HideTheTaskbar = new("Hide Windows' taskbar",
			"Hide the Windows taskbar completely, even at the screen edge.",
			"Press the Windows key to open Start. Turn this off to use the menu bar’s Windows taskbar options.");
		public static readonly SettingText ShowEveryTrayIcon = new("Show every tray icon",
			"Keep all tray icons visible instead of grouping them behind the arrow.");
		public static readonly SettingText ChooseWhichIconsShow = new("Choose which icons show",
			"Choose which tray icons are visible in Windows' taskbar settings.");
		public static readonly SettingText AppsOnOwnScreen = new("Each screen's own apps",
			"Show each screen only the apps open on that screen.");
		public static readonly SettingText OnEveryScreen = new("On every screen",
			"Show a Glimbar taskbar on every screen.");
		public static readonly SettingText HideOverMaximizedWindows = new("Hide over maximized windows",
			"Hide the taskbar behind maximized windows until you point down.");
		public static readonly SettingText DockSize = new("Dock size",
			"Adjust how large icons grow under the pointer.");
		public static readonly SettingText DockEffect = new("Dock effect",
			"Magnify icons as the pointer passes over them.");
		public static readonly SettingText TrayDock = new("Magnify the tray, input and clock",
			"Magnify tray icons, input and clock with the pointer.");
		public static readonly SettingText WindowPreviews = new("Window previews",
			"Show live window previews when pointing at a taskbar app.",
			"Click a preview to switch to it, or X to close it. Off, clicking an app goes to its next window.");
		public static readonly SettingText TaskbarNumberKeys = new("Win+number switches taskbar apps",
			"Open pinned taskbar apps with Win+1 to Win+0.",
			"Turn this off if another app uses these keys; they then behave as before.");
		public static readonly SettingText AppVolume = new("Per-app volume",
			"Scroll over a taskbar app to adjust its volume. Click its speaker to mute or unmute.",
			"In Controls, use the arrow on the mute tile to open the app mixer.");
		public static readonly SettingText WheelSwitchWindows = new("Scroll to switch windows",
			"Scroll over a taskbar app to cycle through its windows. With per-app volume on, hold Shift while scrolling.");
		public static readonly SettingText TaskbarStyle = new("Style",
			"Compact Dock keeps apps on the bar and folds every tray icon into one button.");
		public static readonly SettingText TaskbarBackground = new("Taskbar background",
			"Change the taskbar or Dock without changing the island or menu bar.");
		public static readonly SettingText SystemPanelStyle = new("System panel style",
			"Choose which panels open from the taskbar’s status icons, clock and bell.");
		public static readonly SettingText TaskbarScale = new("Taskbar scale",
			"Scale the taskbar, icons, labels and spacing together.");
		public static readonly SettingText TaskbarDisplay = new("Taskbar display",
			"Choose a screen or edit the global defaults for size and auto-hide.");
		public static readonly SettingText CustomizeTaskbarDisplay = new("Customize this screen",
			"Turn this off to follow the global settings again.");
		public static readonly SettingText TaskbarAppProgress = new("App progress",
			"Show download, copy and installation progress under the icon when the app reports it to Windows.");
		public static readonly SettingText TaskbarIconScale = new("Icon proportion",
			"Change the size of Start, Launchpad and app icons without changing the taskbar height.");
		public static readonly SettingText TaskbarPosition = new("Position",
			"Place the taskbar on the bottom, left or right edge.");
		public static readonly SettingText KeyboardLanguage = new("Keyboard language",
			"Show the active keyboard and input-mode controls.");
		public static readonly SettingText TaskbarMediaControls = new("Media controls",
			"Show playback controls when media is active.");
		public static readonly SettingText TaskbarFocusTimer = new("Focus timer",
			"Show the remaining time during a focus session.",
			"Left-click to pause or resume; right-click to reset or hide it.");
		public static readonly SettingText TaskbarClockSeconds = new("Show seconds",
			"Applies to the Glimbar taskbar and menu bar.");
		public static readonly SettingText GlimbarStart = new("Glimbar Start",
			"Open Glimbar Start from the Start button or Windows key.");
		public static readonly SettingText GlimbarTaskbar = new("Glimbar taskbar",
			"Replace Windows' taskbar with Glimbar on the main screen.",
			"When you turn this off, the menu bar stays on if enabled. Its settings control whether the Windows taskbar auto-hides.");
		public static readonly SettingText MacMenuBar = new("Enable menu bar",
			"Show a full-width bar at the top with the active app and Control Center.");
		public static readonly SettingText MenuCoexistence = new("With Windows taskbar");
		public static string MenuCoexistenceHelp(string mode) => mode switch
		{
			"compact" => "Leave the Windows taskbar as is and hide duplicate status items from the menu bar.",
			"custom" => "Leave the Windows taskbar as is and choose which items appear above.",
			_ => "Auto-hide the Windows taskbar while the menu bar is on. Point to the bottom edge to reveal it."
		};
		public static readonly SettingText MenuTransparent = new("Transparent menu bar",
			"Hide the bar’s background and blur. Dropdowns keep their own appearance.");
		public static readonly SettingText MenuGlass = new("Dropdown appearance",
			"Automatic matches the icon’s background and stays consistent until you close the menu.");
		public static readonly SettingText MenuApp = new("Show active app name");
		public static readonly SettingText MenuIcons = new("Status icons", "System tray, keyboard, network, volume, battery and more");
		public static readonly SettingText MenuClock = new("Date & time", "Date, weekday and seconds");
		public static readonly SettingText MenuTray = new("Show system tray");
		public static readonly SettingText MenuMonoTray = new("Monochrome tray icons",
			"Match the menu bar’s text colour. Icons behind the arrow keep their original colours.");
		public static readonly SettingText MenuTrayLimit = new("Tray icon limit",
			"Drag icons to the menu bar to pin them. Extra icons stay behind the arrow.");
		public static readonly SettingText MenuTrayAll = new("Include icons hidden by Windows");
		public static readonly SettingText MenuBell = new("Show notification bell", "Appears for notifications or Do not disturb when the Notifications tab is on.");
		public static readonly SettingText MenuShowClock = new("Show clock");
		public static readonly SettingText MenuDate = new("Show date");
		public static readonly SettingText MenuWeekday = new("Show weekday");
		public static readonly SettingText MenuNetwork = new("Show network");
		public static readonly SettingText MenuBluetooth = new("Show Bluetooth", "Visible when Bluetooth is on.");
		public static readonly SettingText MenuVolume = new("Show volume");
		public static readonly SettingText MenuBattery = new("Show battery");
		public static readonly SettingText MenuBatteryPercent = new("Battery percentage",
			"Automatic shows the percentage while charging or at 20% or less.");
		public static readonly SettingText OnlineWidgets = new("Online widgets", "Prices, currencies, website checks and ping");
		public static readonly SettingText AltTabStyle = new("Style",
			"Choose how open windows are arranged in Alt+Tab.");
		public static readonly SettingText CustomAltTabAnimation = new("Custom Alt+Tab animation",
			"Use a custom Alt+Tab window switcher.",
			"Hold Alt, press Tab to move, release Alt to switch, Esc to cancel, or click a window. Off restores Windows' Alt+Tab; games are never interrupted.");
		public static readonly SettingText TaskView = new("Win+Tab opens Glimbar task view",
			"A separate shortcut under Keys works even with both switches off.");
		public static readonly SettingText TouchpadGestures = new("Touchpad gestures",
			"Choose actions for three- and four-finger swipes and taps.");
		public static readonly SettingText WindowsTouchpad = new("Enable gestures by group",
			"Set three- or four-finger Swipes or Taps to “Nothing” in Windows. Disable the whole group, not just one direction.",
			"After turning gestures off, you can restore them in Windows.");

		// Launchpad
		public static readonly SettingText Launchpad = new("Enable Launchpad",
			"Browse apps in full screen. Search by name or pinyin initials.");
		public static readonly SettingText OrganizeApps = new("Organize apps",
			"Drag apps to rearrange them, or drag one onto another to create a folder.");
		public static readonly SettingText LaunchpadShortcut = new("Keyboard shortcut");
		public static readonly SettingText LaunchpadOnDock = new("Show Launchpad in the Dock");
		public static readonly SettingText LaunchpadOnTaskbar = new("Show Launchpad on the taskbar or menu bar",
			"With the menu bar on, click Start at the top left to find Launchpad.");
		public static readonly SettingText LaunchpadIconSize = new("Icon size",
			"Scale Launchpad app icons and their names together.");
		public static readonly SettingText LaunchpadGestures = new("Touchpad gestures",
			"Assign Launchpad to a three- or four-finger swipe or tap.");

		// Panels
		public static readonly SettingText NotificationsTab = new("Notifications tab",
			"Keep the last 24 alerts, exports and other activity in a Notifications tab.");
		public static readonly SettingText ClockTimes = new("Clock times",
			"Show notification clock times instead of elapsed time.");
		public static readonly SettingText NotificationsInFullscreen = new("Show notifications in full screen",
			"Show notifications, reminders and timer alerts over full-screen apps other than games.");
		public static readonly SettingText NotificationsInGames = new("Show notifications in games",
			"Show the same alerts over windowed and full-screen games. Volume and brightness controls are unaffected.");
		public static readonly SettingText SmartNotificationScreens = new("Use free screens for notifications",
			"Prefer a free screen for alerts. If none is available, use the game or full-screen setting above.");
		public static readonly SettingText FullscreenNotificationSummary = new("Summarize missed alerts after full screen",
			"Show one unread count when you leave full screen. Click it to expand the missed alerts in the Notifications tab.");
		public static readonly SettingText NotificationMuteMenu = new("Right-click the bell to mute",
			"Pause island notifications for 15 minutes, for an hour, or until the current app closes. Notifications stay in the list.");
		public static readonly SettingText WindowsNotificationEvents = new("Listen for Windows notification changes",
			"Refresh as soon as Windows signals a change. Glimbar checks for missed notifications if events are unavailable or unreliable.");
		public static readonly SettingText WindowsNotificationMirror = new("Show Windows notifications on the island",
			"Show notifications from Windows apps on the island and in its notification list. Use the app list below to mute any app.",
			"Only read after you allow notification access in Windows. Nothing is sent anywhere. Takeover mode keeps an encrypted local copy.");
		public static readonly SettingText WindowsNotificationTakeover = new("Take over Windows notifications",
			"Hide Windows banners and let the island notify you. Handled notifications stay in encrypted local history for up to 7 days (100 items).",
			"Windows originals are removed only after a local save succeeds. Turning this off keeps saved history and restores Do not disturb; manual changes take priority. Windows mutes notification sounds, but priority alerts such as alarms and calls may still come through.");
		public static readonly SettingText WindowsNotificationAccess = new("Allow Glimbar to read Windows notifications",
			"Glimbar reads them only after you allow access in Windows.");
		public static readonly SettingText WindowsNotificationHideBody = new("Hide notification text",
			"Show only the app and title in island pop-ups and the notification list, without the message text.",
			"Windows' own notification center still shows the full text.");
		public static readonly SettingText TaskbarFlashAlerts = new("New message alerts",
			"Show a short \"new message\" alert when a chat app flashes on the taskbar, such as WeChat, Telegram, WhatsApp, Discord or Slack.",
			"Reads only whether the taskbar button is flashing. Chat messages are never read, and notification access is not needed.");
		public static readonly SettingText WindowsNotificationApps = new("Apps that can notify you",
			"Switch off an app to hide its mirrored Windows notifications and new-message alerts.");
		public static readonly SettingText WindowsNotificationNoApps = new("No apps found yet",
			"Apps appear here after Glimbar has read a notification from them.");
		public static readonly SettingText FilesTab = new("Files tab",
			"Drop files here, then drag them into an app or send them to your phone.");
		public static readonly SettingText RememberPinnedShelfItems = new("Remember pinned files",
			"Pin files with the button at the top left. Only their paths are saved. Glimbar never copies or uploads them automatically.",
			"Turning this off clears saved paths. Pinned items stay on the shelf until you quit.");
		public static readonly SettingText CapturesOnTheShelf = new("Captures on the shelf",
			"Put new Glimbar captures on the shelf as well as saving them.");
		public static readonly SettingText SendToPhone = new("Send to phone",
			"Share files and receive files from your phone over local Wi-Fi.",
			"No account, nothing leaves your network. Received files go to Downloads\\Glimbar and appear on the shelf.");
		public static readonly SettingText CopiedTextOnThePhone = new("Copied text on the phone",
			"Show recent copied text on the phone page while its code is open.");
		public static readonly SettingText ClipboardHistory = new("Clipboard history",
			"Keep copied text, files and images encrypted on this PC.",
			"Encrypted for your Windows account. Turning it off pauses new captures without deleting saved items; password managers' copies are skipped.");
		public static readonly SettingText ClearClipboardHistory = new("Clear clipboard history",
			"Remove every saved clipboard item, including pinned items.");
		public static readonly SettingText CopyNotice = new("Show when you copy",
			"Show a brief Copied message when you copy.");
		public static readonly SettingText ClipboardLayout = new("Clipboard layout",
			"Show clipboard items as a scrolling strip or a two-column list.");
		public static readonly SettingText EntriesToKeep = new("Entries to keep",
			"Set how many clipboard entries to keep; pinned entries do not count.");
		public static readonly SettingText HoursToKeepThem = new("Hours to keep them",
			"Set how many hours copied items stay available, even after restarting.");
		public static readonly SettingText ControlsTab = new("Controls tab",
			"Add brightness, volume, connectivity and power controls to the card.");
		public static readonly SettingText PowerButtons = new("Power buttons",
			"Choose which power controls appear below the quick switches.");
		public static readonly SettingText LauncherTab = new("Launcher tab",
			"Add capture buttons and six app launcher slots to the card.",
			"Six slots: pick any app from your Start menu, or a file, folder or shortcut. An empty slot in the card opens the same list.");
		public static readonly SettingText ProxyTab = new("Proxy control",
			"Show connection, traffic, modes and node switching for Clash Verge Rev, Clash Party, Clash Nyanpasu and FlClash.");
		public static readonly SettingText ProxyController = new("Controller address",
			"Optional fallback controller address, for example 127.0.0.1:9090. Leave blank to detect supported apps automatically.");
		public static readonly SettingText ProxySecret = new("Controller secret",
			"Optional fallback secret when automatic detection cannot reach a password-protected controller. Stored encrypted for your Windows account.");
		public static readonly SettingText TakeScreenshot = new("Full-screen screenshot",
			"Minimize Settings and capture all monitors.");
		public static readonly SettingText ScreenRecording = new("Screen recording",
			"Minimize Settings and start or stop recording.");
		public static readonly SettingText ScreenshotLibrary = new("Screenshot library",
			"Open the folder for screenshots and snips.");
		public static readonly SettingText RecordingLibrary = new("Recording library",
			"Open the folder for screen recordings.");
		public static readonly SettingText RecordYourMicrophone = new("Record your microphone",
			"Include your default microphone in screen recordings.");
		public static readonly SettingText RecordPcSound = new("Record the PC's sound",
			"Include PC audio in screen recordings.");
		// Widgets
		public static readonly SettingText ClockStyle = new("Clock style",
			"Choose the clock style used on the island and desktop.");
		public static readonly SettingText DayClockSize = new("Desktop size",
			"Adjust the clock size on the desktop.");
		public static readonly SettingText DayClockStyle = new("Desktop layout",
			"Choose the desktop clock layout.");
		public static readonly SettingText DayClockColour = new("Desktop colour",
			"Choose the colour for the desktop date clock.");
		public static readonly SettingText ClearDesktopWidgets = new("Take all widgets off the desktop");
		public static readonly SettingText ArrangeDesktopWidgets = new("Arrange desktop widgets",
			"Lines up desktop widgets in a tidy grid on each screen without changing their size.");
		public static readonly SettingText SnapDesktopWidgets = new("Snap desktop widgets",
			"Align edges and centres as you drag. Match the spacing in a row or column.");
		public static readonly SettingText LockDesktopWidgets = new("Lock desktop widgets",
			"Lock desktop widgets in place and at their current size.",
			"Stops pointer dragging and resizing, including the wheel. Widget buttons, lists and right-click menus still work.");
		public static readonly SettingText CalendarFeed = new("Calendar feed",
			"Link a private .ics calendar feed or local file for Today.");
		public static readonly SettingText FocusMinutes = new("Focus minutes",
			"Set the default focus length in minutes.");
		public static readonly SettingText BreakMinutes = new("Break minutes",
			"Set the default break length in minutes.");
		public static readonly SettingText Place = new("Place",
			"Set the weather location; leave empty to locate through Windows.",
			"Weather comes from Open-Meteo; only the place or coordinates leave this PC. If Windows location is off, pick a city here.");
		public static readonly SettingText Fahrenheit = new("Fahrenheit",
			"Show weather temperatures in Fahrenheit.");
		public static readonly SettingText WeatherLook = new("Weather look",
			"Choose a minimal or colourful weather tile style.");
		public static readonly SettingText TimeFormat = new("Time format",
			"Choose how times appear across the island and widgets.");
		public static readonly SettingText WorldClock = new("First city",
			"Choose the first city shown beside local time.");
		public static readonly SettingText SecondCity = new("Second city",
			"Choose a second city or leave empty.");
		public static readonly SettingText ThirdCity = new("Third city",
			"Choose a third city or leave empty.");
		public static readonly SettingText PhotosFolder = new("Photos folder",
			"Choose the photo widget folder, including subfolders; empty uses Pictures.");
		public static readonly SettingText CountdownDate = new("Countdown date",
			"Set the target day as year-month-day, like 2026-12-25.");
		public static readonly SettingText Countdown = new("Countdown",
			"Name what the Countdown widget counts down to.");
		public static readonly SettingText CurrencyTile = new("Show exchange rates on the island");
		public static readonly SettingText WebsiteTile = new("Show website status on the island");
		public static readonly SettingText PingTile = new("Show ping on the island");
		public static readonly SettingText StatsTile = new("Show system stats on the island");
		public static readonly SettingText Currencies = new("Currencies",
			"Set a base currency and up to three others, like USD: INR, EUR.",
			"Rates come from the European Central Bank; only currency codes leave this PC.");
		public static readonly SettingText SitesToWatch = new("Sites to watch",
			"List up to three site addresses to check every minute.");
		public static readonly SettingText Ping = new("Ping",
			"Choose the host or game server region to ping.");
		public static readonly SettingText NetworkSpeed = new("Network speed",
			"Choose megabytes per second or megabits per second.");
		public static readonly SettingText Temperature = new("CPU and GPU temperature",
			"Choose Celsius or Fahrenheit for CPU and GPU temperature.");
		public static readonly SettingText ReminderSound = new("Reminder sound",
			"Choose whether unanswered reminders sound again.");
		public static readonly SettingText Prices = new("Market ticker",
			"Stocks, currency pairs and coins; add alerts like BTC>70000.");
		public static readonly SettingText RemindMe = new("Remind me",
			"Enter a time and task, such as \"20m milk\" or \"tomorrow 9:00 stand-up\".");

		// Wallpaper
		public static readonly SettingText PlayALiveWallpaper = new("Play a live wallpaper",
			"Play a local video behind desktop icons while the desktop is visible.",
			"Plays on battery too. Pauses under windows and in games, and releases memory after a minute off screen.");
		public static readonly SettingText Video = new("Video",
			"Choose a local video to play silently behind the desktop.");
		public static readonly SettingText Hue = new("Hue",
			"Shift all video colours around the colour wheel.");
		public static readonly SettingText Saturation = new("Saturation",
			"Adjust colour intensity; 100 keeps the original.");
		public static readonly SettingText WallpaperBrightness = new("Brightness",
			"Darken below 0 or lighten above 0.");
		public static readonly SettingText Contrast = new("Contrast",
			"Adjust contrast; 100 keeps the original.");
		public static readonly SettingText AsMade = new("As made",
			"Reset the video's colour adjustments.");

		// Calls
		public static readonly SettingText CallTimer = new("Call timer",
			"Show a call timer and mute control while the microphone is open.");
		public static readonly SettingText MicrophoneHUD = new("Microphone HUD",
			"Show a brief muted or unmuted readout for any app.");
		public static readonly SettingText CallTab = new("Call tab",
			"Add call controls, device selection and an optional camera preview.");
		public static readonly SettingText MeetingClock = new("Meeting clock",
			"Show time left in an overlapping calendar event during a call.");

		// Gaming
		public static readonly SettingText GamerOverlay = new("Gamer overlay",
			"Show performance metrics in games. The strip may not appear in exclusive fullscreen mode.");
		public static readonly SettingText HideInFullscreen = new("Also hide in other fullscreen apps",
			"Also hide the performance strip in fullscreen non-game apps.");
		public static readonly SettingText AlwaysShowStrip = new("Show it everywhere",
			"Show the performance strip on the desktop and in other windows.");
		public static readonly SettingText FullscreenApps = new("Every fullscreen app",
			"Show the strip over fullscreen browsers, videos and other apps.");
		public static readonly SettingText StripBackground = new("Strip background",
			"Choose a solid, glass or numbers-only strip background.");
		public static readonly SettingText FPS = new("FPS",
			"Show the foreground game's frames per second.");
		public static readonly SettingText FrametimeGraph = new("Frametime graph",
			"Show recent frame times and spot stutters.");
		public static readonly SettingText CPU = new("CPU");
		public static readonly SettingText CpuTemperature = new("CPU temperature",
			"Automatic creates a Windows task. Approve once to start the helper with Glimbar.");
		public static readonly SettingText GPU = new("GPU");
		public static readonly SettingText RAM = new("RAM");
		public static readonly SettingText Network = new("Network",
			"Show download speed; it hides only when space runs out.");
		public static readonly SettingText Upload = new("Upload",
			"Show upload speed; it hides first when space runs out.");
		public static readonly SettingText Clock = new("Clock",
			"Show the current time in the performance strip.");
		public static readonly SettingText UsageBars = new("Usage bars",
			"Show small load bars beside CPU, GPU and RAM.");
		public static readonly SettingText PerAppRules = new("Per-app rules",
			"Choose what the island does while each app is in front.");
		public static readonly SettingText FpsAllowed = new("FPS counter",
			"Ready. FPS is available while the game is on screen.");
		public static readonly SettingText FpsPending = new("FPS counter",
			"Permission granted; sign out and back in, then FPS will show.");
		public static readonly SettingText FpsPermission = new("FPS counter",
			"Needs one-time permission for the Performance Log Users group.");

		// AI agents
		public static readonly SettingText ShowAgents = new("Show AI agents",
			"Show Claude Code, Codex, Antigravity, Gemini CLI, GitHub Copilot, Oh My Pi, DeepSeek Harness, OpenCode, ZCode, Pi, Kiki, Kimi Code, Qwen Code and custom agents on the island.");
		public static readonly SettingText AgentNotifications = new("Tell me when one finishes",
			"Notify also when an agent finishes without asking for input.");
		public static readonly SettingText ClaudeCode = new("Claude Code",
			"Connect Claude Code 2.1.63 or later through its HTTP hooks.");
		public static readonly SettingText Codex = new("Codex",
			"Connect Codex through its hooks file; trust Glimbar once in /hooks.");
		public static readonly SettingText Antigravity = new("Antigravity",
			"Connect the Antigravity app and CLI through its hooks file.");
		public static readonly SettingText Gemini = new("Gemini CLI",
			"Connect Gemini CLI through its local hooks configuration.");
		public static readonly SettingText Copilot = new("GitHub Copilot CLI",
			"Connect GitHub Copilot CLI through its local hooks configuration.");
		public static readonly SettingText OhMyPi = new("Oh My Pi",
			"Connect Oh My Pi through its local extension.");
		public static readonly SettingText Pi = new("Pi",
			"Connect Pi through its local extension.");
		public static readonly SettingText Kiki = new("Kiki",
			"Connect Kiki through its local hooks configuration.");
		public static readonly SettingText KimiCode = new("Kimi Code",
			"Connect Kimi Code through its local hooks configuration.");
		public static readonly SettingText QwenCode = new("Qwen Code",
			"Connect Qwen Code through its hooks configuration.");
		public static readonly SettingText DeepSeekHarness = new("DeepSeek Harness",
			"Connect DeepSeek Harness through a local plugin in its user patch.");
		public static readonly SettingText OpenCode = new("OpenCode",
			"Connect OpenCode through its local plugin folder.");
		public static readonly SettingText ZCode = new("ZCode",
			"Connect ZCode through its hooks configuration.");
		public static readonly SettingText AddAnAgent = new("Add an agent",
			"Type the name your scripts or agent will report under.");

		// Tools
		public static readonly SettingText ExportFolders = new("Export folders",
			"Semicolon-separated folders where your editor writes renders.");
		public static readonly SettingText NightLightWarning = new("Night light warning",
			"Warn when a colour-sensitive creative app is in front with Night light on.");
		public static readonly SettingText MediaInfoOnDrop = new("Media info on drop",
			"Show a dropped photo or video's resolution, length and size.");
		public static readonly SettingText NotifyEndpoint = new("Notify endpoint",
			"Let local scripts put notices, tiles and files on the island.");
		public static readonly SettingText NotifyPort = new("Port");
		public static readonly SettingText EverythingSearch = new("Everything file search",
			"Add Everything index matches to Start search when Everything is running.");

		// About and advanced
		public static readonly SettingText Version = new("Copy version");
		public static readonly SettingText AutoCheckForUpdates = new("Check for updates automatically",
			"Check for updates after startup and every few hours. Manual checks still work when this is off.");
		public static readonly SettingText AutoUpdate = new("Update automatically",
			"Download new versions in the background and install them when you quit Glimbar. Glimbar won't restart while you are using it.");
		public static readonly SettingText UpdateSource = new("Update source",
			"Choose where Glimbar checks for updates and downloads them.");
		public static readonly SettingText Updates = new("Updates",
			"Check for updates and download them.");
		public static readonly SettingText AppData = new("App data and logs",
			"Settings, logs and feature data stay on this PC.");
		public static readonly SettingText GitHub = new("GitHub",
			"Source code, release history and the issue tracker.");
		public static readonly SettingText Changelog = new("Changelog",
			"What changed in each released version.");
		public static readonly SettingText License = new("License",
			"GNU Affero General Public License v3.0 (AGPL-3.0-only).");
		public static readonly SettingText Privacy = new("Privacy",
			"What stays on this PC and which optional services leave it.");
		public static readonly SettingText CrashReport = new("Something went wrong?",
			"Save recent logs as a ZIP on your Desktop without sending them.");
		public static readonly SettingText PerformanceDiagnostics = new("Performance diagnostics",
			"Keep timings for the last 600 island frames in memory. Turning this off clears them.");
		public static readonly SettingText FrameTimings = new("Frame timing report",
			"Save P95, P99 and a breakdown of slow frames to your Desktop. No screen content or logs are included.");

		public static string SurfaceOptionHelp(string choice) => choice switch
		{
			"black" => "The default dark surface.",
			"pureblack" => "True black for OLED screens; the island's pixels stay off.",
			"purewhite" => "A clean, solid white surface.",
			"graphite" => "A lighter charcoal black.",
			"glass" => GlassBackdropUnderlay.IsSupported
				? "Translucent glass with a softly lit rim."
				: "Bends and softly blurs what's behind the island, like liquid glass.",
			"acrylic" => "Lets the desktop show through, blurred, like Windows 11 menus.",
			"chroma" => "Liquid metal that shifts with the light.",
			"chromablack" => "Dark liquid metal that shifts with the light.",
			"rose" => "Soft glass with a matching rosé accent and edge.",
			"lavender" => "Soft glass with a matching lavender accent and edge.",
			"peach" => "Soft glass with a matching peach accent and edge.",
			"sakura" => "Soft glass with a matching sakura-pink accent and edge.",
			"candyglass" => "Soft candy glass with its own accent and edge.",
			"christmas" => "Clear glass with snow, lights and holly; snow also falls on the desktop.",
			_ => ""
		};

		public static string ShapeOptionHelp(string choice) => choice switch
		{
			"Island" => "Floats just below the top edge, round all over.",
			"Notch" => "Hangs from the edge and curves into it, like a MacBook notch.",
			_ => ""
		};

		public static string MotionOptionHelp(string choice) => choice switch
		{
			"fluid" => "Moves at your screen's full refresh rate.",
			"balanced" => "Caps motion under 60 fps only while on battery.",
			"saver" => "Keeps motion under 60 fps to save power.",
			_ => ""
		};

		public static string ProgressBarOptionHelp(string choice) => choice switch
		{
			"wave" => "Ripples while playing and lies flat when paused.",
			"pixels" => "Pixels shimmer behind a glowing playhead.",
			"comet" => "Pulses along the line and sheds sparks.",
			"shape" => "Draws the song as bars shaped by its progress.",
			"simple" => "A plain, minimal progress line.",
			"hearts" => "Hearts fill the line one by one.",
			_ => ""
		};

		public static string AltTabStyleOptionHelp(string choice) => choice switch
		{
			"ring" => "Windows sit on a 3D ring that turns.",
			"fan" => "Windows spread like a hand of playing cards.",
			"flip" => "A tilted stack that flips through your windows.",
			_ => ""
		};

		public static string PowerButtonsOptionHelp(string choice) => choice switch
		{
			"auto" => "Shows Windows' power plans when one other than Balanced is on.",
			"modes" => "Shows Windows' three power modes.",
			"plans" => "Shows the power plans from Control Panel, including your PC maker's.",
			_ => ""
		};

		public static string TimeFormatOptionHelp(string choice) => choice switch
		{
			"system" => "Follows Windows' region settings, so a 24-hour PC shows 14:30.",
			"12h" => "Shows times like 2:30 PM.",
			"24h" => "Shows times like 14:30.",
			_ => ""
		};

		public static string MaximizedWindowOptionHelp(string choice) => choice switch
		{
			"Visible" => "Keep the island visible above the window.",
			"Slim" => "Shrink to a thin line and open when you point at it.",
			"Hidden" => "Hide the island until you point at its edge.",
			_ => ""
		};

		public static string UpdateSourceOptionHelp(string choice) => choice switch
		{
			"github" => "Use GitHub Releases only.",
			"gitee" => "Use Gitee Releases only.",
			_ => "Check GitHub and Gitee together, use the newer version, prefer Gitee on a tie, and switch sources if a download fails."
		};

		public static string ScreenLayoutOptionHelp(string choice) => choice switch
		{
			"follow" => "Use the global placement on this screen.",
			"custom" => "Keep a separate position for this screen.",
			_ => ""
		};
	}
}
