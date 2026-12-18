using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private SettingsContext CreateSettingsContext() => new(
		isPackaged: WindowsPackageIdentity.IsPackaged,
		isStartupEnabled: StartupRegistration.GetCachedEnabledState,
		setStartup: StartupRegistration.SetEnabled,
		monitorCount: Win32NativeApi.EnumerateMonitors().Count,
		hasFpsPermission: FpsCounterPermission.IsPerformanceLoggingUser,
		isFpsGroupMember: FpsCounterPermission.TryGetPermission,
		grantFpsPermission: FpsCounterPermission.GrantPermission,
		widgetPreview: RenderWidgetTileAsync,
		clearDesktopWidgets: () => PostToMainThread(ClearDesktopWidgets),
		mediaApps: _mediaSession.GetSeenAppIds,
		privacyApps: GetPrivacyApps,
		isVolumeFlyoutHidden: () => _volumeFlyoutHider.HasFlyout())
	{
		ArrangeDesktopWidgets = () => PostToMainThread(() => ArrangeDesktopWidgets(null)),
		RunCaptureAction = action => PostToMainThread(() =>
		{
			// The settings window has just minimized. Use the same actions as the island's capture library.
			if (action == IslandActionCatalog.Screenshot) BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Screenshot);
			else if (action == IslandActionCatalog.ScreenRecord) BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Recording);
		}),
		RequestUpdateRestart = () => RequestShutdown("installing an update"),
		ClearClipboardHistory = () => PostToMainThread(() => _clipboardHistoryStore.ClearAll()),
		StartTour = () => PostToMainThread(_onboarding.StartTour),
		HotkeyRegistrations = () => _globalHotkeyService.RegistrationResults,
		AddReminder = _reminders.AddToSettings,
		ShowReminderEditor = _reminders.ShowReminderEditor
	};

	private IReadOnlyList<string> GetPrivacyApps()
	{
		var active = _privacyConsentMonitor.AllSensorUses.Select(sensor => sensor.Id);
		return SensorActivityReader.DistinctProcesses(active.Concat(PrivacyConsentMonitor.GetRecentSensorApps()));
	}

	private void OpenSettingsSection(string section, string item)
	{
		WindowServices.Settings.PendingSettingsTarget = (section, item);
		OpenSettingsWindow();
	}

	private void OpenSettingsWindow()
	{
		WindowServices.Settings.ShowSettingsWindow(_settings, CreateSettingsContext(), QueueSettingsEdit);
	}

	private void QueueSettingsEdit(Func<AppSettings, AppSettings> edit)
	{
		_pendingSettingsUpdates.Enqueue(edit);
		InvalidateIsland();
	}

	internal static AppSettings? DrainSettingsEdits(AppSettings current, ConcurrentQueue<Func<AppSettings, AppSettings>> edits)
	{
		AppSettings? updated = null;
		while (edits.TryDequeue(out var edit))
		{
			try
			{
				updated = edit(updated ?? current);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings edit skipped: " + exception.Message);
			}
		}
		return updated;
	}

	private void ApplyPendingSettings(bool shuttingDown = false)
	{
		var previous = _settings;
		if (DrainSettingsEdits(previous, _pendingSettingsUpdates) is not { } updated) return;
		_settings = updated;
		QueueSettingsSave();
		if (shuttingDown) return;
		ApplySettings(updated, previous);
		WindowServices.Settings.PushSettings(updated);
	}

	private float ComputeRevealWidth(AppSettings settings, float scale)
	{
		return _islandMetrics.ExpandedRadius * scale * RevealGeometry.NormalizePercent(settings.CornerRoundness);
	}

	private void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		ResetInstantReplayPromptOnThemeChange(settings, previous);
		var theme = ApplyThemeAndFonts(settings, previous);
		ApplyMediaAndWidgetPreferences(settings, previous, theme);
		foreach (var window in _islandWindows)
		{
			window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(settings.IdlePet));
			ApplyRendererPreferences(window.Renderer, settings, theme);
			window.SetAcrylicEnabled(theme.Acrylic);
			window.HoverDelay = HoverDelays.FromMilliseconds(settings.HoverDelayMs);
			ApplyAccessibilitySettings(window);
			ApplyPanelGeometry(window.PanelController, settings);
			window.PanelController.SetIdleWidth(IdleFaceCatalog.GetMinWidth(IdleFaceCatalog.ParseFaceKind(settings.IdleShows), IslandMetrics.Default.IdleWidth));
			window.PanelController.SetOverlayWidth(ComputeOverlayStripWidth(settings, window));
			ApplyPanelAvailability(window.PanelController, settings, DemoMode == "agents", DemoMode == "proxy");
		}
		ApplyWindowLayoutChanges(settings, previous);
		ApplyServicePreferences(settings, previous);
		_updates.ApplySettings(settings, previous);
		ApplyIntegrationSettings(settings, previous);
		_reminders.ApplyLayout();
		ApplyHotkeySettings(settings, previous);
		_redraw.Request();
	}

	private void RefreshLanguageFonts(AppSettings settings)
	{
		foreach (IslandWindow window in _islandWindows)
		{
			window.Renderer.ReloadFonts();
			window.NeedsRedraw = true;
		}
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
		{
			bar.TaskbarRenderer.RefreshLanguageFonts();
			bar.NeedsRedraw = true;
		}
		_taskbarPreviewController?.CardRenderer.RefreshLanguageFont();
		_lyricsDrawer?.RequestRender();
		_phoneShare.RequestRender();
	}

	private ThemePalette ApplyThemeAndFonts(AppSettings settings, AppSettings? previous)
	{
		if (previous is not null && settings.Language != previous.Language)
		{
			GlimbarLocalization.SetLanguage(settings.Language);
			RefreshLanguageFonts(settings);
		}
		ThemePalette theme = ThemePalette.Resolve(ResolveEffectiveSurface(settings), settings.Accent, settings.AccentCustom);
		foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
		{
			bar.TaskbarRenderer.Theme = theme;
			bar.NeedsRedraw = true;
		}
		LiquidMorphController.FillColor = theme.Pill.WithAlpha((byte)(theme.Glass ? 217 : byte.MaxValue));
		DisplayColorFilter.SetGlassBlurPercent(settings.GlassBlur);
		if (previous is not null && settings.GlassBlur != previous.GlassBlur)
		{
			foreach (IslandWindow window in _islandWindows)
			{
				window.NeedsRedraw = true;
			}
		}
		return theme;
	}

	private void ApplyMediaAndWidgetPreferences(AppSettings settings, AppSettings? previous, ThemePalette theme)
	{
		_screenRecorder.RecordMicrophone = settings.RecordMicrophone;
		_screenRecorder.RecordPcSound = settings.RecordPcSound;
		if (previous is null || settings.MediaSourceMode != previous.MediaSourceMode || settings.MediaSourceApps != previous.MediaSourceApps)
			_mediaSession.SetSourceFilter(settings.MediaSourceMode, settings.MediaSourceApps);
		if (previous is null || settings.PrivacyIgnoredApps != previous.PrivacyIgnoredApps)
		{
			_privacyConsentMonitor.SetIgnoredApps(settings.PrivacyIgnoredApps);
			_audioSessionMonitor.SetIgnoredApps(settings.PrivacyIgnoredApps);
		}
		TimeFormatSetting.TimeFormatMode = TimeFormatSetting.ParseMode(settings.TimeFormat);
		WeatherStyleSetting.Style = WeatherStyleSetting.ParseStyle(settings.WeatherLook);
		// The window thread needs the face before it creates the initial placeholder and menu.
		WindowServices.Widgets.ClockStyle = WidgetTypeRules.NormalizeClockStyle(settings.ClockStyle);
		if (previous is null || settings.DesktopWidgets != previous.DesktopWidgets)
		{
			RestoreDesktopWidgets();
		}
		InvalidateDesktopWidgetRenderCache();
		if (previous is not null && (settings.Todos != previous.Todos || settings.DesktopWidgets != previous.DesktopWidgets || settings.Reminders != previous.Reminders))
		{
			WindowServices.Settings.RefreshSettingsSnapshot(snapshot => snapshot with
			{
				Todos = settings.Todos,
				DesktopWidgets = settings.DesktopWidgets,
				Reminders = settings.Reminders
			});
		}
		_phoneShare.ApplyTheme(theme, ComputeRevealWidth(settings, 0.6f));
	}

	private static void ApplyRendererPreferences(IslandRenderer renderer, AppSettings settings, ThemePalette theme)
	{
		renderer.Theme = theme;
		renderer.OpenScale = settings.OpenScale;
		renderer.UseVisualizerBars = settings.Visualizer == "bars";
		renderer.UseThemeVisualizerColor = settings.VisualizerColor == "theme";
		renderer.NetworkInBits = settings.NetworkInBits;
		renderer.NoticeClockTime = settings.NoticeClockTime;
		renderer.StatsFahrenheit = settings.StatsFahrenheit ?? settings.WeatherFahrenheit;
		renderer.OverlayBars = settings.OverlayBars;
		renderer.OverlayBackground = IslandSurfaceMapper.ParseBackground(settings.GameStripBackground);
		renderer.UseAlbumBackground = LyricStyleCatalog.IsParticleStyle(settings.MusicBackground);
		renderer.ProgressBarStyle = LyricStyleCatalog.NormalizeStyle(settings.ProgressBar);
		renderer.ClipboardList = settings.ClipboardList;
	}

	private static void ApplyPanelGeometry(CardPanelController controller, AppSettings settings)
	{
		controller.MaximizedWindowMode = settings.MaximizedWindowMode;
		controller.SetHiddenUntilHover(settings.HiddenUntilHover);
		controller.SetShowMediaWhenHidden(settings.ShowMediaWhenHidden);
		controller.SetTitleInPill(settings.TitleInPill);
		controller.SetCornerRoundness(RevealGeometry.NormalizePercent(settings.CornerRoundness));
		controller.SetTopGap(settings.TopGapDip);
		controller.AnimationSpeedMultiplier = AnimationSpeed.GetMultiplier(settings.AnimationSpeed);
		controller.SetNotchShape(settings.Shape == IslandShape.Notch);
	}

	internal static void ApplyPanelAvailability(CardPanelController controller, AppSettings settings, bool demoAgents, bool demoProxy = false)
	{
		controller.ShelfEnabled = settings.ShelfEnabled;
		controller.ClipboardEnabled = settings.ClipboardEnabled;
		controller.NotificationsEnabled = settings.NotificationsPanel;
		controller.CameraEnabled = settings.CameraEnabled;
		controller.PhoneShareEnabled = settings.PhoneShare;
		controller.ControlsEnabled = settings.ControlsPanel;
		controller.LauncherEnabled = settings.LauncherPanel;
		controller.AgentsEnabled = settings.AgentsEnabled || demoAgents;
		controller.ProxyEnabled = settings.ProxyPanel || demoProxy;
		controller.OpenLastPanel = settings.OpenOn != "main";
	}

	private void ApplyWindowLayoutChanges(AppSettings settings, AppSettings? previous)
	{
		if (!settings.CameraEnabled)
		{
			_cameraCaptureService.StopCapture();
		}
		if (previous is not null && settings.PowerRow != previous.PowerRow)
		{
			_powerRowOverride = null;
		}
		if (previous is not null && settings.ReplaceVolumeFlyout != previous.ReplaceVolumeFlyout)
		{
			if (settings.ReplaceVolumeFlyout)
			{
				_volumeFlyoutHider.TryEnableHiding();
			}
			else
			{
				_volumeFlyoutHider.DisableAndRestoreFlyouts();
			}
		}
		if (previous == null) return;
		if (RequiresLayoutRebuild(settings, previous))
		{
			RebuildIslandLayout(false);
			return;
		}

		bool widthChanged = IslandWindow.MeasureOverlayWidth(settings) != IslandWindow.MeasureOverlayWidth(previous);
		if (!widthChanged && settings.GamerOverlay == previous.GamerOverlay) return;
		foreach (var window in _islandWindows)
		{
			if (widthChanged) window.Reposition(window.Monitor, settings);
			window.PanelController.SetOverlayWidth(ComputeOverlayStripWidth(settings, window));
		}
	}

	internal static bool RequiresLayoutRebuild(AppSettings settings, AppSettings previous) =>
		settings.Position != previous.Position || settings.EdgeMargin != previous.EdgeMargin ||
		settings.TopGap != previous.TopGap || settings.AllMonitors != previous.AllMonitors ||
		settings.Monitor != previous.Monitor || settings.SidePosition != previous.SidePosition ||
		settings.Size != previous.Size || settings.OpenSize != previous.OpenSize ||
		settings.TaskbarPosition != previous.TaskbarPosition || settings.CustomTaskbar != previous.CustomTaskbar;

	private void ApplyServicePreferences(AppSettings settings, AppSettings? previous)
	{
		_focusTimer.FocusSeconds = Math.Max(60, settings.FocusMinutes * 60);
		_focusTimer.BreakSeconds = Math.Max(60, settings.BreakMinutes * 60);
		_clipboardHistoryStore.HistorySize = Math.Clamp(settings.ClipboardHistorySize, 3, 50);
		_clipboardHistoryStore.RetentionPeriod = TimeSpan.FromHours(Math.Clamp(settings.ClipboardKeepHours, 1, 720));
		_clipboardHistoryStore.SetCaptureEnabled(settings.ClipboardEnabled);
		if (settings.PhoneShareCopiedText != previous?.PhoneShareCopiedText || settings.PhoneShare != previous?.PhoneShare)
			_phoneShare.RefreshClipboard();
		_shelfService.IsDropEnabled = settings.ShelfEnabled;
		_calendarSubscriptionService.SetSubscriptionSource(settings.CalendarIcsUrl);
		WindowServices.Widgets.DayClockColor = DatePartFormatter.NormalizeColor(settings.DayClockColor);
		WindowServices.Widgets.DayClockStyle = DatePartFormatter.NormalizeStyle(settings.DayClockStyle);
		WindowServices.Widgets.WidgetsLocked = settings.LockDesktopWidgets;
		_weatherService.SetAirQualityEnabled(IsWidgetEnabled(settings, WidgetTiles.Air));
		_connectivityMonitor.Host = settings.PingHost;
		if (settings.SitesWatch != previous?.SitesWatch)
			_websiteWidgetService.SetSites(TextLinkParser.FindLinks(settings.SitesWatch));
		if (settings.CurrencyWatch != previous?.CurrencyWatch)
			_currencyRateService.Configure(settings.CurrencyWatch);
		bool weatherEnabled = HasWeatherOrIdleFace(settings);
		string location = weatherEnabled ? settings.WeatherLocation : "";
		if (weatherEnabled && string.IsNullOrWhiteSpace(location))
			_weatherService.ConfigureAutomatic(settings.WeatherFahrenheit);
		else
			_weatherService.Configure(location, settings.WeatherLatitude, settings.WeatherLongitude, settings.WeatherFahrenheit);
		_lyricsService.SetEnabled(settings.ShowLyrics);
		bool proxyEnabled = DemoMode != "proxy" &&
			(settings.ProxyPanel || IsWidgetEnabled(settings, WidgetTiles.Proxy));
		bool proxyWasEnabled = previous is not null && DemoMode != "proxy" &&
			(previous.ProxyPanel || IsWidgetEnabled(previous, WidgetTiles.Proxy));
		if (previous is null || settings.ProxyPanel != previous.ProxyPanel
			|| proxyEnabled != proxyWasEnabled
			|| settings.ProxyController != previous.ProxyController
			|| settings.ProxySecretProtected != previous.ProxySecretProtected)
		{
			_proxyCoordinator.Configure(proxyEnabled, settings.ProxyController,
				proxyEnabled ? DpapiStringProtector.Unprotect(settings.ProxySecretProtected) : "");
		}
	}

	internal static IEnumerable<HotkeyBinding> ActiveHotkeys(AppSettings settings)
	{
		return settings.Hotkeys;
	}

	private void ApplyHotkeySettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || !settings.Hotkeys.SequenceEqual(previous.Hotkeys))
		{
			var results = _globalHotkeyService.RegisterHotkeys(ActiveHotkeys(settings));
			WindowServices.Settings.RefreshHotkeyRegistrationResults(results);
		}
	}

	internal void OpenSettingsFromExternalLaunch() => PostToMainThread(OpenSettingsWindow);

	private void PersistActiveCardPanel()
	{
		foreach (var window in _islandWindows)
		{
			var selected = window.PanelController.LastPanel;
			if (selected == _lastCardPanel) continue;

			_lastCardPanel = selected;
			_settings = _settings with { LastPanel = selected.ToString() };
			QueueSettingsSave();
			foreach (var other in _islandWindows)
				other.PanelController.LastPanel = selected;
			break;
		}
	}

	private void QueueSettingsSave() => _settingsSaves.Enqueue(_settings);

	private void OnSettingsSaveFailed() => PostToMainThread(() => ShowNotification(
		GlimbarLocalization.Translate("Settings not saved"),
		GlimbarLocalization.Translate("We'll try again automatically. Click to retry now."),
		_settingsSaves.Retry, 6f, NoticeGlyph.Warning));

	private void WarnUnsafeSurface()
	{
		if (SurfaceSafetyGuard.ConsumeLastFailure() != null)
		{
			WindowServices.Dialogs.ShowInformationDialog(_settings, "Back to Black", "Glimbar closed while using a see-through surface, so it's back to Black. You can try it again in Settings > Appearance.");
		}
	}

	private void WarnUnsafeWallpaper()
	{
		if (WallpaperSafetyGuard.DisabledAfterCrash)
		{
			WindowServices.Dialogs.ShowInformationDialog(_settings, GlimbarLocalization.Translate("Live wallpaper turned off"),
				GlimbarLocalization.Translate("Glimbar closed while starting the wallpaper. If you use the NVIDIA overlay, disable Game Filters and Photo Mode in the NVIDIA app. Try again in Settings > Desktop visuals."));
		}
	}

	private void ReplaceSettings(AppSettings settings)
	{
		var previous = _settings;
		_settings = settings;
		QueueSettingsSave();
		ApplySettings(settings, previous);
		WindowServices.Settings.PushSettings(settings);
	}
}
