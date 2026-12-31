using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Motion;
using Glimbar.Core.Security;
using Glimbar.Core.Updates;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using static Glimbar.Core.UiSupport.FileListPolicy;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	internal AppSettings Normalize()
	{
		static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

		var defaults = new AppSettings();
		bool migrateLegacyDefaults = SettingsSchema < 1;
		bool migrateMaximizedWindowMode = SettingsSchema < 2;
		MaximizedIslandMode maximizedWindowMode = migrateMaximizedWindowMode
			? (SlimWhenCovered ? MaximizedIslandMode.Slim : MaximizedIslandMode.Visible)
			: (Enum.IsDefined(MaximizedWindowMode) ? MaximizedWindowMode : defaults.MaximizedWindowMode);

		return this with
		{
			Surface = Surface ?? defaults.Surface,
			SceneMode = NormalizeScene(SceneMode),
			DayStartHour = Math.Clamp(DayStartHour, 0, 11),
			NightStartHour = Math.Clamp(NightStartHour, 12, 23),
			ScheduleAppearance = ScheduleAppearance && DayAppearance is { Supported: true } && NightAppearance is { Supported: true },
			Accent = Accent ?? defaults.Accent,
			AccentCustom = AccentCustom ?? defaults.AccentCustom,
			Motion = Motion ?? defaults.Motion,
			GlassBlur = VolumeBlurMapper.ClampGlassBlur(GlassBlur),
			AnimationSpeed = AnimationSpeed ?? defaults.AnimationSpeed,
			IdleShows = IdleFaceCatalog.FormatFaceKind(IdleFaceCatalog.ParseFaceKind(IdleShows)),
			IdlePet = IdleFaceCatalog.FormatPetKind(IdleFaceCatalog.ParsePetKind(IdlePet)),
			IdlePetColor = PetCatalog.NormalizeColorKey(IdlePetColor),
			IdlePetName = PetCatalog.NormalizeName(IdlePetName),
			OpenOn = OpenOn ?? defaults.OpenOn,
			LastPanel = LastPanel ?? defaults.LastPanel,
			Language = GlimbarLocalization.NormalizeLanguagePreference(Language),
			MenuBarCoexistence = MenuBarCoexistence is "compact" or "custom" ? MenuBarCoexistence : defaults.MenuBarCoexistence,
			MenuBarGlassTone = MenuBarGlassTone is "light" or "dark" ? MenuBarGlassTone : defaults.MenuBarGlassTone,
			MenuBarTrayLimit = Math.Clamp(MenuBarTrayLimit, -1, MaxMenuBarTrayLimit),
			MenuBarBatteryPercent = MenuBarBatteryPercent is "always" or "never" ? MenuBarBatteryPercent : defaults.MenuBarBatteryPercent,
			TaskbarAppOrder = (TaskbarAppOrder ?? []).Where(HasText).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
			TaskbarTrayOrder = (TaskbarTrayOrder ?? []).Where(HasText).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
			TaskbarScale = NormalizeTaskbarScale(TaskbarScale),
			TaskbarPanelStyle = TaskbarPanelStyle == "windows" ? "windows" : defaults.TaskbarPanelStyle,
			TaskbarSurface = NormalizeTaskbarSurface(TaskbarSurface),
			TaskbarIconScale = NormalizeTaskbarIconScale(TaskbarIconScale),
			TaskbarMonitorLayouts = NormalizeTaskbarLayouts(),
			TaskbarTrayVisibility = TaskbarTrayVisibility == null ? new Dictionary<string, bool>()
				: new Dictionary<string, bool>(TaskbarTrayVisibility.Where(pair => HasText(pair.Key)), StringComparer.OrdinalIgnoreCase),

			Visualizer = Visualizer ?? defaults.Visualizer,
			VisualizerColor = VisualizerColor == "theme" ? "theme" : defaults.VisualizerColor,
			MusicBackground = MusicBackground ?? defaults.MusicBackground,
			// Files written before schema 1 stored the old decorative default. Move them to
			// the plain line once; explicit choices made afterwards are preserved.
			ProgressBar = migrateLegacyDefaults ? defaults.ProgressBar : ProgressBar ?? defaults.ProgressBar,
			MaximizedWindowMode = maximizedWindowMode,
			SlimWhenCovered = maximizedWindowMode == MaximizedIslandMode.Slim,
			SettingsSchema = CurrentSettingsSchema,
			SlimHoverDelayMs = Math.Clamp(SlimHoverDelayMs, 0, 1500),
			OverlayHoverDelayMs = Math.Clamp(OverlayHoverDelayMs, 0, 1500),
			HorizontalPosition = Math.Clamp(HorizontalPosition, 0, 100),
			SidePosition = Math.Clamp(SidePosition, 0, 100),
			MonitorPlacements = IslandPlacementResolver.NormalizeOverrides(MonitorPlacements),
			WindowsNotificationBlockedApps = FilterOrFallback(WindowsNotificationBlockedApps, defaults.WindowsNotificationBlockedApps, HasText),
			WindowsNotificationTakeover = WindowsNotificationMirror && WindowsNotificationTakeover,
			MediaSourceMode = AppDisplayNameMap.NormalizeFilterMode(MediaSourceMode),
			MediaSourceApps = FilterOrFallback(MediaSourceApps, defaults.MediaSourceApps, HasText),
			PrivacyIgnoredApps = FilterOrFallback(PrivacyIgnoredApps, defaults.PrivacyIgnoredApps, HasText),
			MicSwitchIds = FilterOrFallback(MicSwitchIds, Array.Empty<string>(), HasText),
			CustomAgents = FilterOrFallback(CustomAgents, defaults.CustomAgents),
			UpdateSource = UpdateSourceRules.Normalize(UpdateSource),
			CpuTemperatureMode = CpuTemperatureMode is "prompt" or "automatic" ? CpuTemperatureMode : "off",

			CalendarIcsUrl = CalendarIcsUrl ?? defaults.CalendarIcsUrl,
			WeatherLocation = WeatherLocation ?? defaults.WeatherLocation,
			WeatherLook = WeatherLook ?? defaults.WeatherLook,
			TimeFormat = TimeFormat ?? defaults.TimeFormat,
			ClockStyle = WidgetTypeRules.NormalizeClockStyle(ClockStyle),
			WorldClockCity = WorldClockCity ?? defaults.WorldClockCity,
			WorldClockCity2 = WorldClockCity2 ?? defaults.WorldClockCity2,
			WorldClockCity3 = WorldClockCity3 ?? defaults.WorldClockCity3,
			PhotosFolder = PhotosFolder ?? defaults.PhotosFolder,
			// Null selects the four defaults. An empty list selects no widgets.
			ChosenWidgets = ChosenWidgets is null ? null : FilterOrFallback(ChosenWidgets, Array.Empty<string>()),
			DesktopWidgets = FilterOrFallback(DesktopWidgets, defaults.DesktopWidgets, static widget => widget.Tile is not null),
			PinnedShelfPaths = NormalizeShelfPins(),
			AppRules = FilterOrFallback(AppRules, defaults.AppRules, static rule =>
				HasText(rule.Process) || HasText(rule.ExecutablePath) || HasText(rule.Publisher)
				|| HasText(rule.WindowClass) || HasText(rule.MonitorId)),

			Snippets = FilterOrFallback(Snippets, defaults.Snippets, static snippet => snippet.Text is not null)
				.Select(static snippet => snippet.Name is null ? snippet with { Name = string.Empty } : snippet)
				.ToArray(),
			Todos = FilterOrFallback(Todos, defaults.Todos, static todo => todo.Id is not null)
				.Select(static todo => todo.Text is null ? todo with { Text = string.Empty } : todo)
				.ToArray(),
			ReminderSound = ReminderSound ?? defaults.ReminderSound,
			Reminders = FilterOrFallback(Reminders, defaults.Reminders, static reminder => reminder.Id is not null)
				.Select(static reminder => reminder.Text is null ? reminder with { Text = string.Empty } : reminder)
				.ToArray(),
			Hotkeys = FilterOrFallback(Hotkeys, defaults.Hotkeys, static key => key.Action is not null && !IsRemovedHotkey(key.Action))
				.Select(static key => key.Gesture is null || IslandActionCatalog.IsReservedTaskViewShortcut(key.Action, key.Gesture)
					? key with { Gesture = string.Empty } : key)
				.ToArray(),
			// A launcher's position is its slot, so a null path must leave the slot in place.
			LaunchApps = LaunchApps?.Select(static path => path ?? string.Empty).ToArray() ?? defaults.LaunchApps,
			LaunchpadIconSize = Math.Clamp(LaunchpadIconSize, MinLaunchpadIconSize, MaxLaunchpadIconSize),
			LaunchpadItems = FilterOrFallback(LaunchpadItems, defaults.LaunchpadItems, HasText),

			NotifyPort = ClampPort(NotifyPort, defaults.NotifyPort),
			ExportFolders = ExportFolders ?? defaults.ExportFolders,
			TickerSymbols = TickerSymbols ?? defaults.TickerSymbols,
			ProxyController = ProxyController?.Trim() ?? "",
			ProxySecretProtected = ProxySecretProtected?.Trim() ?? ""
		};
	}

	private static bool IsRemovedHotkey(string action) =>
		action.Equals("obs-record", StringComparison.OrdinalIgnoreCase)
		|| action.Equals("obs-stream", StringComparison.OrdinalIgnoreCase)
		|| action.Equals("chat-drawer", StringComparison.OrdinalIgnoreCase);

	internal AppSettings AddMissingHotkeys(Action<IReadOnlyList<HotkeyBinding>>? onMissing = null)
	{
		// An empty gesture intentionally disables an action and still counts as a binding.
		var actions = Hotkeys.Select(static key => key.Action).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var missing = new AppSettings().Hotkeys.Where(key => !actions.Contains(key.Action)).ToArray();
		if (missing.Length == 0)
			return this;

		// An existing shortcut takes priority: registering a duplicate would disable both actions.
		for (int i = 0; i < missing.Length; i++)
		{
			if (HotkeyGesture.TryParse(missing[i].Gesture, out var gesture)
				&& Hotkeys.Any(key => HotkeyGesture.TryParse(key.Gesture, out var used) && used == gesture))
				missing[i] = missing[i] with { Gesture = string.Empty };
		}

		onMissing?.Invoke(missing);

		return this with { Hotkeys = [.. Hotkeys, .. missing] };
	}
}
