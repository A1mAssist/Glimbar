using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private readonly record struct SettingText(string Title, string Description = "");

	// The page builders and search share the same translation keys, including conditional descriptions.
	private static class Labels
	{
		// General
		public static readonly SettingText Language = new("Language",
			"The island, its notices and this window. Changes apply straight away.");
		public static readonly SettingText SlimStrip = new("Slim strip under maximized windows",
			"Collapse to a thin line so the island never covers browser tabs. Rest the cursor on it to open.");
		public static readonly SettingText AppRulesLink = new("Rules for one app",
			"Choose whether to hide the island, keep it visible or show the performance strip for each app.");
		public static readonly SettingText OpenTab = new("When the island opens",
			"Last tab opens the card on the tab you were on when it closed, even after a restart. Music always opens on the music card, or on the widgets while nothing is playing. A tab you have turned off is skipped.");
		public static readonly SettingText RunAtStartup = new("Run at startup", "Start Glimbar when you sign in to Windows.");
		public static SettingText ProcessorDrawing(bool defaultsToProcessor) =>
			new("Draw with the processor", "If a black box shows around the island, or it flickers, your graphics card's driver is the likely cause: the processor draws Glimbar instead. It uses a little more of the processor. "
				+ (defaultsToProcessor ? "On by default with an NVIDIA RTX 50 card, whose drivers can show that black box. " : "")
				+ "Takes effect the next time Glimbar starts (quit it from the tray and open it again).");

		// Accessibility
		public static readonly SettingText TextSize = new("Text size",
			"Text in Settings and Glimbar's other windows. Same as Windows follows Text size in Windows' Accessibility settings.");
		public static readonly SettingText HigherContrastText = new("Higher contrast text",
			"Descriptions and other secondary text are drawn brighter, in these windows and on the island. Same as Windows turns it on with a Windows contrast theme.");
		public static readonly SettingText ReduceMotion = new("Reduce motion",
			"The island opens and closes without bouncing, and does not pulse when something changes. Same as Windows follows Animation effects in Windows settings.");
		public static readonly SettingText KeepNoticesLonger = new("Keep notices longer",
			"Notices, reminders and other messages stay on the island twice as long, so there is time to read them.");

		// Appearance
		public static readonly SettingText GlassBlur = new("Glass blur",
			"How softly Glass and Candy glass blur what's behind the island, its drawers and desktop widgets. Lower is clearer, higher is frostier; the middle is the look Glass has always had.");
		public static readonly SettingText DesktopSnow = new("Snow on the desktop",
			"With the Christmas look, snow falls over your desktop and piles up on your widgets and along the taskbar. Move your pointer through it to brush it away. It stops while windows cover the desktop.");
		public static readonly SettingText DistanceFromTop = new("Distance from top",
			"Space between the top of the screen and the island, or the side of the screen when it sits on a side. The Notch shape always hangs from the edge.");
		public static readonly SettingText Pet = new("Pet",
			"Who lives on the resting island. It walks about, sits, blinks and naps; music, calls and timers take the pill over as usual.");
		public static readonly SettingText Shape = new("Shape",
			"Island floats just below the top edge, round all over. Notch hangs from the edge and curves into it, like a MacBook's.");
		public static readonly SettingText Size = new("Size", "The pill, the card and its text scale together.");
		public static readonly SettingText OpenSize = new("Open size",
			"How big the island grows when it opens. The resting pill stays the same; the open card, its text and controls scale with this.");
		public static readonly SettingText Motion = new("Motion",
			"Fluid moves at your screen's full refresh rate. Battery saver keeps it under 60 frames a second, and Balanced does that only on battery. The island draws nothing while it is still, whichever you pick.");
		public static readonly SettingText Visualizer = new("Visualizer",
			"What plays beside the artwork on the pill while music plays: bars of square pixels, or smooth rounded bars.");
		public static readonly SettingText Corners = new("Corners",
			"How round the corners are, from square to fully round. The pill, the card and the drawers follow it.");
		private static string SurfaceSummary => GlimbarLocalization.Translate(AcrylicWindowTarget.IsSupported()
				? "Glass bends and softly blurs what's behind the island, like liquid glass; Graphite is a lighter black; Acrylic lets the desktop show through, blurred, the way Windows 11's own menus do."
				: "Glass bends and softly blurs what's behind the island, like liquid glass; Graphite is a lighter black.");
		public static SettingText Surface => new("Surface", string.Join(" ",
			SurfaceSummary,
			GlimbarLocalization.Translate("Pure black is true black, for OLED screens: the island's pixels stay off."),
			GlimbarLocalization.Translate("Rosé, Lavender, Peach, Sakura and Candy glass are soft themes: each brings its own accent and edge colour."),
			GlimbarLocalization.Translate("Chroma and Chroma black are liquid metal. Christmas is clear glass with snow, lights and holly that react to your pointer, and snow falls on your desktop.")));
		public static string SurfaceCapture(bool captureEnabled) => GlimbarLocalization.Translate(captureEnabled
			? "Screenshots, recordings, streams and screen sharing show the glass as you see it."
			: "Screenshots taken with PrtScn or Win+Shift+S show the glass. To see behind itself, Glass keeps the island out of recordings and screen sharing; while OBS records or streams it turns to plain glass, so the island shows in your video.");
		public static readonly SettingText Accent = new("Accent", "Colours the visualizer, progress and level bars.");
		public static readonly SettingText AccentCustom = new("Custom colour", "Pick any colour for the accent.");
		public static readonly SettingText RestingFace = new("When resting, show",
			"What the island shows while nothing plays and nothing is going on. Music, calls, downloads and timers still take it over.");
		public static readonly SettingText Background = new("Background",
			"Behind the music card: the cover's colours in soft streaks, or the island's plain surface. The palette button in the card's corner switches it too.");
		public static readonly SettingText ProgressBar = new("Progress bar",
			"How the card shows how far the song has played. Wave ripples while it plays and lies flat when paused; Pixels shimmer behind a glowing head; Comet pulses and sheds sparks; Song shape draws the song as bars; Simple is a plain line; Hearts fill one by one.");

		// Island
		public static readonly SettingText EdgeMargin = new("Edge margin",
			"Distance from the side of the screen when the island is left or right along the top.");
		public static readonly SettingText HeightOnTheSide = new("Height on the side",
			"Where the island sits on the left or right side, from the top of the screen to the bottom. The middle is the least in the way: the corners hold Start, Close and window snapping.");
		public static readonly SettingText Monitor = new("Monitor",
			"The screen the island shows on. Main display follows the one Windows calls main. Every screen puts an island on each one, each reacting to the windows on its own screen. A screen that is unplugged hands the island to the main display until it is back.");
		public static readonly SettingText Position = new("Position",
			"Where the island sits: along the top edge, or upright against the left or right side, where it opens sideways into the same card. On a side another screen touches, the island stays at the top.");
		public static readonly SettingText HiddenUntilHover = new("Hidden until hover",
			"Nothing on screen until you rest the pointer on the island's edge, where it would be; then the card opens as usual. Volume, notifications, reminders and a call or recording in progress still show. Turn on the setting below to also show music while it plays.");
		public static readonly SettingText ShowMediaWhenHidden = new("Show music while hidden",
			"Keep the island visible while music is playing. Paused players and everything else stay hidden until you point at it.");
		public static readonly SettingText OpenDelay = new("Open delay",
			"How long the pointer rests on the island before it opens. Over browser tabs and games it always waits a little longer, so it never pops open on the way past.");
		public static readonly SettingText ReverseScrolling = new("Reverse scrolling on the island",
			"The wheel turns the island's tabs, lists and music volume the other way. Turn it on if you reversed your wheel in your mouse's own app or in Windows, and the island still goes the opposite way to everything else.");
		public static readonly SettingText AnimationSpeed = new("Animation speed",
			"How fast the island and Glimbar's taskbar open, close and change shape once they start. Quick takes about a third less time. How long the island waits before opening is the open delay above.");
		public static readonly SettingText Volume = new("Volume", "Show volume changes in the island.");
		public static SettingText VolumePopup(bool missing) =>
			new("Hide the Windows volume popup", missing
				? "Windows' own volume popup has not been found on this PC yet, so it may still show next to the island. Change the volume once to look again."
				: "Keeps Windows' own volume and brightness popup from appearing; the island is the only readout.");
		public static readonly SettingText Brightness = new("Brightness", "Show screen brightness changes.");
		public static readonly SettingText Battery = new("Battery", "Charging, unplugged and low battery.");
		public static readonly SettingText BluetoothDevices = new("Bluetooth devices",
			"Connect and disconnect, with battery level when the device reports one.");
		public static readonly SettingText CapsLockAndNumLock = new("Caps Lock and Num Lock",
			"Show when Caps Lock, Num Lock or Scroll Lock is turned on or off.");
		public static readonly SettingText SensorIndicator = new("Sensor indicator",
			"A dot on the island while the microphone, camera or screen capture is live.");
		public static readonly SettingText Downloads = new("Downloads",
			"Show files arriving in your Downloads folder, and a readout when one finishes. Works with any browser.");
		public static readonly SettingText Lyrics = new("Lyrics",
			"The line being sung, under the progress bar. To find it, the title, artist, album and length of whatever is playing (browser videos too) go to LRCLIB (lrclib.net), once per song. Off, nothing about what you play leaves your PC.");
		public static readonly SettingText SongTitle = new("Show the song title in the closed island",
			"While music plays, the closed island shows the song's title, and the artist when there is room, between the cover and the bars. The island grows a little wider for it.");
		public static readonly SettingText TimeLeft = new("Time left", "Windows' estimate under the percentage in the battery HUD.");
		public static readonly SettingText MusicFrom = new("Music from",
			"Which apps the music card shows. Choose your music player so videos in the browser and games never take the card over.");
		public static readonly SettingText IgnoreTheseApps = new("Ignore these apps",
			"Rest the pointer on the dot in the open island to see which app is using the microphone, camera or screen. Apps added here never light it.");
		public static readonly SettingText HideFromCaptures = new("Hide from screenshots and recordings",
			"You still see the island; screenshots, screen recordings, streams and screen sharing do not.");
		public static readonly SettingText GlassInRecordings = new("Glass in screenshots and recordings",
			"Glass sees the windows behind it one by one, so screenshots, recordings, streams and NVIDIA Instant Replay show the island with its glass. Windows asks you once to allow it.");

		// Taskbar
		public static readonly SettingText AutoHideOnSide = new("Auto-hide it while the island is on a side",
			"With the island on the left or right side, the taskbar slides away until you push the pointer to the bottom of the screen, so the screen stays clean round the island.");
		public static readonly SettingText HideTheTaskbar = new("Hide the taskbar",
			"Takes Windows' taskbar off the screen, so the island is all there is at the edges and windows get the full height. Start still opens with the Windows key, and Glimbar's settings with the gear in the open island. The taskbar comes back as it was when you turn this off or Glimbar closes.");
		public static readonly SettingText ShowEveryTrayIcon = new("Show every tray icon",
			"All the tray icons sit on the taskbar, none behind the arrow.");
		public static readonly SettingText ChooseWhichIconsShow = new("Choose which icons show",
			"With the setting above off, the taskbar shows the icons turned on under Other system tray icons in Windows' taskbar settings, and keeps the rest behind the arrow.");
		public static readonly SettingText AppsOnOwnScreen = new("Each screen's own apps",
			"Each taskbar shows the apps open on its own screen, with your pins on all of them, and an app started from one opens on its screen. Off, every taskbar shows every app, as Windows' does.");
		public static readonly SettingText OnEveryScreen = new("On every screen",
			"A taskbar along the bottom of each screen, with Start, your apps, the song, the timer, quick settings and the clock. The tray icons stay on the main screen's.");
		public static readonly SettingText HideOverMaximizedWindows = new("Hide over maximized windows",
			"Maximized windows get the whole screen, and Glimbar's taskbar steps aside while one is in front. Push the pointer to the bottom edge to bring it back. Off, windows stop above the taskbar.");
		public static readonly SettingText DockSize = new("Dock size", "How big the icon under the pointer grows.");
		public static readonly SettingText DockEffect = new("Dock effect",
			"Icons grow as the pointer passes over them and make room for each other.");
		public static readonly SettingText TrayDock = new("Magnify the tray, input and clock",
			"The tray icons, input indicator, network, volume, battery, clock and notification bell grow as the pointer passes over them and make room for each other. Off, only the app icons grow.");
		public static readonly SettingText WindowPreviews = new("Window previews",
			"Rest the pointer on an app to see each of its windows live, with its title. Click one to bring it forward, or close it with its X. Clicking an app with several windows shows them so you can choose. Off, a label names the app and a click goes to its next window.");
		public static readonly SettingText TaskbarNumberKeys = new("Windows key + number opens the taskbar's apps",
			"Win+1 to Win+9, and Win+0, bring forward the app at that place on Glimbar's taskbar, as on Windows' own. Turn it off if another program uses those keys: they then go to Windows, or to that program, as before.");
		public static readonly SettingText TaskbarStyle = new("Style",
			"Notch hangs from the bottom edge of the screen, the way the island hangs from the top. Island floats a little above the bottom edge as a rounded pill, the way the island looks.");
		public static readonly SettingText TaskbarPosition = new("Position",
			"Along the bottom of the screen, or down its left or right side. On the island's side, the island moves to the top and the taskbar runs below it, so the two never meet.");
		public static readonly SettingText KeyboardLanguage = new("Keyboard language",
			"Show the active keyboard. For Microsoft Pinyin, click 中 or 英 to switch modes, or 拼 to cycle keyboards.");
		public static readonly SettingText TaskbarMediaControls = new("Media controls",
			"Show playback controls on the taskbar when a media session is available.");
		public static readonly SettingText TaskbarClockSeconds = new("Show seconds",
			"Add seconds to the taskbar clock.");
		public static readonly SettingText GlimbarStart = new("Glimbar Start",
			"Use Glimbar Start with the Start button or Windows key. Manage pinned apps in Windows Start.");
		public static readonly SettingText GlimbarTaskbar = new("Glimbar taskbar",
			"A notch along the bottom of your main screen in place of Windows' taskbar, in the island's look: Start, your pinned and open apps, the song playing and the timer, the tray, quick settings and the clock. Right-click an app to pin it. Windows' taskbar comes back as it was when you turn this off or Glimbar closes.");
		public static readonly SettingText AltTabStyle = new("Style",
			"Ring: your windows on a 3D ring that turns. Fan: spread like a hand of playing cards. Flip 3D: a tilted stack that flips through your windows.");
		public static readonly SettingText CustomAltTabAnimation = new("Custom Alt+Tab animation",
			"Alt+Tab shows your open windows in the style below, the chosen one in front. Tab moves on, let go of Alt to switch, press Esc to stay, or click a window. Off, Windows' own Alt+Tab. It never takes over in a game.");

		// Panels
		public static readonly SettingText NotificationTime = new("Notification time",
			"How long a new notification shows on the closed island before it goes. Rest the pointer on it to open the card on the Notifications tab, or click it to open what it points to.");
		public static SettingText MirrorNotifications(SettingsContext context) =>
			new("Mirror notifications", context switch
			{
				{ IsPackaged: false } => NotificationPackageHint,
				{ NotificationsAllowed: false } => "Allow Glimbar under Settings > Privacy > Notifications, then restart.",
				_ => "New notifications appear in the island. Click one to open the app."
			});
		public static readonly SettingText OnlyInTheIsland = new("Only in the island",
			"Windows still shows its own banner for each app. To see an app's notifications only in the island, open that app in Windows' notification settings and turn off Show notification banners. Leave its notifications on.");
		public static readonly SettingText NotificationsTab = new("Notifications tab",
			"A tab in the card that keeps the last 24 things the island said: notifications, finished exports and recordings, notices from scripts and your phone. Click one to open it.");
		public static readonly SettingText ClockTimes = new("Clock times",
			"Show when each notification came, like 14:32, instead of how long ago, like 22m.");
		public static readonly SettingText FilesTab = new("Files tab",
			"Drop files on the island to park them, drag them out into any app, or send them to your phone. Cleared when Glimbar quits.");
		public static readonly SettingText CapturesOnTheShelf = new("Captures on the shelf",
			"Screenshots, snips and recordings made with Glimbar go onto the shelf as they are saved. Off, they are only saved to your Pictures and Videos folders.");
		public static readonly SettingText SendToPhone = new("Send to phone",
			"Send to phone in the Files tab shows a code. Scan it on the same Wi-Fi to download those files, or send photos, files and text to this PC. Received files go to Downloads\\Glimbar and onto the shelf. No account, nothing leaves your network.");
		public static readonly SettingText CopiedTextOnThePhone = new("Copied text on the phone",
			"The page your phone opens also shows the last few things you copied on this PC, each with a Copy button. Only while the code is open, only on your Wi-Fi. Password managers' copies never show.");
		public static readonly SettingText ClipboardHistory = new("Clipboard history",
			"Keeps copied text in the island, even across a restart, encrypted for your Windows account. Pin a line to keep it for good. Password managers' copies are skipped.");
		public static readonly SettingText CopyNotice = new("Show when you copy",
			"The island says Copied for a moment each time you copy something, in any app. What you copied is not shown.");
		public static readonly SettingText ClipboardLayout = new("Clipboard layout",
			"Cards in a strip that scrolls sideways, or a list in two columns that shows more at once. The button at the Clipboard tab's top right switches it too.");
		public static readonly SettingText EntriesToKeep = new("Entries to keep",
			"Pinned entries do not count, and stay until you remove them.");
		public static readonly SettingText HoursToKeepThem = new("Hours to keep them",
			"Copied text is kept this long, even across a restart.");
		public static readonly SettingText ControlsTab = new("Controls tab",
			"Brightness and volume sliders, switches for Wi-Fi, Bluetooth, night light, focus assist and mute, in the card. Hold Wi-Fi or Bluetooth to pick a network or a device, and night light to set its strength.");
		public static readonly SettingText PowerButtons = new("Power buttons",
			"The row under the switches. Power modes are Windows' own three. Power plans are the ones in Control Panel, the PC maker's included. Automatic shows plans when a plan other than Balanced is on.");
		public static readonly SettingText AddWebsite = new("Add website shortcut",
			"Enter a site address. Turn on the Web tab to see your shortcuts on the island.");
		public static readonly SettingText WebTab = new("Web tab",
			"YouTube Music, YouTube and Spotify in a small browser under the island. Sign in once and it stays. Open any page in it and press Add site to pin it as a tile.");
		public static readonly SettingText LauncherTab = new("Launcher tab",
			"Screenshot, snip and screen recording chips, and six slots that open your apps. Screenshots go to Pictures\\Screenshots, recordings to Videos\\Glimbar; the notice after each one opens the file.");
		public static readonly SettingText TakeScreenshot = new("Full screen", "Minimize Settings and capture all monitors.");
		public static readonly SettingText ScreenRecording = new("Screen recording", "Minimize Settings and start recording, or stop the current recording.");
		public static readonly SettingText ScreenshotLibrary = new("Screenshot library", "Screenshots and snips in Pictures.");
		public static readonly SettingText RecordingLibrary = new("Recording library", "Screen recordings in Videos.");
		public static readonly SettingText RecordYourMicrophone = new("Record your microphone",
			"Screen recordings include your voice from the default microphone. Windows asks once for permission.");
		public static readonly SettingText RecordPcSound = new("Record the PC's sound",
			"Screen recordings include what your PC plays, such as a game, a video or a call, mixed with your microphone when that is on.");
		public static readonly SettingText AddAnExtension = new("Add an extension",
			"Paste its Chrome Web Store link. Extensions that work on the page by themselves fit best (ad blockers, Dark Reader, SponsorBlock): the drawer has no toolbar for extension buttons.");
		public static readonly SettingText LoadAnUnpackedFolder = new("Load an unpacked folder",
			"A folder with a manifest.json, for an extension that isn't in the store.");

		// Widgets
		public static readonly SettingText ClockStyle = new("Clock style", "Applies to the island and desktop.");
		public static readonly SettingText DayClockSize = new("Desktop size");
		public static readonly SettingText DayClockStyle = new("Desktop layout");
		public static readonly SettingText DayClockColour = new("Desktop colour");
		public static readonly SettingText ClearDesktopWidgets = new("Take all widgets off the desktop");
		public static readonly SettingText LockDesktopWidgets = new("Lock desktop widgets",
			"Widgets on the desktop stay where they are and keep their size: dragging one, dragging its corner or scrolling over it does nothing. Their buttons, lists and right-click menu still work. A desktop widget's right-click menu has this switch too.");
		public static readonly SettingText CalendarFeed = new("Calendar feed",
			"Today: a private .ics link from Google Calendar, Outlook or iCloud, or a local .ics file.");
		public static readonly SettingText FocusMinutes = new("Focus minutes", "Pomodoro focus length.");
		public static readonly SettingText BreakMinutes = new("Break minutes");
		public static readonly SettingText Place = new("Place",
			"Conditions from Open-Meteo; only the place leaves your PC. Left empty, the city your time zone is named after is used.");
		public static readonly SettingText Fahrenheit = new("Fahrenheit");
		public static readonly SettingText WeatherLook = new("Weather look",
			"Minimal draws the weather as line icons and plain type, no colour. Colourful tints the tile with the sky and moves it.");
		public static readonly SettingText TimeFormat = new("Time format",
			"System follows Windows (Settings > Time & language > Region), so a PC set to 24 hours shows 14:30. Every clock on the island follows this: the clock widget, the game strip, reminders and event times.");
		public static readonly SettingText WorldClock = new("First city", "Show up to three cities alongside your local time.");
		public static readonly SettingText SecondCity = new("Second city");
		public static readonly SettingText ThirdCity = new("Third city");
		public static readonly SettingText PhotosFolder = new("Photos folder",
			"Where the photo widget finds pictures, subfolders too. Empty uses your Pictures folder; nothing leaves your PC.");
		public static readonly SettingText CountdownDate = new("Countdown date",
			"The day it counts to, written year-month-day, like 2026-12-25.");
		public static readonly SettingText Countdown = new("Countdown",
			"What the Countdown widget counts down to: a trip, an exam, a launch.");
		public static readonly SettingText CurrencyTile = new("Show exchange rates on the island");
		public static readonly SettingText WebsiteTile = new("Show website status on the island");
		public static readonly SettingText PingTile = new("Show ping on the island");
		public static readonly SettingText StatsTile = new("Show system stats on the island");
		public static readonly SettingText Currencies = new("Currencies",
			"The Currency widget's base and up to three others, like USD: INR, EUR. Rates are the European Central Bank's; only the codes leave your PC.");
		public static readonly SettingText SitesToWatch = new("Sites to watch",
			"Up to three sites for the Website check widget, separated by commas. Each is asked once a minute whether it answers.");
		public static readonly SettingText Ping = new("Ping",
			"What the Ping widget pings: an address or a name. A game's server region works too.");
		public static readonly SettingText NetworkSpeed = new("Network speed",
			"In megabytes a second, as file downloads show it, or in megabits, as speed tests and internet plans do. The widgets panel and the strip in fullscreen both follow it.");
		public static readonly SettingText Temperature = new("CPU and GPU temperature",
			"Shown where your PC reports it, in the widgets panel and the strip in fullscreen. Until you pick, it follows the weather's unit.");
		public static readonly SettingText ReminderSound = new("Reminder sound",
			"When one goes off, the island shows it with Snooze and Done. Until you answer, it chimes every 15 seconds for up to a minute.");
		public static readonly SettingText Prices = new("Ticker",
			"Stocks, currency pairs and coins. Type a symbol and press Enter, or pick one below. Add an alert with BTC>70000. No symbols hides the strip.");
		public static readonly SettingText RemindMe = new("Remind me",
			"A time and what it is about: \"20m milk\", \"19:30 call mum\", \"tomorrow 9:00 stand-up\". With no time, it is set for an hour from now.");

		// Wallpaper
		public static readonly SettingText PlayALiveWallpaper = new("Play a live wallpaper",
			"A video of your own plays behind the desktop icons. It plays only while you can see the desktop, on battery too: it pauses under windows and in games, and lets its memory go when nobody has seen it for a minute.");
		public static readonly SettingText Video = new("Video",
			"MP4, MOV, MKV, WebM, WMV or AVI from your own files. It plays without sound, decoded by the graphics card. A video the size of your screen, at 30 frames a second, costs the least.");
		public static readonly SettingText Hue = new("Hue",
			"Turns every colour of the video around the colour wheel: 180 makes blue orange.");
		public static readonly SettingText Saturation = new("Saturation",
			"Less colour to the left, more to the right. 100 is the video as it was made.");
		public static readonly SettingText WallpaperBrightness = new("Brightness", "Darker below 0, lighter above it.");
		public static readonly SettingText Contrast = new("Contrast", "100 is the video as it was made.");
		public static readonly SettingText AsMade = new("As made", "All four back to the video's own colours.");

		// Calls
		public static readonly SettingText CallTimer = new("Call timer",
			"While the microphone is open, the island shows how long you have been talking and a mute switch. Click the mic, or use the hotkey.");
		public static readonly SettingText MicrophoneHUD = new("Microphone HUD",
			"Show a readout whenever the microphone is muted or unmuted, including by other apps.");
		public static readonly SettingText CallTab = new("Call tab",
			"A tab for calls: the call timer, the meeting clock, mute, your speaker and microphone, and a camera mirror that opens only when you press Preview. The camera is released the moment the tab closes.");
		public static readonly SettingText MeetingClock = new("Meeting clock",
			"In a call that overlaps a calendar event, the pill shows how long the meeting has left.");

		// Streaming
		public static readonly SettingText ConnectToOBS = new("Connect to OBS",
			"Turn on OBS controls in the tray and enable OBS hotkeys. Enable the WebSocket server in OBS Studio first.");
		public static readonly SettingText UseObsSettings = new("Use OBS's own settings",
			"On: the port and password are read from OBS on this PC. Off: type them below yourself.");
		public static readonly SettingText ObsPort = new("Port", "Only used with the switch above off.");
		public static readonly SettingText ObsPassword = new("Password",
			"Only used with the switch above off. Leave empty if authentication is off in OBS.");
		public static readonly SettingText ChatOverlay = new("Chat overlay",
			"Turn this on and save a Twitch or YouTube channel to read chat. Turning it off keeps your channels. OBS is optional.");
		public static readonly SettingText TwitchChannel = new("Twitch channel",
			"The channel name or its twitch.tv link. Read only, no sign-in: nothing can be posted.");
		public static readonly SettingText YouTubeChannel = new("YouTube channel",
			"Your @handle, channel link or the live video's link. Chat shows while you are live.");
		public static readonly SettingText ChatPopups = new("Show new messages on the island",
			"Each new message shows for a few seconds while the chat drawer is closed.");
		public static readonly SettingText ChatBackground = new("Background", "The chat drawer's colour.");
		public static readonly SettingText BackgroundOpacity = new("Background opacity",
			"0 is fully transparent: only the messages show, outlined so they stay readable over a game.");
		public static readonly SettingText TextColour = new("Text colour", "Names keep the colour each person picked on Twitch.");
		public static readonly SettingText ChatTextSize = new("Text size");
		public static readonly SettingText ObsStatus = new("OBS on this PC", "Connect to OBS to check its WebSocket settings.");

		// Gaming
		public static readonly SettingText GamerOverlay = new("Gamer overlay",
			"Show a slim FPS, CPU, GPU, RAM and network strip in windowed games. Fullscreen games stay completely hidden.");
		public static readonly SettingText HideInFullscreen = new("Also hide in other fullscreen apps",
			"Fullscreen games hide automatically. Turn this on to hide in fullscreen browsers, videos and presentations too. Leave it off to keep a slim strip in those apps.");
		public static readonly SettingText AlwaysShowStrip = new("Show it everywhere",
			"Keep the strip on the desktop and in other windows. Fullscreen games stay hidden. Hover the strip to open the card.");
		public static readonly SettingText FullscreenApps = new("Every fullscreen app",
			"Show the performance strip over fullscreen browsers, videos and other non-game apps. Fullscreen games stay hidden. Per-app rules take priority.");
		public static readonly SettingText StripBackground = new("Strip background",
			"Black reads over any game. Glass keeps the island's glass over the game, which asks a little more of your PC. None shows only the numbers, with a soft shadow.");
		public static readonly SettingText FPS = new("FPS", "Frames per second of the game in front. Needs the permission above.");
		public static readonly SettingText FrametimeGraph = new("Frametime graph",
			"How long each frame took over the last two seconds, and the newest frames' time. Spikes are stutters. Needs the permission above.");
		public static readonly SettingText CPU = new("CPU");
		public static readonly SettingText GPU = new("GPU");
		public static readonly SettingText RAM = new("RAM");
		public static readonly SettingText Network = new("Network",
			"Download rate. If the strip runs out of room, it goes right after Upload.");
		public static readonly SettingText Upload = new("Upload",
			"Upload rate, for streaming and big uploads. The first to go if the strip runs out of room.");
		public static readonly SettingText Clock = new("Clock",
			"The strip shrinks to fit what you keep; turn everything off and it stays hidden in games.");
		public static readonly SettingText UsageBars = new("Usage bars",
			"A small bar of the load next to CPU, GPU and RAM. The strip grows to fit them; on a narrow screen they give way before any reading.");
		public static readonly SettingText PerAppRules = new("Per-app rules",
			"Pick an app and what the island does while it is in front, then press Save.");
		public static readonly SettingText FpsAllowed = new("FPS counter",
			"Ready. The overlay counts the game's frames while it is on screen.");
		public static readonly SettingText FpsPending = new("FPS counter",
			"Permission granted. Windows applies it at your next sign-in: sign out and back in (or restart), then the overlay shows FPS.");
		public static readonly SettingText FpsPermission = new("FPS counter",
			"Needs a one-time permission: adds you to the Performance Log Users group (Windows asks for admin approval once).");

		// AI agents
		public static readonly SettingText ShowAgents = new("Show AI agents",
			"Claude Code, Codex, Antigravity, Hermes and your own agents on the island: the pill shows what an agent is doing, a notice says when it needs you, and the Agents tab lists every session. Click one to bring its terminal forward.");
		public static readonly SettingText AgentNotifications = new("Tell me when one finishes",
			"A notice when an agent ends its turn, not only when it needs you.");
		public static readonly SettingText ClaudeCode = new("Claude Code",
			"Adds HTTP hooks to Claude Code's settings.json, so it tells the island as it works. Needs Claude Code 2.1.63 or later.");
		public static readonly SettingText Codex = new("Codex",
			"Adds hooks to Codex's hooks.json. Codex asks you to trust new hooks once: type /hooks in Codex and trust Glimbar's.");
		public static readonly SettingText Antigravity = new("Antigravity",
			"Adds hooks to Antigravity's hooks.json, for the app and the CLI. They load in the next conversation; /hooks in the CLI lists them. Glimbar never answers for a tool: Antigravity still asks you.");
		public static readonly SettingText AddAnAgent = new("Add an agent", "The name it shows under on the island.");

		// Tools
		public static readonly SettingText ExportFolders = new("Export folders",
			"Where your editor writes its renders, separated by semicolons. A file growing there shows in the pill with its size, speed and time, and a HUD says when it is done.");
		public static readonly SettingText NightLightWarning = new("Night light warning",
			"When Photoshop, Lightroom, Premiere, Resolve, Capture One, Affinity, GIMP, Krita or Blender is in front with Night light on, the island says so; one click turns it off.");
		public static readonly SettingText MediaInfoOnDrop = new("Media info on drop",
			"Drop a photo or video on the shelf and the island shows its resolution, length and size.");
		public static readonly SettingText NotifyEndpoint = new("Notify endpoint",
			"Lets your scripts and builds put a line on the island, a tile in the card, or a finished file on the shelf. Only programs on this PC can reach it; browsers are refused. Examples below.");
		public static readonly SettingText NotifyPort = new("Port");
		public static readonly SettingText EverythingSearch = new("Everything file search",
			"Use the Everything app's index to add matching files to Start search. Everything must be running; recently used files and Explorer search stay available.");

		// About and advanced
		public static readonly SettingText Version = new("Copy version");
		public static readonly SettingText CrashReport = new("Something went wrong?",
			"Saves recent logs to a ZIP file on your desktop without sending them.");
	}
}
