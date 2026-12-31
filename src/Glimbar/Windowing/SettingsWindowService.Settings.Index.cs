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
		string? Aliases = null, bool HasCaptureNote = false, string? FallbackTitle = null, bool WidgetTile = false,
		string Keywords = "")
	{
		internal bool SimpleText { get; } = IsSimpleSearchText(Title) && IsSimpleSearchText(Description)
			&& IsSimpleSearchText(PageLabel) && IsSimpleSearchText(Keywords) && (Aliases == null || IsSimpleSearchText(Aliases));
	}

	private SettingText AgentConnectionText(AgentKind kind, SettingText setting) =>
		new(setting.Title, setting.Description,
			GlimbarLocalization.TranslateFormat("Config file: {0}", AgentHookConfigurator.GetHookConfigPath(kind)));

	private SettingText CustomAgentText(string name, int port) =>
		new(name, GlimbarLocalization.TranslateFormat("Reports to {0}", AgentNotifier.BuildNotifyUrl(name, port)));

	private string LocalizedDescription(SettingText text) => CombineSettingDescription(
		GlimbarLocalization.Translate(text.Description), GlimbarLocalization.Translate(text.Note));

	// Dynamic editors (for example the notification app list) register rows after page creation.
	// Their labels are searchable, but never index control values such as user-entered paths or secrets.
	private SearchEntry[] IncludeRegisteredLabels(SearchEntry[] index, (string Page, SettingText Text)[] labels)
	{
		// A cached page can still hold the inactive copy of a shared status control.
		static string owner(string page) => page is "MenuBarIcons" or "MenuBarClock" ? "Taskbar" : page;
		var known = index.Select(entry => (owner(entry.Page), entry.Title)).ToHashSet();
		List<SearchEntry>? combined = null;
		foreach (var (page, text) in labels)
		{
			// These controls have different labels or disappear altogether in menu bar mode.
			if (text.Title == Labels.MenuTrayAll.Title || text.Title == Labels.ShowEveryTrayIcon.Title ||
				text.Title == Labels.SystemPanelStyle.Title) continue;
			string title = GlimbarLocalization.Translate(text.Title);
			if (!known.Add((owner(page), title))) continue;
			combined ??= [.. index];
			combined.Add(new(page, title, LocalizedDescription(text), GlimbarLocalization.Translate(SettingsPageTitleKey(page)),
				Actions(text.Title), Keywords: Actions(page, SettingsPageTitleKey(page), text.Description, text.Note)));
		}
		return combined?.ToArray() ?? index;
	}

	private static string Actions(params string[] labels) => string.Join('\n', labels
		.Concat(labels.Select(GlimbarLocalization.TranslateChinese)).Distinct(StringComparer.Ordinal));

	// No controls, page constructors or editor callbacks on the search worker. Keep ties in sidebar order.
	internal SearchEntry[] BuildSettingsIndex(AppSettings settings, SettingsContext context)
	{
		var entries = new List<SearchEntry>(320);
		string page = "General";
		string pageLabel = "";
		string pageTerms = "";
		bool chinese = GlimbarLocalization.CurrentLanguage.Code == "zh-Hans";
		string Alternate(string key) => chinese ? key : GlimbarLocalization.TranslateChinese(key);
		void Add(SettingText text, string? aliases = null, bool hasCaptureNote = false, SettingText? fallback = null, bool widgetTile = false)
		{
			if (text.Title.Length == 0) return;
			string title = GlimbarLocalization.Translate(text.Title);
			string otherTitle = Alternate(text.Title);
			if (title != otherTitle) aliases = aliases == null ? otherTitle : otherTitle + "\n" + aliases;
			if (entries.Count == 0 || entries[^1].Page != page)
			{
				pageLabel = GlimbarLocalization.Translate(SettingsPageTitleKey(page));
				pageTerms = Actions(page, SettingsPageTitleKey(page), SettingsPageNavigationKey(page));
				if (SidebarPage(page) != page) pageTerms += "\n" + Actions(SidebarPage(page), SettingsPageTitleKey(SidebarPage(page)));
				if (page == "Keys") pageTerms += "\nHotkeys\nShortcuts\nKeyboard shortcut\n快捷键\n热键";
			}
			string description = LocalizedDescription(text);
			string keywords = string.Concat(pageTerms, "\n", Alternate(text.Description), "\n", Alternate(text.Note));
			entries.Add(new(page, title, description, pageLabel, aliases, hasCaptureNote,
				fallback is { } parent ? GlimbarLocalization.Translate(parent.Title) : null, widgetTile, keywords));
		}
		Add(Labels.Language, Actions("Same as Windows", "English", "简体中文", "中文", "英文"));
		Add(Labels.RunAtStartup, Actions("Start with Windows", "Autostart", "开机启动", "自启"));
		Add(Labels.AppRulesLink);
		Add(Labels.Tour);

		page = "Accessibility";
		Add(Labels.TextSize);
		Add(Labels.HigherContrastText);
		Add(Labels.ReduceMotion);
		Add(Labels.KeepNoticesLonger);

		page = "Appearance";
		Add(new("Appearance presets"), Actions("Theme presets", "主题预设"));
		Add(new("Day preset"), Actions("Save look", "Apply look", "Day theme", "日间主题"));
		Add(new("Night preset"), Actions("Save look", "Apply look", "Night theme", "夜间主题"));
		var schedule = new SettingText("Switch by time", "Uses local time. Manual edits last until the next switch.");
		Add(schedule, Actions("Save both looks first. Each includes the island, taskbar and widget styles.", "Schedule", "定时切换"));
		Add(new("Day starts"), fallback: schedule);
		Add(new("Night starts"), fallback: schedule);
		Add(Labels.GlassBlur, Actions("Glass blur", "Glass tint", "模糊", "毛玻璃"), fallback: Labels.Surface);
		Add(Labels.Motion, OptionAliases(Labels.MotionOptionHelp, "fluid", "balanced", "saver") + "\n" + Actions("Fluid", "Balanced", "Battery saver"));
		Add(Labels.AnimationSpeed, Actions("Relaxed", "Normal", "Quick"));
		Add(Labels.Visualizer, Actions("Pixels", "Bars"));
		Add(Labels.VisualizerColor, Actions("Theme colour", "Cover colour", "Visualizer color"));
		// The capability probe can start WinRT. Search only needs it if the answer changes a match.
		Add(Labels.Surface, OptionAliases(Labels.SurfaceOptionHelp, ThemePalette.SurfaceOptions.Select(option => option.Key).ToArray())
			+ "\n" + Actions(ThemePalette.SurfaceOptions.Select(option => option.Label).ToArray()) + "\nLiquid Glass\n液态玻璃\n透明度",
			hasCaptureNote: true);
		Add(Labels.Accent, Actions(ThemePalette.AccentOptions.Where(option => option.Key != ThemePalette.CustomAccentKey).Select(option => option.Label).ToArray()));
		Add(Labels.AccentCustom, "Custom color", fallback: Labels.Accent);
		Add(Labels.Background, Actions("Album colours", "Plain"));
		Add(Labels.ProgressBar, OptionAliases(Labels.ProgressBarOptionHelp, "wave", "pixels", "comet", "shape", "simple", "hearts")
			+ "\n" + Actions("Wave", "Pixels", "Comet", "Song shape", "Simple", "Hearts"));

		page = "Island";
		Add(Labels.Shape, aliases: OptionAliases(Labels.ShapeOptionHelp, "Island", "Notch"));
		Add(Labels.Size);
		Add(Labels.OpenSize);
		Add(Labels.Corners);
		Add(Labels.DistanceFromTop);
		Add(Labels.RestingFace, Actions("Nothing, just the island", "Time and weather", "Battery", "CPU and temperature", "Next event", "A pet"));
		Add(Labels.Pet, Actions(IdleFaceCatalog.PetKeys.Select(entry => PetCatalog.Get(entry.Kind).DisplayName).ToArray()), fallback: Labels.RestingFace);
		Add(Labels.PetColor, Actions(PetCatalog.ColorOptions.Select(option => option.Label).ToArray()) + "\nPet color", fallback: Labels.RestingFace);
		Add(Labels.PetName, fallback: Labels.RestingFace);
		Add(Labels.MaximizedWindow, aliases: OptionAliases(Labels.MaximizedWindowOptionHelp, "Visible", "Slim", "Hidden")
			+ "\nSlim strip under maximized windows");
		Add(Labels.OledPixelShift);
		Add(new("Smart scenes", "Auto follows games, calls, focus timers and full-screen PowerPoint or WPS slides. It restores your usual layout when they end."),
			Actions("Work · quiet alerts", "Game · hide the bar", "Meeting · calls first", "Present · hide overlays"));
		Add(Labels.EdgeMargin);
		Add(Labels.HeightOnTheSide);
		if (context.MonitorCount > 1)
		{
			Add(Labels.Monitor);
			Add(Labels.AdjustScreen, fallback: Labels.Monitor);
			Add(Labels.ScreenLayout, OptionAliases(Labels.ScreenLayoutOptionHelp, "follow", "custom"), fallback: Labels.Monitor);
		}
		Add(Labels.Position, Actions("Left", "Center", "Right", "Left side", "Right side", "Bottom"));
		Add(Labels.HorizontalPosition);
		Add(Labels.MinimalStrip);
		Add(Labels.AvoidWindowControls);
		Add(Labels.HiddenUntilHover);
		Add(Labels.ShowMediaWhenHidden, fallback: Labels.HiddenUntilHover);
		Add(Labels.OpenTab, Actions("Last tab", "Music"));
		Add(Labels.OpenDelay);
		Add(Labels.SlimOpenDelay);
		Add(Labels.OverlayOpenDelay);
		Add(Labels.ReverseScrolling);

		page = "Activities";
		Add(Labels.ActivityManager);
		Add(Labels.Volume);
		Add(Labels.VolumePopup(settings.ReplaceVolumeFlyout && context.IsVolumeFlyoutHidden?.Invoke() == false));
		Add(Labels.Brightness);
		Add(Labels.Battery);
		Add(Labels.BluetoothDevices);
		Add(Labels.PeripheralLowBattery);
		Add(Labels.UsbDevices);
		Add(Labels.InputSwitcher, Actions("IME", "Input method", "输入法", "切换输入法"));
		Add(Labels.CapsLockAndNumLock);
		Add(Labels.SensorIndicator);
		Add(Labels.IgnoreTheseApps, fallback: Labels.SensorIndicator);
		Add(Labels.Downloads);
		Add(Labels.AutoSwitchHeadphones);
		Add(Labels.Lyrics);
		Add(Labels.SongTitle);
		Add(Labels.MusicFrom);
		Add(Labels.TimeLeft);

		page = "MenuBar";
		Add(Labels.MacMenuBar, Actions("macOS-style menu bar", "Menu bar", "Top bar", "顶栏", "状态栏", "分离布局"));
		Add(Labels.MenuCoexistence, OptionAliases(Labels.MenuCoexistenceHelp, "smart", "compact", "custom")
			+ "\n" + Actions("Smart", "Compact", "Custom"), fallback: Labels.MacMenuBar);
		Add(Labels.MenuTransparent, fallback: Labels.MacMenuBar);
		Add(Labels.MenuGlass, Actions("Automatic", "Light", "Dark", "Glass", "玻璃"), fallback: Labels.MacMenuBar);
		Add(Labels.MenuApp, fallback: Labels.MacMenuBar);
		Add(Labels.MenuIcons, fallback: Labels.MenuCoexistence);
		Add(Labels.MenuClock, fallback: Labels.MenuCoexistence);
		page = "MenuBarIcons";
		Add(Labels.MenuTray);
		Add(Labels.MenuMonoTray, Actions("Mono", "单色", "彩色图标"), fallback: Labels.MenuTray);
		Add(Labels.MenuTrayLimit, Actions("Pin tray icons", "固定图标", "托盘数量", "折叠"), fallback: Labels.MenuTray);
		if (settings.MacMenuBar) AddSharedStatus(Labels.MenuTray);
		Add(Labels.MenuNetwork, "Wi-Fi");
		Add(Labels.MenuBluetooth);
		Add(Labels.MenuVolume);
		Add(Labels.MenuBell);
		Add(Labels.MenuBattery);
		Add(Labels.MenuBatteryPercent, fallback: Labels.MenuBattery);
		page = "MenuBarClock";
		Add(Labels.MenuShowClock);
		Add(Labels.MenuDate, fallback: Labels.MenuShowClock);
		Add(Labels.MenuWeekday, fallback: Labels.MenuShowClock);
		if (settings.MacMenuBar) Add(Labels.TaskbarClockSeconds, fallback: Labels.MenuShowClock);

		page = "Taskbar";
		Add(Labels.AutoHideOnSide);
		Add(Labels.HideTheTaskbar);
		Add(Labels.AppsOnOwnScreen);
		Add(Labels.OnEveryScreen);
		Add(Labels.HideOverMaximizedWindows);
		Add(Labels.DockSize);
		Add(Labels.DockEffect);
		Add(Labels.TrayDock);
		Add(Labels.WindowPreviews);
		Add(Labels.TaskbarNumberKeys);
		Add(Labels.AppVolume);
		Add(Labels.WheelSwitchWindows);
		Add(Labels.TaskbarStyle, Actions("Island", "Notch", "Compact Dock", "Tray", "托盘", "收起托盘"));
		Add(Labels.TaskbarBackground, Actions("Dock", "Follow appearance", "Transparent", "Glass", "Acrylic"));
		Add(Labels.TaskbarScale);
		Add(Labels.TaskbarDisplay, Actions("Size and auto-hide", "Global"), fallback: Labels.TaskbarScale);
		Add(Labels.CustomizeTaskbarDisplay, Actions("Follow global"), fallback: Labels.TaskbarDisplay);
		Add(Labels.TaskbarAppProgress);
		Add(Labels.TaskbarIconScale, Actions("Icon size", "Taskbar icon size", "图标大小", "任务栏图标大小"));
		Add(Labels.TaskbarPosition, Actions("Bottom", "Left", "Right"));
		if (!settings.MacMenuBar && !settings.CompactTaskbar)
		{
			Add(Labels.SystemPanelStyle, Actions("Control Center", "Quick settings", "Glimbar", "Windows", "系统面板", "快捷设置", "控制中心"));
			AddSharedStatus(null);
			Add(Labels.TaskbarClockSeconds);
		}
		Add(Labels.GlimbarStart);
		Add(Labels.GlimbarTaskbar);

		page = "Windowing";
		Add(Labels.AltTabStyle, OptionAliases(Labels.AltTabStyleOptionHelp, "ring", "fan", "flip") + "\n" + Actions("Alt+Tab", "Ring", "Fan", "Flip"));
		Add(Labels.CustomAltTabAnimation);
		Add(Labels.TaskView, Actions("Task view", "Win+Tab", "Win Tab"));
		Add(Labels.TouchpadGestures, Actions("Gesture actions", "Three fingers", "Four fingers", "Swipe up", "Swipe down", "Swipe left", "Swipe right",
			"Tap", "Switch windows", "Switch desktops", "Show desktop") + "\nTrackpad\n3-finger\n4-finger\nThree-finger\nFour-finger\n触摸板");
		Add(Labels.WindowsTouchpad, Actions("Open Windows settings", "Touchpad"));

		page = "Launchpad";
		Add(Labels.Launchpad, Actions("Launchpad"));
		Add(Labels.OrganizeApps, Actions("Open Launchpad"));
		Add(Labels.LaunchpadShortcut, Actions("Change shortcut"));
		Add(Labels.LaunchpadOnTaskbar);
		if (settings.MacMenuBar && settings.CustomTaskbar) Add(Labels.LaunchpadOnDock);
		Add(Labels.LaunchpadIconSize, Actions("Icon size", "Icons"));
		Add(Labels.LaunchpadGestures, Actions("Set up gestures"));

		page = "Notifications";
		Add(Labels.NotificationsTab);
		Add(Labels.ClockTimes);
		Add(Labels.NotificationsInFullscreen);
		Add(Labels.NotificationsInGames);
		if (context.MonitorCount > 1) Add(Labels.SmartNotificationScreens);
		Add(Labels.FullscreenNotificationSummary);
		Add(Labels.NotificationMuteMenu);
		Add(Labels.WindowsNotificationMirror);
		Add(Labels.WindowsNotificationEvents);
		Add(Labels.WindowsNotificationTakeover);
		Add(Labels.WindowsNotificationAccess, fallback: Labels.WindowsNotificationMirror);
		Add(Labels.WindowsNotificationHideBody);
		Add(Labels.WindowsNotificationApps, fallback: Labels.TaskbarFlashAlerts);
		Add(Labels.TaskbarFlashAlerts);

		page = "Panels";
		Add(Labels.FilesTab);
		Add(Labels.RememberPinnedShelfItems);
		Add(Labels.SendToPhone);
		Add(Labels.CopiedTextOnThePhone);
		Add(Labels.ClipboardHistory);
		Add(Labels.ClearClipboardHistory);
		Add(Labels.CopyNotice);
		Add(Labels.ClipboardLayout, Actions("Cards", "List"));
		Add(Labels.EntriesToKeep);
		Add(Labels.HoursToKeepThem);
		Add(new("Snippets"), Actions("Add snippet", "Clipboard", "常用文本", "剪贴板片段"));
		Add(Labels.ControlsTab);
		Add(Labels.PowerButtons, aliases: OptionAliases(Labels.PowerButtonsOptionHelp, "auto", "modes", "plans"));
		Add(Labels.LauncherTab);
		Add(Labels.ProxyTab);
		Add(Labels.ProxyController);
		Add(Labels.ProxySecret);
		for (int i = 1; i <= 6; i++) Add(new(GlimbarLocalization.TranslateFormat("Slot {0}", i)),
			string.Format(Alternate("Slot {0}"), i) + "\n" + Actions("Launcher"));
		Add(Labels.CallTimer, Actions("Calls"));
		Add(Labels.MicrophoneHUD);
		Add(Labels.CallTab);
		Add(Labels.MeetingClock);

		page = "Widgets";
		Add(Labels.OnlineWidgets);
		Add(Labels.ClockStyle, Actions("World clock", "Analog clock", "Date clock"));
		Add(Labels.DayClockSize, Actions("Date clock"), fallback: Labels.ClockStyle);
		Add(Labels.DayClockStyle, Actions("Date clock"), fallback: Labels.ClockStyle);
		Add(Labels.DayClockColour, Actions("Analog clock", "Date clock"), fallback: Labels.ClockStyle);
		Add(Labels.WorldClock, Actions("World clock"), fallback: Labels.ClockStyle);
		Add(Labels.SecondCity, Actions("World clock"), fallback: Labels.ClockStyle);
		Add(Labels.ThirdCity, Actions("World clock"), fallback: Labels.ClockStyle);
		foreach (var tile in WidgetListNormalizer.AllTiles)
		{
			var (name, description) = GetWidgetInfo(tile);
			Add(new(name, description), widgetTile: true);
		}
		Add(Labels.LockDesktopWidgets);
		Add(Labels.SnapDesktopWidgets);
		if (context.ArrangeDesktopWidgets != null) Add(Labels.ArrangeDesktopWidgets);
		if (context.ClearDesktopWidgets != null) Add(Labels.ClearDesktopWidgets);
		Add(Labels.CalendarFeed);
		Add(Labels.FocusMinutes);
		Add(Labels.BreakMinutes);
		Add(Labels.Place);
		Add(Labels.Fahrenheit);
		Add(Labels.WeatherLook, Actions("Minimal", "Colourful"));
		Add(Labels.TimeFormat, aliases: OptionAliases(Labels.TimeFormatOptionHelp, "system", "12h", "24h") + "\n" + Actions("System", "12-hour", "24-hour"));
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
		Add(Labels.CpuTemperature, Actions("PawnIO", "UAC", "Ask each time", "Automatic"));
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
		foreach (var action in IslandActionCatalog.HotkeyActions)
			Add(new(action.Label), settings.Hotkeys.FirstOrDefault(binding => binding.Action == action.Key)?.Gesture);

		page = "Advanced";
		Add(Labels.ProcessorDrawing(D3D12CompositionRenderer.AffectedAdapterName != null));
		Add(Labels.CrashReport, aliases: Actions("Diagnostics", "Save report"));
		Add(Labels.PerformanceDiagnostics);
		Add(Labels.FrameTimings, aliases: Actions("Export timings"));
		Add(ExportPreferences, Actions("Transfer settings", "Backup", "Export configuration", "导出配置", "备份设置"));
		Add(ImportPreferences, Actions("Transfer settings", "Restore settings", "Import configuration", "导入配置", "恢复设置"));

		page = "About";
		Add(Labels.Version);
		Add(Labels.AutoCheckForUpdates);
		Add(Labels.AutoUpdate);
		Add(Labels.UpdateSource, aliases: OptionAliases(Labels.UpdateSourceOptionHelp, "auto", "github", "gitee"));
		Add(Labels.Updates);
		Add(Labels.Changelog);
		Add(Labels.AppData);
		Add(Labels.GitHub);
		Add(Labels.License);
		Add(Labels.Privacy);
		return entries.OrderBy(entry => Array.IndexOf(PageOrder, SidebarPage(entry.Page))).ToArray();

		void AddSharedStatus(SettingText? tray)
		{
			if (tray == null) Add(Labels.ShowEveryTrayIcon);
			else Add(Labels.MenuTrayAll, Actions(Labels.ShowEveryTrayIcon.Title), fallback: tray);
			Add(Labels.ChooseWhichIconsShow, fallback: tray);
			Add(Labels.KeyboardLanguage, Actions("IME", "输入法"));
			Add(Labels.TaskbarMediaControls);
			Add(Labels.TaskbarFocusTimer);
		}

		static string OptionAliases(Func<string, string> help, params string[] keys) =>
			Actions([.. keys, .. keys.Select(help)]);
	}
}
