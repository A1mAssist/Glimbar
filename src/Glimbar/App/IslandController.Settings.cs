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
		notificationsAllowed: _notificationListenerService.Access == NotificationAccess.Allowed,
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
		RunCaptureAction = action => PostToMainThread(() =>
		{
			// The settings window has just minimized. Use the same actions as the island's capture library.
			if (action == IslandActionCatalog.Screenshot) BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Screenshot);
			else if (action == IslandActionCatalog.ScreenRecord) BeginCapture(IslandWindow, Glimbar.Core.Integrations.CaptureKind.Recording);
		})
	};

	private IReadOnlyList<string> GetPrivacyApps()
	{
		var active = _privacyConsentMonitor.AllSensorUses.Select(sensor => sensor.Id);
		return SensorActivityReader.DistinctProcesses(active.Concat(PrivacyConsentMonitor.GetRecentSensorApps()));
	}

	private void OpenSettingsSection(string section, string item)
	{
		IslandWindowHost.PendingSettingsTarget = (section, item);
		OpenSettingsWindow();
	}

	private void OpenSettingsWindow()
	{
		IslandWindowHost.ShowSettingsWindow(_settings, CreateSettingsContext(), QueueSettingsEdit);
	}

	private void QueueSettingsEdit(Func<AppSettings, AppSettings> edit)
	{
		_pendingSettingsUpdates.Enqueue(edit);
		InvalidateIsland();
	}

	internal static AppSettings? DrainSettingsEdits(AppSettings current, ConcurrentQueue<Func<AppSettings, AppSettings>> edits,
		ClipboardHistoryStore clipboard)
	{
		AppSettings? updated = null;
		bool clearHistory = false;
		while (edits.TryDequeue(out var edit))
		{
			try
			{
				updated = edit(updated ?? current);
				clearHistory |= !updated.ClipboardEnabled;
			}
			catch (Exception exception)
			{
				AppLogger.Log("Settings edit skipped: " + exception.Message);
			}
		}
		// Turning history off is a clear request even when a later edit re-enables it in the same frame.
		if (clearHistory) clipboard.SetCaptureEnabled(false);
		return updated;
	}

	private void ApplyPendingSettings(bool shuttingDown = false)
	{
		var previous = _settings;
		if (DrainSettingsEdits(previous, _pendingSettingsUpdates, _clipboardHistoryStore) is not { } updated) return;
		_settings = updated;
		QueueSettingsSave();
		if (shuttingDown) return;
		ApplySettings(updated, previous);
		IslandWindowHost.PushSettings(updated);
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
			ApplyRendererPreferences(window.Renderer, settings, theme);
			window.SetAcrylicEnabled(theme.Acrylic);
			window.HoverDelay = HoverDelays.FromMilliseconds(settings.HoverDelayMs);
			ApplyAccessibilitySettings(window);
			ApplyPanelGeometry(window.PanelController, settings);
			window.PanelController.SetIdleWidth(IdleFaceCatalog.GetMinWidth(IdleFaceCatalog.ParseFaceKind(settings.IdleShows), IslandMetrics.Default.IdleWidth));
			window.PanelController.SetOverlayWidth(ComputeOverlayStripWidth(settings, window));
			ApplyPanelAvailability(window.PanelController, settings, DemoMode == "agents");
		}
		ApplyWindowLayoutChanges(settings, previous);
		ApplyServicePreferences(settings, previous);
		ApplyIntegrationSettings(settings, previous);
		ApplyReminderLayout();
		ApplyHotkeySettings(settings, previous);
		_redraw.Request();
	}

	private void RefreshLanguageFonts(AppSettings settings)
	{
		FontCatalog.SelectFont(settings.Font);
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
		_chatDrawer?.RequestRender();
		_phoneDrawer?.RequestRender();
	}

	private ThemePalette ApplyThemeAndFonts(AppSettings settings, AppSettings? previous)
	{
		if (previous is not null && (settings.Language != previous.Language || settings.Font != previous.Font))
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
		_browserChromeController.SetTheme(theme, ComputeRevealWidth(settings, 1f));
		if (previous is null || settings.WebExtensions != previous.WebExtensions)
		{
			_browserChromeController.SetExtensions(settings.WebExtensions);
		}
		// The window thread needs the face before it creates the initial placeholder and menu.
		IslandWindowHost.ClockStyle = WidgetTypeRules.NormalizeClockStyle(settings.ClockStyle);
		if (previous is null || settings.DesktopWidgets != previous.DesktopWidgets)
		{
			RestoreDesktopWidgets();
		}
		InvalidateDesktopWidgetRenderCache();
		if (previous is not null && (settings.Todos != previous.Todos || settings.DesktopWidgets != previous.DesktopWidgets || settings.Reminders != previous.Reminders))
		{
			IslandWindowHost.RefreshSettingsSnapshot(snapshot => snapshot with
			{
				Todos = settings.Todos,
				DesktopWidgets = settings.DesktopWidgets,
				Reminders = settings.Reminders
			});
		}
		_phoneDrawer?.ApplyTheme(theme, ComputeRevealWidth(settings, 0.6f));
	}

	private static void ApplyRendererPreferences(IslandRenderer renderer, AppSettings settings, ThemePalette theme)
	{
		renderer.Theme = theme;
		renderer.OpenScale = settings.OpenScale;
		renderer.UseVisualizerBars = settings.Visualizer == "bars";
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
		controller.SlimWhenCovered = settings.SlimWhenCovered;
		controller.SetHiddenUntilHover(settings.HiddenUntilHover);
		controller.SetTitleInPill(settings.TitleInPill);
		controller.SetCornerRoundness(RevealGeometry.NormalizePercent(settings.CornerRoundness));
		controller.SetTopGap(settings.TopGapDip);
		controller.AnimationSpeedMultiplier = AnimationSpeed.GetMultiplier(settings.AnimationSpeed);
		controller.SetNotchShape(settings.Shape == IslandShape.Notch);
	}

	internal static void ApplyPanelAvailability(CardPanelController controller, AppSettings settings, bool demoAgents)
	{
		controller.ShelfEnabled = settings.ShelfEnabled;
		controller.ClipboardEnabled = settings.ClipboardEnabled;
		controller.NotificationsEnabled = settings.NotificationsPanel;
		controller.WebEnabled = settings.WebPanel;
		controller.CameraEnabled = settings.CameraEnabled;
		controller.PhoneShareEnabled = settings.PhoneShare;
		controller.ControlsEnabled = settings.ControlsPanel;
		controller.LauncherEnabled = settings.LauncherPanel;
		controller.DeckEnabled = settings.DeckPanel;
		controller.ChatEnabled = HasChatCredentials(settings);
		controller.AgentsEnabled = settings.AgentsEnabled || demoAgents;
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
			RefreshPhoneClipboard();
		_shelfService.IsDropEnabled = settings.ShelfEnabled;
		_calendarSubscriptionService.SetSubscriptionSource(settings.CalendarIcsUrl);
		string? localWeather = string.IsNullOrWhiteSpace(settings.WeatherLocation) ? DefaultWeatherLocation.Value : null;
		IslandWindowHost.DayClockColor = DatePartFormatter.NormalizeColor(settings.DayClockColor);
		IslandWindowHost.DayClockStyle = DatePartFormatter.NormalizeStyle(settings.DayClockStyle);
		IslandWindowHost.WidgetsLocked = settings.LockDesktopWidgets;
		_weatherService.SetAirQualityEnabled(IsWidgetEnabled(settings, WidgetTiles.Air));
		_connectivityMonitor.Host = settings.PingHost;
		if (settings.SitesWatch != previous?.SitesWatch)
			_websiteWidgetService.SetSites(TextLinkParser.FindLinks(settings.SitesWatch));
		if (settings.CurrencyWatch != previous?.CurrencyWatch)
			_currencyRateService.Configure(settings.CurrencyWatch);
		string location = HasWeatherOrIdleFace(settings) ? localWeather ?? settings.WeatherLocation : "";
		_weatherService.Configure(location, settings.WeatherLatitude, settings.WeatherLongitude, settings.WeatherFahrenheit, localWeather is not null);
		_lyricsService.SetEnabled(settings.ShowLyrics);
		_notificationListenerService.MirrorNotifications = settings.MirrorNotifications;
	}

	internal static IEnumerable<HotkeyBinding> ActiveHotkeys(AppSettings settings)
	{
		foreach (var binding in settings.Hotkeys)
		{
			if (!settings.ObsEnabled && (binding.Action.Equals(IslandActionCatalog.ObsRecord, StringComparison.OrdinalIgnoreCase) ||
				binding.Action.Equals(IslandActionCatalog.ObsStream, StringComparison.OrdinalIgnoreCase))) continue;
			if (binding.Action.Equals(IslandActionCatalog.ChatDrawer, StringComparison.OrdinalIgnoreCase) && !IsChatEnabled(settings)) continue;
			yield return binding;
		}
	}

	private void ApplyHotkeySettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || settings.ObsEnabled != previous.ObsEnabled || IsChatEnabled(settings) != IsChatEnabled(previous)
			|| !settings.Hotkeys.SequenceEqual(previous.Hotkeys))
		{
			_globalHotkeyService.RegisterHotkeys(ActiveHotkeys(settings));
			if (_globalHotkeyService.FallbackHotkeys.TryGetValue("mic-mute", out var shortcut) && shortcut != settings.MuteKeyAnnounced)
			{
				ShowNotification(GlimbarLocalization.TranslateFormat("Mic mute is on {0}", shortcut),
					GlimbarLocalization.Translate("Another app already uses the usual shortcut."), null, 6f);
				_pendingSettingsUpdates.Enqueue(current => current with { MuteKeyAnnounced = shortcut });
			}
		}
	}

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
			IslandWindowHost.ShowInformationDialog(_settings, "Back to Black", "Glimbar closed while using a see-through surface, so it's back to Black. You can try it again in Settings > Appearance.");
		}
	}

	private void WarnUnsafeWallpaper()
	{
		if (WallpaperSafetyGuard.DisabledAfterCrash)
		{
			IslandWindowHost.ShowInformationDialog(_settings, GlimbarLocalization.Translate("Live wallpaper turned off"),
				GlimbarLocalization.Translate("Glimbar closed while starting the wallpaper. If you use the NVIDIA overlay, disable Game Filters and Photo Mode in the NVIDIA app. Try again in Settings > Extensions > Desktop visuals."));
		}
	}

	private void ReplaceSettings(AppSettings settings)
	{
		var previous = _settings;
		_settings = settings;
		QueueSettingsSave();
		ApplySettings(settings, previous);
		IslandWindowHost.PushSettings(settings);
	}
}
