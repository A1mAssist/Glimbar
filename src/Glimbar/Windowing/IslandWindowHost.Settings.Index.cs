using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Agents;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal readonly record struct SearchEntry(string Page, string Title, string Description, string PageLabel,
		string? Aliases = null, bool HasCaptureNote = false, string? Destination = null, bool WidgetTile = false)
	{
		internal bool SimpleText { get; } = IsSimpleSearchText(Title) && IsSimpleSearchText(Description)
			&& IsSimpleSearchText(PageLabel) && (Aliases == null || IsSimpleSearchText(Aliases));
	}

	private static SettingText AgentConnectionText(AgentKind kind, SettingText setting) =>
		new(setting.Title, GlimbarLocalization.Translate(setting.Description) + "\n" + AgentHookConfigurator.GetHookConfigPath(kind));

	private static SettingText CustomAgentText(string name, int port) =>
		new(name, GlimbarLocalization.TranslateFormat("Reports to {0}", AgentNotifier.BuildNotifyUrl(name, port)));

	private static SettingText ExtensionText(BrowserExtension extension) =>
		new(extension.Name, extension.Id.StartsWith("folder-", StringComparison.Ordinal) ? extension.Folder : "From the Chrome Web Store");

	// No controls, page constructors or editor callbacks on the search worker. Keep ties in sidebar order.
	internal static SearchEntry[] BuildSettingsIndex(AppSettings settings, SettingsContext context)
	{
		var entries = new List<SearchEntry>(224);
		string page = "General";
		string pageLabel = "";
		void Add(SettingText text, string? aliases = null, bool hasCaptureNote = false, string? destination = null, bool widgetTile = false)
		{
			if (text.Title.Length == 0) return;
			string title = GlimbarLocalization.Translate(text.Title);
			if (title != text.Title) aliases = aliases == null ? text.Title : text.Title + "\n" + aliases;
			if (entries.Count == 0 || entries[^1].Page != page) pageLabel = GlimbarLocalization.Translate(FindExtension(page)?.Label.Title ?? page);
			entries.Add(new(page, title, GlimbarLocalization.Translate(text.Description), pageLabel, aliases, hasCaptureNote, destination, widgetTile));
		}
		Add(Labels.Language);
		Add(Labels.RunAtStartup);
		Add(Labels.SlimStrip);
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
		Add(Labels.Shape);
		Add(Labels.RestingFace);
		Add(Labels.Size);
		Add(Labels.OpenSize);
		Add(Labels.Motion);
		Add(Labels.Visualizer);
		Add(Labels.Font);
		Add(Labels.Corners);
		// The capability probe can start WinRT. Search only needs it if the answer changes a match.
		Add(Labels.Surface, hasCaptureNote: true);
		Add(Labels.Accent);
		if (settings.Accent == ThemePalette.CustomAccentKey) Add(Labels.AccentCustom);
		Add(Labels.Background);
		Add(Labels.ProgressBar);

		page = "Island";
		Add(Labels.EdgeMargin);
		Add(Labels.HeightOnTheSide);
		Add(Labels.Monitor);
		Add(Labels.Position);
		Add(Labels.HiddenUntilHover);
		Add(Labels.OpenDelay);
		Add(Labels.ReverseScrolling);
		Add(Labels.AnimationSpeed);
		Add(Labels.Volume);
		Add(Labels.VolumePopup(settings.ReplaceVolumeFlyout && context.IsVolumeFlyoutHidden?.Invoke() == false));
		Add(Labels.Brightness);
		Add(Labels.Battery);
		Add(Labels.BluetoothDevices);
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
		Add(Labels.WindowPreviews);
		Add(Labels.TaskbarNumberKeys);
		Add(Labels.TaskbarStyle);
		Add(Labels.TaskbarPosition);
		Add(Labels.KeyboardLanguage);
		Add(Labels.TaskbarMediaControls);
		Add(Labels.TaskbarClockSeconds);
		Add(Labels.GlimbarStart);
		Add(Labels.GlimbarTaskbar);
		Add(Labels.AltTabStyle);
		Add(Labels.CustomAltTabAnimation);

		page = "Panels";
		Add(Labels.NotificationTime);
		Add(Labels.MirrorNotifications(context));
		Add(Labels.OnlyInTheIsland);
		Add(Labels.NotificationsTab);
		Add(Labels.ClockTimes);
		Add(Labels.FilesTab);
		Add(Labels.SendToPhone);
		Add(Labels.CopiedTextOnThePhone);
		Add(Labels.ClipboardHistory);
		Add(Labels.CopyNotice);
		Add(Labels.ClipboardLayout);
		Add(Labels.EntriesToKeep);
		Add(Labels.HoursToKeepThem);
		Add(Labels.ControlsTab);
		Add(Labels.PowerButtons);
		Add(Labels.LauncherTab);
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
		Add(Labels.TimeFormat);
		Add(Labels.PhotosFolder);
		Add(Labels.CountdownDate);
		Add(Labels.Countdown);
		Add(Labels.RemindMe);
		Add(Labels.ReminderSound);

		page = "Extensions";
		foreach (var extension in Extensions)
			Add(extension.Label, Actions(extension.Id), destination: extension.Id);

		page = "Wallpaper";
		Add(Labels.PlayALiveWallpaper);
		Add(Labels.Video);
		Add(Labels.Hue);
		Add(Labels.Saturation);
		Add(Labels.WallpaperBrightness);
		Add(Labels.Contrast);
		Add(Labels.AsMade);
		Add(Labels.DesktopSnow, Actions("Desktop effects"));

		page = "Streaming";
		Add(Labels.ConnectToOBS, Actions("OBS Studio"));
		Add(Labels.ObsStatus);
		Add(Labels.UseObsSettings);
		Add(Labels.ObsPort);
		Add(Labels.ObsPassword);
		Add(Labels.ChatOverlay, Actions("Stream chat"));
		Add(Labels.TwitchChannel, Actions("Twitch chat"));
		Add(Labels.YouTubeChannel, Actions("YouTube chat"));
		Add(Labels.ChatPopups);
		Add(Labels.ChatBackground, Actions("Chat appearance"));
		Add(Labels.BackgroundOpacity);
		Add(Labels.TextColour);
		Add(Labels.ChatTextSize);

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

		page = "Web workspace";
		Add(Labels.WebTab, Actions("Web panel"));
		Add(Labels.AddWebsite, Actions("Website shortcuts"));
		foreach (var site in BrowserChromeController.BuiltInSites) Add(new(site.Name, site.Url));
		foreach (var pin in settings.WebPins) Add(WebShortcutText(pin));
		Add(Labels.AddAnExtension, Actions("Browser extensions"));
		Add(Labels.LoadAnUnpackedFolder);
		foreach (var extension in settings.WebExtensions) Add(ExtensionText(extension));

		page = "AI agents";
		Add(Labels.ShowAgents);
		Add(Labels.AgentNotifications);
		Add(AgentConnectionText(AgentKind.Claude, Labels.ClaudeCode));
		Add(AgentConnectionText(AgentKind.Codex, Labels.Codex));
		Add(AgentConnectionText(AgentKind.Antigravity, Labels.Antigravity));
		Add(AgentConnectionText(AgentKind.Hermes, Labels.Hermes));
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
		Add(Labels.Footprint, aliases: Actions("Footprint", "Copy as image", "Measuring…"));

		page = "About";
		Add(Labels.Version);
		return entries.ToArray();

		static string Actions(params string[] labels)
		{
			string keys = string.Join('\n', labels);
			if (GlimbarLocalization.CurrentLanguage.Code == "en") return keys;
			return keys + "\n" + string.Join('\n', Array.ConvertAll(labels, GlimbarLocalization.Translate));
		}
	}
}
