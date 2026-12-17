using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private readonly record struct SettingText(string Title, string Description = "", string Details = "");

	// The page builders and search share the same translation keys, including conditional descriptions.
	private static class Labels
	{
		// General
		public static readonly SettingText Language = new("Language",
			"Language for the island, notices and this window.");
		public static readonly SettingText SlimStrip = new("Slim strip under maximized windows",
			"Collapse to a thin line under maximized windows; point at it to open.");
		public static readonly SettingText AppRulesLink = new("Rules for one app",
			"Set what the island does while a chosen app is in front.");
		public static readonly SettingText Tour = new("Glimbar tour",
			"Replay the quick tour of the island and its main features.");
		public static readonly SettingText OpenTab = new("When the island opens",
			"Choose which card the island shows when it opens.",
			"Last tab opens the card on the tab you were on when it closed, even after a restart. Music always opens on the music card, or on the widgets while nothing is playing. A tab you have turned off is skipped.");
		public static readonly SettingText RunAtStartup = new("Run at startup", "Start Glimbar when you sign in to Windows.");
		public static SettingText ProcessorDrawing(bool defaultsToProcessor) =>
			new("Draw with the processor",
				"Use the CPU to avoid graphics glitches; takes effect after restarting.",
				"If a black box shows around the island, or it flickers, your graphics card's driver is the likely cause: the processor draws Glimbar instead. It uses a little more of the processor. "
				+ (defaultsToProcessor ? "On by default with an NVIDIA RTX 50 card, whose drivers can show that black box. " : "")
				+ "Takes effect the next time Glimbar starts (quit it from the tray and open it again).");

		// Accessibility
		public static readonly SettingText TextSize = new("Text size",
			"Size of text in Settings and Glimbar's other windows.",
			"Text in Settings and Glimbar's other windows. Same as Windows follows Text size in Windows' Accessibility settings.");
		public static readonly SettingText HigherContrastText = new("Higher contrast text",
			"Brighten secondary text in Settings and on the island.",
			"Descriptions and other secondary text are drawn brighter, in these windows and on the island. Same as Windows turns it on with a Windows contrast theme.");
		public static readonly SettingText ReduceMotion = new("Reduce motion",
			"Remove opening bounces and change pulses.",
			"The island opens and closes without bouncing, and does not pulse when something changes. Same as Windows follows Animation effects in Windows settings.");
		public static readonly SettingText KeepNoticesLonger = new("Keep notices longer",
			"Keep notices and reminders visible twice as long.");

		// Appearance
		public static readonly SettingText GlassBlur = new("Glass blur",
			"Adjust how strongly Glass surfaces blur behind the island.",
			"How softly Glass and Candy glass blur what's behind the island, its drawers and desktop widgets. Lower is clearer, higher is frostier; the middle is the look Glass has always had.");
		public static readonly SettingText DesktopSnow = new("Snow on the desktop",
			"Let snow fall over the desktop, widgets and taskbar.",
			"With the Christmas look, snow falls over your desktop and piles up on your widgets and along the taskbar. Move your pointer through it to brush it away. It stops while windows cover the desktop.");
		public static readonly SettingText DistanceFromTop = new("Distance from top",
			"Gap between the island and the nearest screen edge.",
			"Space between the top of the screen and the island, or the side of the screen when it sits on a side. The Notch shape always hangs from the edge.");
		public static readonly SettingText Pet = new("Pet",
			"Choose the pet shown on the resting island.");
		public static readonly SettingText Shape = new("Shape",
			"Choose a floating Island or an edge-hanging Notch.",
			"Island floats just below the top edge, round all over. Notch hangs from the edge and curves into it, like a MacBook's.");
		public static readonly SettingText Size = new("Size", "The pill, the card and its text scale together.");
		public static readonly SettingText OpenSize = new("Open size",
			"Scale the open card; the resting pill stays the same.");
		public static readonly SettingText Motion = new("Motion",
			"Balance motion smoothness against power use.",
			"Fluid moves at your screen's full refresh rate. Battery saver keeps it under 60 frames a second, and Balanced does that only on battery. The island draws nothing while it is still, whichever you pick.");
		public static readonly SettingText Visualizer = new("Visualizer",
			"Pick pixel bars or smooth bars beside the artwork.");
		public static readonly SettingText VisualizerColor = new("Visualizer colour",
			"Use the theme accent or colours from the cover artwork.");
		public static readonly SettingText Corners = new("Corners",
			"Adjust how round the pill, card and drawers are.");
		private static string SurfaceSummary => GlimbarLocalization.Translate(AcrylicWindowTarget.IsSupported()
				? "Glass bends and softly blurs what's behind the island, like liquid glass; Graphite is a lighter black; Acrylic lets the desktop show through, blurred, the way Windows 11's own menus do."
				: "Glass bends and softly blurs what's behind the island, like liquid glass; Graphite is a lighter black.");
		public static SettingText Surface => new("Surface style",
			"Choose the island's material, colour and transparency.",
			string.Join(" ",
				SurfaceSummary,
				GlimbarLocalization.Translate("Pure black is true black, for OLED screens: the island's pixels stay off."),
				GlimbarLocalization.Translate("Rosé, Lavender, Peach, Sakura and Candy glass are soft themes: each brings its own accent and edge colour."),
				GlimbarLocalization.Translate("Chroma and Chroma black are liquid metal. Christmas is clear glass with snow, lights and holly that react to your pointer, and snow falls on your desktop.")));
		public static string SurfaceCapture(bool captureEnabled) => GlimbarLocalization.Translate(captureEnabled
			? "Screenshots, recordings, streams and screen sharing show the glass as you see it."
			: "Screenshots taken with PrtScn or Win+Shift+S show the glass. To see behind itself, Glass keeps the island out of recordings and screen sharing.");
		public static readonly SettingText Accent = new("Accent", "Colours the visualizer, progress and level bars.");
		public static readonly SettingText AccentCustom = new("Custom colour", "Pick any colour for the accent.");
		public static readonly SettingText RestingFace = new("When resting, show",
			"Choose what the island shows while nothing is active.",
			"What the island shows while nothing plays and nothing is going on. Music, calls, downloads and timers still take it over.");
		public static readonly SettingText Background = new("Background",
			"Use cover-coloured streaks or the plain island surface behind the music card.");
		public static readonly SettingText ProgressBar = new("Progress bar",
			"Choose the playback progress animation on the music card.",
			"How the card shows how far the song has played. Wave ripples while it plays and lies flat when paused; Pixels shimmer behind a glowing head; Comet pulses and sheds sparks; Song shape draws the song as bars; Simple is a plain line; Hearts fill one by one.");

		// Island
		public static readonly SettingText EdgeMargin = new("Edge margin",
			"Gap from the side edge when the island sits at the top left or right.");
		public static readonly SettingText HeightOnTheSide = new("Height on the side",
			"Set the island's vertical position on a side; the middle stays clearest.");
		public static readonly SettingText Monitor = new("Monitor",
			"Choose which screen shows the island.",
			"The screen the island shows on. Main display follows the one Windows calls main. Every screen puts an island on each one, each reacting to the windows on its own screen. A screen that is unplugged hands the island to the main display until it is back.");
		public static readonly SettingText Position = new("Position",
			"Choose the top edge or the left or right side.");
		public static readonly SettingText HiddenUntilHover = new("Hidden until hover",
			"Show the island only when you point at its edge.",
			"Nothing on screen until you rest the pointer on the island's edge, where it would be; then the card opens as usual. Volume, notifications, reminders and a call or recording in progress still show. Turn on Show music while hidden to also show music while it plays.");
		public static readonly SettingText ShowMediaWhenHidden = new("Show music while hidden",
			"Keep the island visible while music plays in hover-only mode.");
		public static readonly SettingText OpenDelay = new("Open delay",
			"Wait before opening while the pointer rests on the island.",
			"How long the pointer rests on the island before it opens. Over browser tabs and games it always waits a little longer, so it never pops open on the way past.");
		public static readonly SettingText ReverseScrolling = new("Reverse scrolling on the island",
			"Reverse wheel scrolling on the island.",
			"The wheel turns the island's tabs, lists and music volume the other way. Turn it on if you reversed your wheel in your mouse's own app or in Windows, and the island still goes the opposite way to everything else.");
		public static readonly SettingText AnimationSpeed = new("Animation speed",
			"Choose how quickly the interface animates.",
			"How fast the island and Glimbar's taskbar open, close and change shape once they start. Quick takes about a third less time. How long the island waits before opening is set by Open delay.");
		public static readonly SettingText Volume = new("Volume", "Show volume changes in the island.");
		public static SettingText VolumePopup(bool missing) =>
			new("Hide Windows' volume popup", missing
				? "Windows has not exposed its volume popup yet; change volume once to retry."
				: "Use the island as the only volume and brightness readout.");
		public static readonly SettingText Brightness = new("Brightness", "Show screen brightness changes.");
		public static readonly SettingText Battery = new("Battery", "Charging, unplugged and low battery.");
		public static readonly SettingText BluetoothDevices = new("Bluetooth devices",
			"Show Bluetooth connections and reported battery levels.");
		public static readonly SettingText CapsLockAndNumLock = new("Caps Lock and Num Lock",
			"Show Caps Lock, Num Lock and Scroll Lock changes.");
		public static readonly SettingText SensorIndicator = new("Sensor indicator",
			"Show a dot while the microphone, camera or screen capture is active.");
		public static readonly SettingText Downloads = new("Downloads",
			"Show downloads arriving and a readout when each finishes.");
		public static readonly SettingText Lyrics = new("Lyrics",
			"Show synced lyrics under the progress bar.",
			"The line being sung, under the progress bar. To find it, the title, artist, album and length of whatever is playing (browser videos too) go to LRCLIB (lrclib.net), once per song. Off, nothing about what you play leaves your PC.");
		public static readonly SettingText SongTitle = new("Song title in the closed pill",
			"Show the song and artist while music plays in the closed pill.",
			"While music plays, the closed island shows the song's title, and the artist when there is room, between the cover and the bars. The island grows a little wider for it.");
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
			"Glass sees the windows behind it one by one, so screenshots, recordings, streams and NVIDIA Instant Replay show the island with its glass. Windows asks you once to allow it.");

		// Taskbar
		public static readonly SettingText AutoHideOnSide = new("Auto-hide on a side",
			"Hide the taskbar while the island is on a side; point down to reveal it.",
			"With the island on the left or right side, the taskbar slides away until you push the pointer to the bottom of the screen, so the screen stays clean round the island.");
		public static readonly SettingText HideTheTaskbar = new("Hide Windows' taskbar",
			"Replace Windows' taskbar with Glimbar while the custom taskbar is off.",
			"Takes Windows' taskbar off the screen, so the island is all there is at the edges and windows get the full height. Start still opens with the Windows key, and Glimbar's settings with the gear in the open island. The taskbar comes back as it was when you turn this off or Glimbar closes.");
		public static readonly SettingText ShowEveryTrayIcon = new("Show every tray icon",
			"Show all tray icons on the taskbar instead of hiding some behind the arrow.");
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
			"Rest the pointer on an app to see each of its windows live, with its title. Click one to bring it forward, or close it with its X. Clicking an app with several windows shows them so you can choose. Off, a label names the app and a click goes to its next window.");
		public static readonly SettingText TaskbarNumberKeys = new("Win+number switches taskbar apps",
			"Open pinned taskbar apps with Win+1 to Win+0.",
			"Win+1 to Win+9, and Win+0, bring forward the app at that place on Glimbar's taskbar, as on Windows' own. Turn it off if another program uses those keys: they then go to Windows, or to that program, as before.");
		public static readonly SettingText TaskbarStyle = new("Style",
			"Choose a bottom Notch or a floating Island taskbar.");
		public static readonly SettingText TaskbarPosition = new("Position",
			"Place the taskbar on the bottom, left or right edge.");
		public static readonly SettingText KeyboardLanguage = new("Keyboard language",
			"Show the active keyboard and input-mode controls.");
		public static readonly SettingText TaskbarMediaControls = new("Media controls",
			"Show playback controls on the taskbar when media is active.");
		public static readonly SettingText TaskbarClockSeconds = new("Show seconds",
			"Show seconds in the taskbar clock.");
		public static readonly SettingText GlimbarStart = new("Glimbar Start",
			"Open Glimbar Start from the Start button or Windows key.");
		public static readonly SettingText GlimbarTaskbar = new("Glimbar taskbar",
			"Replace Windows' taskbar with Glimbar on the main screen.",
			"A notch along the bottom of your main screen in place of Windows' taskbar, in the island's look: Start, your pinned and open apps, the song playing and the timer, the tray, quick settings and the clock. Right-click an app to pin it. Windows' taskbar comes back as it was when you turn this off or Glimbar closes.");
		public static readonly SettingText AltTabStyle = new("Style",
			"Choose how open windows are arranged in Alt+Tab.",
			"Ring: your windows on a 3D ring that turns. Fan: spread like a hand of playing cards. Flip 3D: a tilted stack that flips through your windows.");
		public static readonly SettingText CustomAltTabAnimation = new("Custom Alt+Tab animation",
			"Use a custom Alt+Tab window switcher.",
			"Alt+Tab shows your open windows in the style below, the chosen one in front. Tab moves on, let go of Alt to switch, press Esc to stay, or click a window. Off, Windows' own Alt+Tab. It never takes over in a game.");

		// Panels
		public static readonly SettingText NotificationTime = new("Notification time",
			"Set how long new notifications stay on the closed island.");
		public static SettingText MirrorNotifications(SettingsContext context) =>
			new("Mirror notifications", context switch
			{
				{ IsPackaged: false } => NotificationPackageHint,
				{ NotificationsAllowed: false } => "Allow Glimbar notifications in Windows Settings, then restart.",
				_ => "Show new Windows notifications in the island."
			});
		public static readonly SettingText OnlyInTheIsland = new("Island-only notifications",
			"Learn how to hide Windows banners while keeping notifications.",
			"Windows still shows its own banner for each app. To see an app's notifications only in the island, open that app in Windows' notification settings and turn off Show notification banners. Leave its notifications on.");
		public static readonly SettingText NotificationsTab = new("Notifications tab",
			"Keep recent alerts, exports and other activity in a Notifications tab.",
			"A tab in the card that keeps the last 24 things the island said: notifications, finished exports and recordings, notices from scripts and your phone. Click one to open it.");
		public static readonly SettingText ClockTimes = new("Clock times",
			"Show notification clock times instead of elapsed time.");
		public static readonly SettingText FilesTab = new("Files tab",
			"Keep dropped files in a Files tab until Glimbar quits.",
			"Drop files on the island to park them, drag them out into any app, or send them to your phone. Cleared when Glimbar quits.");
		public static readonly SettingText CapturesOnTheShelf = new("Captures on the shelf",
			"Put new Glimbar captures on the shelf as well as saving them.");
		public static readonly SettingText SendToPhone = new("Send to phone",
			"Share files and receive files from your phone over local Wi-Fi.",
			"Send to phone in the Files tab shows a code. Scan it on the same Wi-Fi to download those files, or send photos, files and text to this PC. Received files go to Downloads\\Glimbar and onto the shelf. No account, nothing leaves your network.");
		public static readonly SettingText CopiedTextOnThePhone = new("Copied text on the phone",
			"Show recent copied text on the phone page while its code is open.");
		public static readonly SettingText ClipboardHistory = new("Clipboard history",
			"Keep copied text, files and images encrypted on this PC.",
			"Save copied text, files and images on this PC, even across a restart, encrypted for your Windows account. Turning it off pauses new captures and keeps items already saved. Password managers' copies are skipped.");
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
			"Add brightness, volume, connectivity and power controls to the card.",
			"Brightness and volume sliders, switches for Wi-Fi, Bluetooth, night light, focus assist and mute, in the card. Hold Wi-Fi or Bluetooth to pick a network or a device, and night light to set its strength.");
		public static readonly SettingText PowerButtons = new("Power buttons",
			"Choose which power controls appear below the quick switches.",
			"The row under the switches. Power modes are Windows' own three. Power plans are the ones in Control Panel, the PC maker's included. Automatic shows plans when a plan other than Balanced is on.");
		public static readonly SettingText LauncherTab = new("Launcher tab",
			"Add capture buttons and six app launcher slots to the card.",
			"Screenshot, snip and screen recording chips, and six slots that open your apps. Screenshots go to Pictures\\Screenshots, recordings to Videos\\Glimbar; the notice after each one opens the file.");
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
		public static readonly SettingText LockDesktopWidgets = new("Lock desktop widgets",
			"Lock desktop widgets in place and at their current size.",
			"Widgets on the desktop stay where they are and keep their size: dragging one, dragging its corner or scrolling over it does nothing. Their buttons, lists and right-click menu still work. A desktop widget's right-click menu has this switch too.");
		public static readonly SettingText CalendarFeed = new("Calendar feed",
			"Link a private .ics calendar feed or local file for Today.",
			"Today: a private .ics link from Google Calendar, Outlook or iCloud, or a local .ics file.");
		public static readonly SettingText FocusMinutes = new("Focus minutes",
			"Set the default focus length in minutes.");
		public static readonly SettingText BreakMinutes = new("Break minutes",
			"Set the default break length in minutes.");
		public static readonly SettingText Place = new("Place",
			"Set the weather location; leave empty to locate through Windows.",
			"Conditions from Open-Meteo; only the place or coordinates leave your PC. Left empty, Glimbar locates this PC through Windows; if location is off, pick a city here.");
		public static readonly SettingText Fahrenheit = new("Fahrenheit",
			"Show weather temperatures in Fahrenheit.");
		public static readonly SettingText WeatherLook = new("Weather look",
			"Choose a minimal or colourful weather tile style.");
		public static readonly SettingText TimeFormat = new("Time format",
			"Choose how times appear across the island and widgets.",
			"System follows Windows (Settings > Time & language > Region), so a PC set to 24 hours shows 14:30. Every clock on the island follows this: the clock widget, the game strip, reminders and event times.");
		public static readonly SettingText WorldClock = new("First city",
			"Choose the first city shown beside local time.");
		public static readonly SettingText SecondCity = new("Second city",
			"Choose a second city or leave empty.");
		public static readonly SettingText ThirdCity = new("Third city",
			"Choose a third city or leave empty.");
		public static readonly SettingText PhotosFolder = new("Photos folder",
			"Choose the photo widget folder; empty uses Pictures.",
			"Where the photo widget finds pictures, subfolders too. Empty uses your Pictures folder; nothing leaves your PC.");
		public static readonly SettingText CountdownDate = new("Countdown date",
			"Set the target day as year-month-day, like 2026-12-25.");
		public static readonly SettingText Countdown = new("Countdown",
			"Name what the Countdown widget counts down to.");
		public static readonly SettingText CurrencyTile = new("Show exchange rates on the island");
		public static readonly SettingText WebsiteTile = new("Show website status on the island");
		public static readonly SettingText PingTile = new("Show ping on the island");
		public static readonly SettingText StatsTile = new("Show system stats on the island");
		public static readonly SettingText Currencies = new("Currencies",
			"Set the base currency and up to three others to display.",
			"The Currency widget's base and up to three others, like USD: INR, EUR. Rates are the European Central Bank's; only the codes leave your PC.");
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
			"A video of your own plays behind the desktop icons. It plays only while you can see the desktop, on battery too: it pauses under windows and in games, and lets its memory go when nobody has seen it for a minute.");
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
			"Show performance metrics while playing windowed games.");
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
			"Show Claude Code, Codex, Antigravity and custom agents on the island.",
			"Claude Code, Codex, Antigravity and your own agents on the island: the pill shows what an agent is doing, a notice says when it needs you, and the Agents tab lists every session. Click one to bring its terminal forward.");
		public static readonly SettingText AgentNotifications = new("Tell me when one finishes",
			"Notify also when an agent finishes without asking for input.");
		public static readonly SettingText ClaudeCode = new("Claude Code",
			"Connect Claude Code 2.1.63 or later through its HTTP hooks.");
		public static readonly SettingText Codex = new("Codex",
			"Connect Codex through its hooks file; trust Glimbar once in /hooks.");
		public static readonly SettingText Antigravity = new("Antigravity",
			"Connect the Antigravity app and CLI through its hooks file.");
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
		public static readonly SettingText Updates = new("Updates",
			"Check GitHub Releases and download updates only when you ask.");
		public static readonly SettingText CrashReport = new("Something went wrong?",
			"Save recent logs as a ZIP on your Desktop without sending them.");
	}
}
