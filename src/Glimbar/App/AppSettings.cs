using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Motion;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Updates;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	public const int MinSize = 70;
	public const int MaxSize = 150;
	public const int MinOpenSize = 80;
	public const int MaxOpenSize = 130;
	public const int MinLaunchpadIconSize = 70;
	public const int MaxLaunchpadIconSize = 130;
	public const int MinTaskbarScale = 85;
	public const int MaxTaskbarScale = 125;
	public const int TaskbarScaleStep = 5;
	public const int DefaultTaskbarScale = 100;
	public const int MinTaskbarIconScale = 75;
	public const int MaxTaskbarIconScale = 125;
	public const int TaskbarIconScaleStep = 5;
	public const int DefaultTaskbarIconScale = 100;
	public const int DefaultTopGap = 6;
	public const int MinTopGap = 0;
	public const int MaxTopGap = 60;
	public const int CurrentSettingsSchema = 2;

	// Visibility and system flyouts
	public MaximizedIslandMode MaximizedWindowMode { get; set; } = MaximizedIslandMode.Slim;
	// Legacy switch kept in sync for settings written by schema 1.
	public bool SlimWhenCovered { get; set; } = true;
	public bool HideInFullscreen { get; set; }
	public bool HideFromCaptures { get; set; }
	public bool GlassInRecordings { get; set; }
	public bool ReplaceVolumeFlyout { get; set; } = true;

	internal AppSettings WithMaximizedWindowMode(MaximizedIslandMode mode) => this with
	{
		MaximizedWindowMode = mode,
		SlimWhenCovered = mode == MaximizedIslandMode.Slim
	};
	public bool ShowVolumeHud { get; set; } = true;
	public bool ShowBrightnessHud { get; set; } = true;
	public bool ShowBatteryHud { get; set; } = true;
	public bool ShowBluetoothHud { get; set; } = true;
	public bool ShowLockKeysHud { get; set; } = true;
	public bool ShowPeripheralLowBatteryHud { get; set; } = true;
	public bool ShowUsbHud { get; set; } = true;
	public bool ShowInputSwitchHud { get; set; } = true;
	public bool ProcessorDrawing { get; set; }
	public bool CardDrawing { get; set; }

	// Wallpaper and displays
	public bool LiveWallpaper { get; set; }
	public bool TaskbarEveryScreen { get; set; } = true;
	public bool TaskbarAppsOnOwnScreen { get; set; } = true;
	public string LiveWallpaperFile { get; set; } = "";
	public int LiveWallpaperHue { get; set; }
	public int LiveWallpaperSaturation { get; set; } = 100;
	public int LiveWallpaperBrightness { get; set; }
	public int LiveWallpaperContrast { get; set; } = 100;

	// Notifications and onboarding
	public bool NoticeClockTime { get; set; }
	public bool WindowsNotificationMirror { get; set; }
	public bool WindowsNotificationTakeover { get; set; }
	public bool WindowsNotificationHideBody { get; set; }
	public IReadOnlyList<string> WindowsNotificationBlockedApps { get; set; } = [];
	public bool NotificationsInFullscreen { get; set; }
	// Reads only the taskbar flashing state, so it works without Windows notification permission.
	public bool TaskbarFlashAlerts { get; set; } = true;
	public bool HasSeenWelcome { get; set; }
	public bool HasSeenExclusiveHint { get; set; }

	// Updates
	public string? LastSeenRelease { get; set; }
	public bool AutoCheckForUpdates { get; set; } = true;
	public bool AutoUpdate { get; set; }
	public string UpdateSource { get; set; } = UpdateSourceRules.Auto;

	// Appearance and animation
	public string Surface { get; set; } = ThemePalette.DefaultSurfaceKey;
	public bool HasSeenReplayGlassBox { get; set; }
	public string Accent { get; set; } = ThemePalette.DefaultAccentKey;
	// The #RRGGBB value used when Accent is ThemePalette.CustomAccentKey.
	public string AccentCustom { get; set; } = ThemePalette.DefaultCustomAccent;
	public int GlassBlur { get; set; } = 50;
	public IslandPosition Position { get; set; }
	public IslandShape Shape { get; set; }
	public int CornerRoundness { get; set; } = 100;
	public int Size { get; set; } = 100;
	public int OpenSize { get; set; } = 100;
	public string Motion { get; set; } = "balanced";
	public string Visualizer { get; set; } = "pixels";
	// "cover" takes the compact visualizer colour from the album art; "theme" uses the app accent.
	public string VisualizerColor { get; set; } = "cover";
	public string MusicBackground { get; set; } = "album";
	public string ProgressBar { get; set; } = "simple";
	// Missing in older files; a lower value runs the legacy defaults migration once.
	public int SettingsSchema { get; set; }
	public string AnimationSpeed { get; set; } = "normal";
	public bool NetworkInBits { get; set; }
	public bool? StatsFahrenheit { get; set; }
	public string CpuTemperatureMode { get; set; } = "off";

	// Agent activity
	public bool AgentsEnabled { get; set; }
	public bool AgentsNotifyDone { get; set; } = true;
	public IReadOnlyList<string> CustomAgents { get; set; } = [];

	// Layout and accessibility
	public float OpenScale => Math.Clamp(OpenSize, MinOpenSize, MaxOpenSize) / 100f;
	public double WindowTextSize { get; set; }
	public bool? HigherContrast { get; set; }
	public bool? ReduceMotion { get; set; }
	public bool LongerNotices { get; set; }
	public int EdgeMargin { get; set; } = 24;
	public int TopGap { get; set; } = DefaultTopGap;
	public float TopGapDip => Math.Clamp(TopGap, MinTopGap, MaxTopGap);
	public int HorizontalPosition { get; set; } = 50;
	public int HorizontalPositionPercent => Math.Clamp(HorizontalPosition, 0, 100);
	public int SidePosition { get; set; } = 50;
	public int SidePositionPercent => Math.Clamp(SidePosition, 0, 100);
	public bool AllMonitors { get; set; }
	public IReadOnlyDictionary<string, IslandMonitorPlacement> MonitorPlacements { get; set; }
		= new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);

	// Menu bar
	public bool MacMenuBar { get; set; }
	public string MenuBarCoexistence { get; set; } = "smart";
	public bool MenuBarTransparent { get; set; }
	public string MenuBarGlassTone { get; set; } = "auto";
	public bool MenuBarShowAppName { get; set; } = true;
	public bool MenuBarShowTray { get; set; } = true;
	public bool MenuBarMonochromeTray { get; set; } = true;
	internal const int MaxMenuBarTrayLimit = 20;
	public int MenuBarTrayLimit { get; set; } = -1;
	public bool MenuBarShowClock { get; set; } = true;
	public bool MenuBarShowNotifications { get; set; } = true;
	public bool MenuBarShowNetwork { get; set; } = true;
	public bool MenuBarShowBluetooth { get; set; } = true;
	public bool MenuBarShowVolume { get; set; } = true;
	public bool MenuBarShowBattery { get; set; } = true;
	public string MenuBarBatteryPercent { get; set; } = "auto";
	public bool MenuBarShowDate { get; set; } = true;
	public bool MenuBarShowWeekday { get; set; } = true;

	// Taskbar and Start
	public bool HideTaskbar { get; set; }
	public bool AutoHideTaskbarOnSide { get; set; }
	public bool CustomTaskbar { get; set; }
	public bool TaskbarAutoHide { get; set; } = true;
	public bool TaskbarDock { get; set; } = true;
	public bool TaskbarTrayDock { get; set; } = true;
	public bool TaskbarNumberKeys { get; set; } = true;
	public int TaskbarScale { get; set; } = DefaultTaskbarScale;
	public int TaskbarIconScale { get; set; } = DefaultTaskbarIconScale;
	public int TaskbarDockSize { get; set; } = 140;
	public bool TaskbarPreviews { get; set; } = true;
	public bool TaskbarMediaControls { get; set; } = true;
	public bool TaskbarFocusTimer { get; set; }
	public bool TaskbarClockSeconds { get; set; }
	public bool AltTabAnimation { get; set; }
	public string AltTabStyle { get; set; } = "ring";
	[JsonConverter(typeof(OptInConverter))]
	public bool TaskViewEnabled { get; set; }
	[JsonConverter(typeof(OptInConverter))]
	public bool TouchpadGestures { get; set; }
	public IReadOnlyList<TaskbarPin>? TaskbarPins { get; set; }
	public IReadOnlyList<string> TaskbarAppOrder { get; set; } = [];
	public IReadOnlyList<string> TaskbarTrayOrder { get; set; } = [];
	public IReadOnlyDictionary<string, bool> TaskbarTrayVisibility { get; set; } = new Dictionary<string, bool>();
	public bool OwnStart { get; set; } = true;
	public string TaskbarStyle { get; set; } = "notch";
	public string TaskbarPosition { get; set; } = "bottom";
	public IReadOnlyList<string>? StartPins { get; set; }
	public bool EverythingSearch { get; set; } = true;
	public bool TaskbarAllTrayIcons { get; set; }
	public bool TaskbarInputLanguage { get; set; } = true;
	public IReadOnlyList<string>? TaskbarWindowsPins { get; set; }

	public static int NormalizeTaskbarScale(int value) =>
		NormalizeTaskbarStep(value, MinTaskbarScale, MaxTaskbarScale, TaskbarScaleStep);

	public static int NormalizeTaskbarIconScale(int value) =>
		NormalizeTaskbarStep(value, MinTaskbarIconScale, MaxTaskbarIconScale, TaskbarIconScaleStep);

	private static int NormalizeTaskbarStep(int value, int minimum, int maximum, int step)
	{
		double steps = Math.Round(((double)value - minimum) / step);
		double snapped = minimum + steps * step;
		return (int)Math.Clamp(snapped, minimum, maximum);
	}

	// Display, interaction and media
	public string Monitor { get; set; } = "";
	public int HoverDelayMs { get; set; } = 150;
	public int SlimHoverDelayMs { get; set; } = 400;
	public int OverlayHoverDelayMs { get; set; } = 600;
	public bool MinimalStrip { get; set; }
	public bool OledPixelShift { get; set; }
	public bool AvoidWindowControls { get; set; } = true;
	public bool HiddenUntilHover { get; set; }
	public bool ShowMediaWhenHidden { get; set; }
	public bool ReverseIslandScroll { get; set; }
	public bool ShowLyrics { get; set; }
	public bool TitleInPill { get; set; }
	public string IdleShows { get; set; } = "empty";
	public string IdlePet { get; set; } = "cat";
	public string IdlePetName { get; set; } = "";
	public string IdlePetColor { get; set; } = "classic";
	public string MediaSourceMode { get; set; } = "all";
	public IReadOnlyList<string> MediaSourceApps { get; set; } = [];
	public string OpenOn { get; set; } = "last";
	public string LastPanel { get; set; } = "Media";

	// Shelf and clipboard
	public bool ShelfEnabled { get; set; } = true;
	public bool CapturesToShelf { get; set; } = true;
	public bool ClipboardEnabled { get; set; }
	public int ClipboardHistorySize { get; set; } = 12;
	public int ClipboardKeepHours { get; set; } = 10;
	public bool ClipboardList { get; set; }
	public bool ClipboardCopiedPeek { get; set; }
	public IReadOnlyList<Snippet> Snippets { get; set; } = [];

	// Calendar, weather and widgets
	public string CalendarIcsUrl { get; set; } = "";
	public string WeatherLocation { get; set; } = "";
	public double? WeatherLatitude { get; set; }
	public double? WeatherLongitude { get; set; }
	public bool WeatherFahrenheit { get; set; }
	public string WeatherLook { get; set; } = "minimal";
	public string TimeFormat { get; set; } = "system";
	public IReadOnlyList<string>? ChosenWidgets { get; set; }
	public bool MicSwitchMuted { get; set; }
	public IReadOnlyList<string> MicSwitchIds { get; set; } = [];

	// Widget content
	public string ClockStyle { get; set; } = "world";
	public string WorldClockCity { get; set; } = "";
	public string WorldClockCity2 { get; set; } = "";
	public string WorldClockCity3 { get; set; } = "";
	public string NoteText { get; set; } = "";
	public string TextWidgetText { get; set; } = "Glimbar";
	public string CountdownTitle { get; set; } = "";
	public string CountdownDate { get; set; } = "";
	public string CalcLine { get; set; } = "";
	public string CalcAnswer { get; set; } = "";
	public string CurrencyWatch { get; set; } = "USD: EUR, INR";
	public string SitesWatch { get; set; } = "";
	public string PingHost { get; set; } = "1.1.1.1";
	public int DayClockSize { get; set; } = 100;
	public string DayClockColor { get; set; } = "white";
	public string DayClockStyle { get; set; } = "classic";
	public IReadOnlyList<TodoItem> Todos { get; set; } = [];
	public string PhotosFolder { get; set; } = "";

	// Desktop and productivity
	public IReadOnlyList<DesktopWidget> DesktopWidgets { get; set; } = [];
	public bool LockDesktopWidgets { get; set; }
	public bool DesktopSnow { get; set; }
	public int FocusMinutes { get; set; } = 25;
	public int BreakMinutes { get; set; } = 5;
	public IReadOnlyList<AppRule> AppRules { get; set; } = [];
	public IReadOnlyList<HotkeyBinding> Hotkeys { get; set; } =
	[
		new HotkeyBinding("toggle-card", "Ctrl+Alt+N"),
		new HotkeyBinding("launchpad", "Ctrl+Alt+Space"),
		new HotkeyBinding(IslandActionCatalog.TaskView, ""),
		new HotkeyBinding("play-pause", "Ctrl+Alt+P"),
		new HotkeyBinding("timer", "Ctrl+Alt+T"),
		new HotkeyBinding("hide", "Ctrl+Alt+H"),
		new HotkeyBinding("mic-mute", "Ctrl+Alt+M"),
		new HotkeyBinding("output", "Ctrl+Alt+O"),
		new HotkeyBinding("color-pick", "Ctrl+Alt+C"),
		new HotkeyBinding("screenshot", "Ctrl+Alt+S"),
		new HotkeyBinding("screen-record", "Ctrl+Alt+Shift+R")
	];

	// Performance overlay
	public bool GamerOverlay { get; set; }
	public bool GameStripEverywhere { get; set; }
	public bool GameStripFullscreen { get; set; }
	public bool OverlayFps { get; set; } = true;
	public bool OverlayFrametime { get; set; }
	public bool OverlayCpu { get; set; } = true;
	public bool OverlayGpu { get; set; } = true;
	public bool OverlayRam { get; set; } = true;
	public bool OverlayNetwork { get; set; } = true;
	public bool OverlayUpload { get; set; } = true;
	public bool OverlayClock { get; set; } = true;
	public bool OverlayBars { get; set; }
	public string GameStripBackground { get; set; } = "black";

	[JsonIgnore]
	public OverlayItem OverlayItems => OverlayStripMetrics.ComposeFlags(
		OverlayFps, OverlayCpu, OverlayGpu, OverlayRam, OverlayNetwork, OverlayClock, OverlayUpload, OverlayFrametime);

	// Meetings and integrations
	public bool ShowCallActivity { get; set; } = true;
	public bool MeetingCountdown { get; set; } = true;
	public bool NotifyEndpoint { get; set; } = true;
	public int NotifyPort { get; set; } = 47823;
	public bool PhoneShare { get; set; } = true;
	public bool PhoneShareCopiedText { get; set; }

	// Panels
	public bool ControlsPanel { get; set; } = true;
	public string PowerRow { get; set; } = "auto";
	public string Language { get; set; } = "auto";
	public string ReminderSound { get; set; } = "repeat";
	public IReadOnlyList<Reminder> Reminders { get; set; } = [];
	public bool NotificationsPanel { get; set; } = true;
	public bool LauncherPanel { get; set; } = true;
	public bool ProxyPanel { get; set; }
	public string ProxyController { get; set; } = "";
	public string ProxySecretProtected { get; set; } = "";

	// Recording, launcher and privacy
	public bool RecordMicrophone { get; set; } = true;
	public bool RecordPcSound { get; set; } = true;
	public IReadOnlyList<string> LaunchApps { get; set; } = ["", "", "", "", "", ""];
	public bool LaunchpadEnabled { get; set; } = true;
	public bool LaunchpadOnTaskbar { get; set; }
	public int LaunchpadIconSize { get; set; } = 100;
	public IReadOnlyList<string> LaunchpadItems { get; set; } = [];
	public string ExportFolders { get; set; } = "";
	public bool ColorWorkWarning { get; set; } = true;
	public bool MediaInfoOnDrop { get; set; } = true;
	public string TickerSymbols { get; set; } = "";
	public bool ShowBatteryEstimate { get; set; } = true;
	public bool ShowMicHud { get; set; } = true;
	public bool ShowDownloadActivity { get; set; } = true;
	public bool ShowPrivacyIndicator { get; set; } = true;
	public IReadOnlyList<string> PrivacyIgnoredApps { get; set; } = [];
	public bool CameraEnabled { get; set; } = true;

	internal bool IslandVolumeEnabled => ShowVolumeHud && ReplaceVolumeFlyout;

	internal AppSettings WithIslandVolume(bool enabled) => this with
	{
		ShowVolumeHud = enabled,
		ReplaceVolumeFlyout = enabled
	};

	public IReadOnlyList<WidgetTiles> GetSelectedWidgets() => WidgetListNormalizer.Parse(ChosenWidgets, WidgetTiles.All);

	public override string ToString() => $"{nameof(AppSettings)} {{ Shape = {Shape}, Position = {Position}, Size = {Size} }}";
}
