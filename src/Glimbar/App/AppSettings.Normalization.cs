using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Formatting;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Windowing;
using static Glimbar.Core.UiSupport.FileListPolicy;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	internal AppSettings Normalize()
	{
		static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

		var defaults = new AppSettings();
		bool migrateLegacyDefaults = SettingsSchema < CurrentSettingsSchema;

		return this with
		{
			MuteKeyAnnounced = MuteKeyAnnounced ?? defaults.MuteKeyAnnounced,
			Surface = Surface ?? defaults.Surface,
			Accent = Accent ?? defaults.Accent,
			AccentCustom = AccentCustom ?? defaults.AccentCustom,
			Motion = Motion ?? defaults.Motion,
			GlassBlur = VolumeBlurMapper.ClampGlassBlur(GlassBlur),
			NotificationSeconds = ColumnCountClamp.ClampNotificationSeconds(NotificationSeconds),
			AnimationSpeed = AnimationSpeed ?? defaults.AnimationSpeed,
			OpenOn = OpenOn ?? defaults.OpenOn,
			LastPanel = LastPanel ?? defaults.LastPanel,
			Language = GlimbarLocalization.NormalizeLanguagePreference(Language),
			TaskbarAppOrder = (TaskbarAppOrder ?? []).Where(HasText).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
			TaskbarTrayOrder = (TaskbarTrayOrder ?? []).Where(HasText).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
			TaskbarTrayVisibility = TaskbarTrayVisibility == null ? new Dictionary<string, bool>()
				: new Dictionary<string, bool>(TaskbarTrayVisibility.Where(pair => HasText(pair.Key)), StringComparer.OrdinalIgnoreCase),

			Visualizer = Visualizer ?? defaults.Visualizer,
			MusicBackground = MusicBackground ?? defaults.MusicBackground,
			// Files written before schema 1 stored the old decorative default. Move them to
			// the plain line once; explicit choices made afterwards are preserved.
			ProgressBar = migrateLegacyDefaults ? defaults.ProgressBar : ProgressBar ?? defaults.ProgressBar,
			SettingsSchema = CurrentSettingsSchema,
			MediaSourceMode = AppDisplayNameMap.NormalizeFilterMode(MediaSourceMode),
			MediaSourceApps = FilterOrFallback(MediaSourceApps, defaults.MediaSourceApps, HasText),
			PrivacyIgnoredApps = FilterOrFallback(PrivacyIgnoredApps, defaults.PrivacyIgnoredApps, HasText),
			MicSwitchIds = FilterOrFallback(MicSwitchIds, Array.Empty<string>(), HasText),
			CustomAgents = FilterOrFallback(CustomAgents, defaults.CustomAgents),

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
			AppRules = FilterOrFallback(AppRules, defaults.AppRules, static rule => HasText(rule.Process)),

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
			Hotkeys = FilterOrFallback(Hotkeys, defaults.Hotkeys, static key => key.Action is not null)
				.Select(static key => key.Gesture is null ? key with { Gesture = string.Empty } : key)
				.ToArray(),
			// A launcher's position is its slot, so a null path must leave the slot in place.
			LaunchApps = LaunchApps?.Select(static path => path ?? string.Empty).ToArray() ?? defaults.LaunchApps,

			ObsPort = ObsPort is >= 1 and <= 65535 ? ObsPort : defaults.ObsPort,
			ObsPasswordProtected = ObsPasswordProtected ?? defaults.ObsPasswordProtected,
			NotifyPort = ClampPort(NotifyPort, defaults.NotifyPort),
			WebPins = FilterOrFallback(WebPins, defaults.WebPins, static pin => pin.Url is not null)
				.Select(static pin => pin.Name is null || pin.Icon is null
					? pin with { Name = pin.Name ?? pin.Url, Icon = pin.Icon ?? string.Empty }
					: pin)
				.ToArray(),
			HiddenWebSites = FilterOrFallback(HiddenWebSites, defaults.HiddenWebSites),
			WebExtensions = FilterOrFallback(WebExtensions, defaults.WebExtensions,
					static extension => extension.Id is not null && extension.Folder is not null)
				.Select(static extension => extension.Name is null ? extension with { Name = extension.Id } : extension)
				.ToArray(),

			ExportFolders = ExportFolders ?? defaults.ExportFolders,
			TickerSymbols = TickerSymbols ?? defaults.TickerSymbols,
			ChatTwitch = ChatTwitch ?? defaults.ChatTwitch,
			ChatYouTube = ChatYouTube ?? defaults.ChatYouTube,
			ChatBackground = ChatBackground ?? defaults.ChatBackground,
			ChatTextColor = ChatTextColor ?? defaults.ChatTextColor,
			ChatBounds = ChatBounds ?? defaults.ChatBounds
		};
	}

	internal AppSettings AddMissingHotkeys(Action<IReadOnlyList<HotkeyBinding>>? onMissing = null)
	{
		// An empty gesture intentionally disables an action and still counts as a binding.
		var actions = Hotkeys.Select(static key => key.Action).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var missing = new AppSettings().Hotkeys.Where(key => !actions.Contains(key.Action)).ToArray();
		if (missing.Length == 0)
			return this;

		onMissing?.Invoke(missing);

		return this with { Hotkeys = [.. Hotkeys, .. missing] };
	}
}
