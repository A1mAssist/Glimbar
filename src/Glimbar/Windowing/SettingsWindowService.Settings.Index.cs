using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	internal readonly record struct SearchEntry(string Page, string Title, string Description, string PageLabel,
		string? Aliases = null, bool HasCaptureNote = false, string? Destination = null, bool WidgetTile = false)
	{
		internal bool SimpleText { get; } = IsSimpleSearchText(Title) && IsSimpleSearchText(Description)
			&& IsSimpleSearchText(PageLabel) && (Aliases == null || IsSimpleSearchText(Aliases));
	}

	private SettingText AgentConnectionText(AgentKind kind, SettingText setting) =>
		new(setting.Title, setting.Description,
			GlimbarLocalization.TranslateFormat("Config file: {0}", AgentHookConfigurator.GetHookConfigPath(kind)));

	private SettingText CustomAgentText(string name, int port) =>
		new(name, GlimbarLocalization.TranslateFormat("Reports to {0}", AgentNotifier.BuildNotifyUrl(name, port)));

	// No controls, page constructors or editor callbacks on the search worker. Keep ties in sidebar order.
	internal SearchEntry[] BuildSettingsIndex(AppSettings settings, SettingsContext context)
	{
		var entries = new List<SearchEntry>(224);
		string page = "General";
		string pageLabel = "";
		void Add(SettingText text, string? aliases = null, bool hasCaptureNote = false, string? destination = null, bool widgetTile = false)
		{
			if (text.Title.Length == 0) return;
			string title = GlimbarLocalization.Translate(text.Title);
			if (title != text.Title) aliases = aliases == null ? text.Title : text.Title + "\n" + aliases;
			if (entries.Count == 0 || entries[^1].Page != page) pageLabel = GlimbarLocalization.Translate(SettingsPageTitleKey(page));
			string description = CombineSettingDescription(
				GlimbarLocalization.Translate(text.Description), GlimbarLocalization.Translate(text.Note));
			entries.Add(new(page, title, description, pageLabel, aliases, hasCaptureNote, destination, widgetTile));
		}
		Add(Labels.Language);
		Add(Labels.RunAtStartup);
		Add(Labels.MaximizedWindow, aliases: OptionAliases(Labels.MaximizedWindowOptionHelp, "Visible", "Slim", "Hidden")
			+ "\nSlim strip under maximized windows");
		Add(Labels.AppRulesLink);
		Add(Labels.OpenTab);

		page = "Accessibility";
		Add(Labels.TextSize);
		Add(Labels.HigherContrastText);
		Add(Labels.ReduceMotion);
		Add(Labels.KeepNoticesLonger);

		page = "Appearance";
		if (ThemePalette.UsesGlassBlur(settings.Surface)) Add(Labels.GlassBlur);
		Add(Labels.DistanceFromTop);
		Add(Labels.Pet);
		Add(Labels.PetColor);
		Add(Labels.PetName);
		Add(Labels.Shape, aliases: OptionAliases(Labels.ShapeOptionHelp, "Island", "Notch"));
		Add(Labels.RestingFace);
		Add(Labels.Size);
		Add(Labels.OpenSize);
		Add(Labels.Motion, aliases: OptionAliases(Labels.MotionOptionHelp, "fluid", "balanced", "saver"));
		Add(Labels.OledPixelShift);
		Add(Labels.Visualizer);
		Add(Labels.VisualizerColor);
		Add(Labels.Corners);
		// The capability probe can start WinRT. Search only needs it if the answer changes a match.
		Add(Labels.Surface, aliases: OptionAliases(Labels.SurfaceOptionHelp, ThemePalette.SurfaceOptions.Select(option => option.Key).ToArray()),
			hasCaptureNote: true);
		Add(Labels.Accent);
		if (settings.Accent == ThemePalette.CustomAccentKey) Add(Labels.AccentCustom);
		Add(Labels.Background);
		Add(Labels.ProgressBar, aliases: OptionAliases(Labels.ProgressBarOptionHelp, "wave", "pixels", "comet", "shape", "simple", "hearts"));

		page = "Island";
		Add(Labels.EdgeMargin);
		Add(Labels.HeightOnTheSide);
		if (context.MonitorCount > 1)
		{
			Add(Labels.Monitor);
			Add(Labels.AdjustScreen);
			Add(Labels.ScreenLayout, aliases: OptionAliases(Labels.ScreenLayoutOptionHelp, "follow", "custom"));
		}
		Add(Labels.Position);
		Add(Labels.HorizontalPosition);
		Add(Labels.MinimalStrip);
		Add(Labels.AvoidWindowControls);
		Add(Labels.HiddenUntilHover);
		Add(Labels.ShowMediaWhenHidden);
		Add(Labels.OpenDelay);
		Add(Labels.SlimOpenDelay);
		Add(Labels.OverlayOpenDelay);
		Add(Labels.ReverseScrolling);
		Add(Labels.AnimationSpeed);
		Add(Labels.Volume);
		Add(Labels.VolumePopup(settings.ReplaceVolumeFlyout && context.IsVolumeFlyoutHidden?.Invoke() == false));
		Add(Labels.Brightness);
		Add(Labels.Battery);
		Add(Labels.BluetoothDevices);
		Add(Labels.PeripheralLowBattery);
		Add(Labels.UsbDevices);
		Add(Labels.InputSwitcher);
		Add(Labels.CapsLockAndNumLock);
		Add(Labels.SensorIndicator);
		Add(Labels.IgnoreTheseApps);
		Add(Labels.Downloads);
		Add(Labels.Lyrics);
		Add(Labels.SongTitle);
		Add(Labels.MusicFrom);
		Add(Labels.TimeLeft);

		page = "Taskbar";
		Add(Labels.AutoHideOnSide);
		Add(Labels.HideTheTaskbar);
		Add(Labels.ShowEveryTrayIcon);
		Add(Labels.ChooseWhichIconsShow);
		Add(Labels.AppsOnOwnScreen);
		Add(Labels.OnEveryScreen);
		Add(Labels.HideOverMaximizedWindows);
		Add(Labels.DockSize);
		Add(Labels.DockEffect);
		Add(Labels.TrayDock);
		Add(Labels.WindowPreviews);
		Add(Labels.TaskbarNumberKeys);
		Add(Labels.TaskbarStyle);
		Add(Labels.TaskbarScale);
		Add(Labels.TaskbarIconScale);
		Add(Labels.TaskbarPosition);
		Add(Labels.KeyboardLanguage);
		Add(Labels.TaskbarMediaControls);
		Add(Labels.TaskbarFocusTimer);
		Add(Labels.TaskbarClockSeconds);
		Add(Labels.GlimbarStart);
		Add(Labels.GlimbarTaskbar);
		Add(Labels.AltTabStyle, aliases: OptionAliases(Labels.AltTabStyleOptionHelp, "ring", "fan", "flip"));
		Add(Labels.CustomAltTabAnimation);
		Add(Labels.TaskView, Actions("Task view", "Win+Tab", "Win Tab"));
		Add(Labels.TouchpadGestures, Actions("Three fingers", "Four fingers", "Swipe up", "Swipe down", "Swipe left", "Swipe right",
			"Tap", "Switch windows", "Switch desktops", "Show desktop") + "\nTrackpad\n3-finger\n4-finger\nThree-finger\nFour-finger\n触摸板");
		Add(Labels.WindowsTouchpad, Actions("Open Windows settings", "Touchpad"));

		page = "Launchpad";
		Add(Labels.Launchpad, Actions("Launchpad"));
		Add(Labels.OrganizeApps, Actions("Open Launchpad"));
		Add(Labels.LaunchpadShortcut, Actions("Change shortcut"));
		Add(Labels.LaunchpadOnTaskbar);
		Add(Labels.LaunchpadIconSize, Actions("Icon size", "Icons"));
		Add(Labels.LaunchpadGestures, Actions("Set up gestures"));

		page = "Notifications";
		Add(Labels.NotificationsTab);
		Add(Labels.ClockTimes);
		Add(Labels.NotificationsInFullscreen);
		Add(Labels.WindowsNotificationMirror);
		Add(Labels.WindowsNotificationTakeover);
		Add(Labels.WindowsNotificationAccess);
		Add(Labels.WindowsNotificationHideBody);
		Add(Labels.WindowsNotificationApps);
		Add(Labels.TaskbarFlashAlerts);

		page = "Panels";
		Add(Labels.FilesTab);
		Add(Labels.SendToPhone);
		Add(Labels.CopiedTextOnThePhone);
		Add(Labels.ClipboardHistory);
		Add(Labels.CopyNotice);
		Add(Labels.ClipboardLayout);
		Add(Labels.EntriesToKeep);
		Add(Labels.HoursToKeepThem);
		Add(Labels.ControlsTab);
		Add(Labels.PowerButtons, aliases: OptionAliases(Labels.PowerButtonsOptionHelp, "auto", "modes", "plans"));
		Add(Labels.LauncherTab);
		Add(Labels.ProxyTab);
		Add(Labels.ProxyController);
		Add(Labels.ProxySecret);
		for (int i = 1; i <= 6; i++) Add(new(GlimbarLocalization.TranslateFormat("Slot {0}", i)));
		Add(Labels.CallTimer, Actions("Calls"));
		Add(Labels.MicrophoneHUD);
		Add(Labels.CallTab);
		Add(Labels.MeetingClock);

		page = "Widgets";
		Add(Labels.ClockStyle, "World clock\nAnalog clock\nDate clock\n" + GlimbarLocalization.Translate("World clock") + "\n"
			+ GlimbarLocalization.Translate("Analog clock") + "\n" + GlimbarLocalization.Translate("Date clock"));
		if (settings.ClockStyle == "date")
		{
			Add(Labels.DayClockSize);
			Add(Labels.DayClockStyle);
		}
		if (settings.ClockStyle is "analog" or "date") Add(Labels.DayClockColour);
		else
		{
			Add(Labels.WorldClock);
			Add(Labels.SecondCity);
			Add(Labels.ThirdCity);
		}
		foreach (var tile in WidgetListNormalizer.AllTiles)
		{
			var (name, description) = GetWidgetInfo(tile);
			Add(new(name, description), widgetTile: true);
		}
		Add(Labels.LockDesktopWidgets);
		if (context.ClearDesktopWidgets != null) Add(Labels.ClearDesktopWidgets);
		Add(Labels.CalendarFeed);
		Add(Labels.FocusMinutes);
		Add(Labels.BreakMinutes);
		Add(Labels.Place);
		Add(Labels.Fahrenheit);
		Add(Labels.WeatherLook);
		Add(Labels.TimeFormat, aliases: OptionAliases(Labels.TimeFormatOptionHelp, "system", "12h", "24h"));
		Add(Labels.PhotosFolder);
		Add(Labels.CountdownDate);
		Add(Labels.Countdown);
		Add(Labels.RemindMe);
		Add(Labels.ReminderSound);

		page = "Wallpaper";
		Add(Labels.PlayALiveWallpaper);
		Add(Labels.Video);
		Add(Labels.Hue);
		Add(Labels.Saturation);
		Add(Labels.WallpaperBrightness);
		Add(Labels.Contrast);
		Add(Labels.AsMade);
		Add(Labels.DesktopSnow, Actions("Desktop effects"));

		page = "Gaming";
		Add(Labels.GamerOverlay, Actions("Game performance"));
		Add(Labels.HideInFullscreen);
		Add(Labels.AlwaysShowStrip);
		Add(Labels.FullscreenApps);
		Add(context.HasFpsPermission() ? Labels.FpsAllowed : context.IsFpsGroupMember() ? Labels.FpsPending : Labels.FpsPermission);
		Add(Labels.FPS);
		Add(Labels.FrametimeGraph);
		Add(Labels.CPU);
		Add(Labels.GPU);
		Add(Labels.RAM);
		Add(Labels.Network);
		Add(Labels.Upload);
		Add(Labels.Clock);
		Add(Labels.UsageBars);
		Add(Labels.StripBackground);
		Add(Labels.StatsTile, Actions("Hardware monitoring"));
		Add(Labels.NetworkSpeed);
		Add(Labels.Temperature);
		Add(Labels.PerAppRules);

		page = "Online widgets";
		Add(Labels.Prices, Actions("Prices", "Market prices"));
		Add(Labels.CurrencyTile);
		Add(Labels.Currencies, Actions("Currency rates"));
		Add(Labels.WebsiteTile);
		Add(Labels.SitesToWatch, Actions("Website checks"));
		Add(Labels.PingTile);
		Add(Labels.Ping);

		page = "Capture center";
		if (context.RunCaptureAction != null)
		{
			Add(Labels.TakeScreenshot, Actions("Take screenshot"));
			Add(Labels.ScreenRecording, Actions("Start or stop"));
		}
		Add(Labels.RecordYourMicrophone);
		Add(Labels.RecordPcSound);
		Add(Labels.HideFromCaptures);
		if (context.IsPackaged && BorderlessCapturePermission.IsSupported()) Add(Labels.GlassInRecordings);
		Add(Labels.ScreenshotLibrary, Actions("Capture library", "Open folder"));
		Add(Labels.RecordingLibrary, Actions("Capture library", "Open folder"));
		Add(Labels.CapturesOnTheShelf);

		page = "AI agents";
		Add(Labels.ShowAgents);
		Add(Labels.AgentNotifications);
		Add(AgentConnectionText(AgentKind.Claude, Labels.ClaudeCode));
		Add(AgentConnectionText(AgentKind.Codex, Labels.Codex));
		Add(AgentConnectionText(AgentKind.Antigravity, Labels.Antigravity));
		Add(AgentConnectionText(AgentKind.Gemini, Labels.Gemini));
		Add(AgentConnectionText(AgentKind.Copilot, Labels.Copilot));
		Add(AgentConnectionText(AgentKind.OhMyPi, Labels.OhMyPi));
		Add(AgentConnectionText(AgentKind.Pi, Labels.Pi));
		Add(AgentConnectionText(AgentKind.Kiki, Labels.Kiki));
		Add(AgentConnectionText(AgentKind.KimiCode, Labels.KimiCode));
		Add(AgentConnectionText(AgentKind.QwenCode, Labels.QwenCode));
		Add(AgentConnectionText(AgentKind.DeepSeekHarness, Labels.DeepSeekHarness));
		Add(AgentConnectionText(AgentKind.OpenCode, Labels.OpenCode));
		Add(AgentConnectionText(AgentKind.ZCode, Labels.ZCode));
		Add(Labels.AddAnAgent);
		foreach (string name in settings.CustomAgents) Add(CustomAgentText(name, settings.NotifyPort));

		page = "Tools";
		Add(Labels.ExportFolders);
		Add(Labels.NightLightWarning);
		Add(Labels.MediaInfoOnDrop);
		Add(Labels.EverythingSearch);
		Add(Labels.NotifyEndpoint);
		Add(Labels.NotifyPort);

		page = "Keys";
		foreach (var action in IslandActionCatalog.HotkeyActions) Add(new(action.Label));

		page = "Advanced";
		Add(Labels.ProcessorDrawing(D3D12CompositionRenderer.AffectedAdapterName != null));
		Add(Labels.CrashReport, aliases: Actions("Diagnostics", "Save report"));

		page = "About";
		Add(Labels.Version);
		Add(Labels.AutoCheckForUpdates);
		Add(Labels.AutoUpdate);
		Add(Labels.UpdateSource, aliases: OptionAliases(Labels.UpdateSourceOptionHelp, "auto", "github", "gitee"));
		Add(Labels.Updates);
		Add(Labels.AppData);
		Add(Labels.GitHub);
		Add(Labels.Changelog);
		Add(Labels.License);
		Add(Labels.Privacy);
		return entries.ToArray();

		static string Actions(params string[] labels)
		{
			string keys = string.Join('\n', labels);
			if (GlimbarLocalization.CurrentLanguage.Code == "en") return keys;
			return keys + "\n" + string.Join('\n', Array.ConvertAll(labels, GlimbarLocalization.Translate));
		}

		static string OptionAliases(Func<string, string> help, params string[] keys) =>
			string.Join("\n", keys.SelectMany(key => new[] { key, help(key), GlimbarLocalization.Translate(help(key)) }));
	}
}
