using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Updates;
using Glimbar.App.Features.Widgets;
using Glimbar.Core.Formatting;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Security;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using Glimbar.Widgets;

namespace Glimbar.App.Features.Settings;

internal sealed class SettingsPreferencesCoordinator
{
	private readonly SettingsCoordinator _settings;
	private AppearancePreset? _lastScheduledLook;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly IslandMetrics _islandMetrics;
	private readonly CardRecorderCoordinator _cardRecorder;
	private readonly CaptureCoordinator _capture;
	private readonly MediaCoordinator _media;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
	private readonly AudioCoordinator _audio;
	private readonly DesktopWidgetCoordinator _desktopWidgets;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly WidgetCoordinator _widgets;
	private readonly CameraCaptureService _cameraCaptureService;
	private readonly PowerCoordinator _power;
	private readonly FocusTimerCoordinator _focus;
	private readonly ClipboardCoordinator _clipboard;
	private readonly ShelfCoordinator _shelf;
	private readonly CalendarSubscriptionService _calendarSubscriptionService;
	private readonly WidgetWindowManager _widgetWindows;
	private readonly SettingsWindowService _settingsWindow;
	private readonly LiquidMorphService _liquidMorph;
	private readonly WeatherService _weatherService;
	private readonly ConnectivityMonitor _connectivityMonitor;
	private readonly WebsiteWidgetService _websiteWidgetService;
	private readonly CurrencyRateService _currencyRateService;
	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly GlobalHotkeyService _globalHotkeyService;
	private readonly UpdateCoordinator _updates;
	private readonly RemindersCoordinator _reminders;
	private readonly DemoCoordinator _demo;
	private readonly DisplayCoordinator _display;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly TaskbarPreviewCoordinator _taskbarPreviews;
	private readonly TaskViewCoordinator _taskView;
	private readonly BackgroundServicesCoordinator _backgroundServices;
	// Built after this coordinator; preferences are applied once the runtime starts.
	private FrameLoopCoordinator _frameLoop = null!;
	private LifecycleCoordinator _lifecycle = null!;

	internal SettingsPreferencesCoordinator(
		SettingsCoordinator settings,
		IReadOnlyList<IslandWindow> islandWindows,
		IslandMetrics islandMetrics,
		CardRecorderCoordinator cardRecorder,
		CaptureCoordinator capture,
		MediaCoordinator media,
		PrivacyConsentMonitor privacyConsentMonitor,
		AudioCoordinator audio,
		DesktopWidgetCoordinator desktopWidgets,
		PhoneShareCoordinator phoneShare,
		WidgetCoordinator widgets,
		CameraCaptureService cameraCaptureService,
		PowerCoordinator power,
		FocusTimerCoordinator focus,
		ClipboardCoordinator clipboard,
		ShelfCoordinator shelf,
		CalendarSubscriptionService calendarSubscriptionService,
		WidgetWindowManager widgetWindows,
		SettingsWindowService settingsWindow,
		LiquidMorphService liquidMorph,
		WeatherService weatherService,
		ConnectivityMonitor connectivityMonitor,
		WebsiteWidgetService websiteWidgetService,
		CurrencyRateService currencyRateService,
		ProxyCoordinator proxyCoordinator,
		GlobalHotkeyService globalHotkeyService,
		UpdateCoordinator updates,
		RemindersCoordinator reminders,
		DemoCoordinator demo,
		DisplayCoordinator display,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarPreviewCoordinator taskbarPreviews,
		TaskViewCoordinator taskView,
		BackgroundServicesCoordinator backgroundServices)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_islandMetrics = islandMetrics;
		_cardRecorder = cardRecorder;
		_capture = capture;
		_media = media;
		_privacyConsentMonitor = privacyConsentMonitor;
		_audio = audio;
		_desktopWidgets = desktopWidgets;
		_phoneShare = phoneShare;
		_widgets = widgets;
		_cameraCaptureService = cameraCaptureService;
		_power = power;
		_focus = focus;
		_clipboard = clipboard;
		_shelf = shelf;
		_calendarSubscriptionService = calendarSubscriptionService;
		_widgetWindows = widgetWindows;
		_settingsWindow = settingsWindow;
		_liquidMorph = liquidMorph;
		_weatherService = weatherService;
		_connectivityMonitor = connectivityMonitor;
		_websiteWidgetService = websiteWidgetService;
		_currencyRateService = currencyRateService;
		_proxyCoordinator = proxyCoordinator;
		_globalHotkeyService = globalHotkeyService;
		_updates = updates;
		_reminders = reminders;
		_demo = demo;
		_display = display;
		_taskbarLayout = taskbarLayout;
		_taskbarPreviews = taskbarPreviews;
		_taskView = taskView;
		_backgroundServices = backgroundServices;
	}

	internal void AttachCollaborators(FrameLoopCoordinator frameLoop, LifecycleCoordinator lifecycle)
	{
		_frameLoop = frameLoop;
		_lifecycle = lifecycle;
	}

	internal void CheckAppearanceSchedule()
	{
		var settings = _settings.Current;
		var next = settings.ScheduleAppearance ? settings.AppearanceAt(DateTime.Now.Hour) : null;
		// Leave manual edits alone until the next day/night boundary, including after sleep.
		if (ReferenceEquals(_lastScheduledLook, next)) return;
		_lastScheduledLook = next;
		if (next is null) return;
		var updated = next.Apply(settings);
		if (updated == settings) return;
		if (updated.Surface != settings.Surface) SurfaceSafetyGuard.RecordFailure(updated.Surface);
		ReplaceSettings(updated);
		_settingsWindow.RefreshScheduledAppearance();
	}

	internal bool UpdateScene()
	{
		var settings = _settings.Current;
		if (settings.SceneMode == "off" && settings.ActiveScene == "off") return false;
		bool slideshow = false, game = false;
		if (settings.SceneMode == "auto")
		{
			foreach (var window in _islandWindows)
			{
				var watcher = window.ForegroundWatcher;
				// A slide show can stay visible on the projector while the presenter works on the laptop.
				slideshow |= AppSettings.IsSlideShow(watcher.ForegroundProcessName, watcher.ForegroundIsFullscreen)
					|| AppSettings.IsSlideShow(watcher.TopWindowProcessName, watcher.CurrentOcclusion == Occlusion.Fullscreen);
				game |= watcher.ForegroundIsGame;
			}
		}
		string scene = AppSettings.ResolveScene(settings.SceneMode, slideshow, game, _audio.IsCallSessionActive, _focus.IsRunning());
		if (settings.ActiveScene == scene) return false;
		_settings.Store.Set(settings with { ActiveScene = scene });
		if (settings.DesktopWidgets.Count != 0 && (settings.ActiveScene == "presentation" || scene == "presentation"))
			_desktopWidgets.Restore();
		_frameLoop.Redraw.Request();
		return true;
	}

	internal void ApplyPendingSettings(bool shuttingDown = false)
	{
		if (!_settings.Store.ApplyPending(out AppSettings previous, out AppSettings updated)) return;
		if (shuttingDown) return;
		ApplySettings(updated, previous);
		_settingsWindow.PushSettings(updated);
	}

	internal void ReplaceSettings(AppSettings settings)
	{
		AppSettings previous = _settings.Current;
		_settings.Store.Replace(settings);
		ApplySettings(settings, previous);
		_settingsWindow.PushSettings(settings);
	}

	internal void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		_cardRecorder.ResetInstantReplayPromptOnThemeChange(settings, previous);
		var theme = ApplyThemeAndFonts(settings, previous);
		ApplyMediaAndWidgetPreferences(settings, previous, theme);
		foreach (var window in _islandWindows)
		{
			window.EnsurePetSession(IdleFaceCatalog.ParsePetKind(settings.IdlePet));
			ApplyRendererPreferences(window.Renderer, settings, theme);
			window.SetAcrylicEnabled(theme.Acrylic);
			window.HoverDelay = HoverDelays.FromMilliseconds(settings.HoverDelayMs);
			_lifecycle.ApplyAccessibilitySettings(window);
			ApplyPanelGeometry(window.PanelController, settings);
			window.PanelController.SetIdleWidth(IdleFaceCatalog.GetMinWidth(IdleFaceCatalog.ParseFaceKind(settings.IdleShows), IslandMetrics.Default.IdleWidth));
			window.PanelController.SetOverlayWidth(DisplayCoordinator.ComputeOverlayStripWidth(settings, window));
			ApplyPanelAvailability(window.PanelController, settings, _demo.Mode == "agents", _demo.Mode == "proxy");
		}
		ApplyWindowLayoutChanges(settings, previous);
		ApplyServicePreferences(settings, previous);
		_updates.ApplySettings(settings, previous);
		_backgroundServices.ApplyIntegrationSettings(settings, previous);
		_reminders.ApplyLayout();
		ApplyHotkeySettings(settings, previous);
		_taskView.ApplySettings(settings, previous);
		_frameLoop.Redraw.Request();
	}

	internal void RefreshLanguageFonts(AppSettings settings)
	{
		foreach (IslandWindow window in _islandWindows)
		{
			window.Renderer.ReloadFonts();
			window.NeedsRedraw = true;
		}
		foreach (TaskbarOverlayController bar in _taskbarLayout.GetTaskbarOverlays())
		{
			bar.TaskbarRenderer.RefreshLanguageFonts();
			bar.NeedsRedraw = true;
		}
		_taskbarPreviews.Controller?.CardRenderer.RefreshLanguageFont();
		_media.LyricsDrawer?.RequestRender();
		_phoneShare.RequestRender();
	}

	internal void ApplyThemeToSurfaces(AppSettings settings)
	{
		ThemePalette palette = ResolveTheme(settings);
		foreach (TaskbarOverlayController item in _taskbarLayout.GetTaskbarOverlays())
		{
			item.TaskbarRenderer.Theme = palette;
			item.NeedsRedraw = true;
		}
		_liquidMorph.FillColor = palette.Pill.WithAlpha((byte)(palette.Glass ? 217 : byte.MaxValue));
		_phoneShare.ApplyTheme(palette, ComputeRevealWidth(settings, 0.6f));
		foreach (IslandWindow window in _islandWindows)
		{
			window.Renderer.Theme = palette;
			window.SetAcrylicEnabled(palette.Acrylic);
			window.NeedsRedraw = true;
		}
		_desktopWidgets.InvalidateRenderCache();
		_frameLoop.Redraw.Request();
	}

	internal void ApplyPhoneDrawerTheme(PhoneDrawerWidget drawer, AppSettings settings)
	{
		drawer.ApplyTheme(ResolveTheme(settings), ComputeRevealWidth(settings, 0.6f));
	}

	private ThemePalette ApplyThemeAndFonts(AppSettings settings, AppSettings? previous)
	{
		if (previous is not null && settings.Language != previous.Language)
		{
			GlimbarLocalization.SetLanguage(settings.Language);
			RefreshLanguageFonts(settings);
		}
		ThemePalette theme = ResolveTheme(settings);
		foreach (TaskbarOverlayController bar in _taskbarLayout.GetTaskbarOverlays())
		{
			bar.TaskbarRenderer.Theme = theme;
			bar.NeedsRedraw = true;
		}
		_liquidMorph.FillColor = theme.Pill.WithAlpha((byte)(theme.Glass ? 217 : byte.MaxValue));
		DisplayColorFilter.SetGlassBlurPercent(settings.GlassBlur);
		if (_taskbarPreviews.Controller is { } preview)
		{
			preview.CardRenderer.Theme = theme;
			preview.RequestRedraw();
		}
		if (previous is not null && settings.GlassBlur != previous.GlassBlur)
		{
			foreach (IslandWindow window in _islandWindows)
			{
				window.NeedsRedraw = true;
			}
		}
		return theme;
	}

	private ThemePalette ResolveTheme(AppSettings settings) =>
		ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(settings), settings.Accent, settings.AccentCustom);

	private float ComputeRevealWidth(AppSettings settings, float scale)
	{
		return _islandMetrics.ExpandedRadius * scale * RevealGeometry.NormalizePercent(settings.CornerRoundness);
	}

	private void ApplyMediaAndWidgetPreferences(AppSettings settings, AppSettings? previous, ThemePalette theme)
	{
		_capture.ApplyRecorderSettings(settings);
		if (previous is null || settings.MediaSourceMode != previous.MediaSourceMode || settings.MediaSourceApps != previous.MediaSourceApps)
			_media.Session.SetSourceFilter(settings.MediaSourceMode, settings.MediaSourceApps);
		if (previous is null || settings.PrivacyIgnoredApps != previous.PrivacyIgnoredApps)
		{
			_privacyConsentMonitor.SetIgnoredApps(settings.PrivacyIgnoredApps);
			_audio.ApplyIgnoredApps(settings.PrivacyIgnoredApps);
		}
		TimeFormatSetting.TimeFormatMode = TimeFormatSetting.ParseMode(settings.TimeFormat);
		WeatherStyleSetting.Style = WeatherStyleSetting.ParseStyle(settings.WeatherLook);
		// The window thread needs the face before it creates the initial placeholder and menu.
		_widgetWindows.ClockStyle = WidgetTypeRules.NormalizeClockStyle(settings.ClockStyle);
		_lifecycle.ApplyBackgroundSettings(settings, previous);
		_desktopWidgets.InvalidateRenderCache();
		if (previous is not null && (settings.Todos != previous.Todos || settings.DesktopWidgets != previous.DesktopWidgets || settings.Reminders != previous.Reminders))
		{
			_settingsWindow.RefreshSettingsSnapshot(snapshot => snapshot with
			{
				Todos = settings.Todos,
				DesktopWidgets = settings.DesktopWidgets,
				Reminders = settings.Reminders
			});
		}
		_phoneShare.ApplyTheme(theme, ComputeRevealWidth(settings, 0.6f));
	}

	internal static void ApplyRendererPreferences(IslandRenderer renderer, AppSettings settings, ThemePalette theme)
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

	internal static void ApplyPanelGeometry(CardPanelController controller, AppSettings settings)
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
		controller.SetActivityManagerEnabled(settings.ActivityManagerEnabled);
	}

	private void ApplyWindowLayoutChanges(AppSettings settings, AppSettings? previous)
	{
		if (!settings.CameraEnabled)
		{
			_cameraCaptureService.StopCapture();
		}
		_power.ApplySettings(settings, previous);
		_audio.ApplySettings(settings, previous);
		if (previous == null) return;
		if (RequiresLayoutRebuild(settings, previous))
		{
			_display.RebuildIslandLayout(false);
			return;
		}

		bool widthChanged = IslandWindow.MeasureOverlayWidth(settings) != IslandWindow.MeasureOverlayWidth(previous);
		bool menuChanged = settings.CustomTaskbar && (settings.MacMenuBar != previous.MacMenuBar ||
			settings.MacMenuBar && (settings.Shape != previous.Shape || settings.TaskbarScale != previous.TaskbarScale ||
				!ReferenceEquals(settings.TaskbarMonitorLayouts, previous.TaskbarMonitorLayouts)));
		if (!widthChanged && !menuChanged && settings.GamerOverlay == previous.GamerOverlay) return;
		foreach (var window in _islandWindows)
		{
			if (widthChanged || menuChanged && window.AtMenuBar)
			{
				window.Reposition(window.Monitor,
					settings.ForMonitor(Win32NativeApi.GetMonitorDeviceName(window.Monitor)));
			}
			window.PanelController.SetOverlayWidth(DisplayCoordinator.ComputeOverlayStripWidth(settings, window));
		}
	}

	internal static bool RequiresLayoutRebuild(AppSettings settings, AppSettings previous) =>
		settings.Position != previous.Position || settings.EdgeMargin != previous.EdgeMargin ||
		settings.TopGap != previous.TopGap || settings.AllMonitors != previous.AllMonitors ||
		settings.Monitor != previous.Monitor || settings.SidePosition != previous.SidePosition ||
		settings.HorizontalPosition != previous.HorizontalPosition ||
		!ReferenceEquals(settings.MonitorPlacements, previous.MonitorPlacements) ||
		settings.Size != previous.Size || settings.OpenSize != previous.OpenSize ||
		settings.TaskbarPosition != previous.TaskbarPosition || settings.CustomTaskbar != previous.CustomTaskbar;

	private void ApplyServicePreferences(AppSettings settings, AppSettings? previous)
	{
		_focus.ApplySettings(settings);
		_clipboard.ApplySettings(settings);
		if (settings.PhoneShareCopiedText != previous?.PhoneShareCopiedText || settings.PhoneShare != previous?.PhoneShare)
			_phoneShare.RefreshClipboard();
		_shelf.ApplySettings(settings);
		_calendarSubscriptionService.SetSubscriptionSource(settings.CalendarIcsUrl);
		_widgetWindows.DayClockColor = DatePartFormatter.NormalizeColor(settings.DayClockColor);
		_widgetWindows.DayClockStyle = DatePartFormatter.NormalizeStyle(settings.DayClockStyle);
		_widgetWindows.WidgetsLocked = settings.LockDesktopWidgets;
		_widgetWindows.SnapDesktopWidgets = settings.SnapDesktopWidgets;
		_weatherService.SetAirQualityEnabled(_widgets.IsWidgetEnabled(settings, WidgetTiles.Air));
		_connectivityMonitor.Host = settings.PingHost;
		if (settings.SitesWatch != previous?.SitesWatch)
			_websiteWidgetService.SetSites(TextLinkParser.FindLinks(settings.SitesWatch));
		if (settings.CurrencyWatch != previous?.CurrencyWatch)
			_currencyRateService.Configure(settings.CurrencyWatch);
		bool weatherEnabled = _widgets.HasWeatherOrIdleFace(settings);
		string location = weatherEnabled ? settings.WeatherLocation : "";
		if (weatherEnabled && string.IsNullOrWhiteSpace(location))
			_weatherService.ConfigureAutomatic(settings.WeatherFahrenheit);
		else
			_weatherService.Configure(location, settings.WeatherLatitude, settings.WeatherLongitude, settings.WeatherFahrenheit);
		_media.Lyrics.SetEnabled(settings.ShowLyrics);
		bool proxyEnabled = _demo.Mode != "proxy" &&
			(settings.ProxyPanel || _widgets.IsWidgetEnabled(settings, WidgetTiles.Proxy));
		bool proxyWasEnabled = previous is not null && _demo.Mode != "proxy" &&
			(previous.ProxyPanel || _widgets.IsWidgetEnabled(previous, WidgetTiles.Proxy));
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
		return settings.LaunchpadEnabled ? settings.Hotkeys : settings.Hotkeys.Select(static key =>
			key.Action == IslandActionCatalog.Launchpad ? key with { Gesture = string.Empty } : key);
	}

	private void ApplyHotkeySettings(AppSettings settings, AppSettings? previous)
	{
		if (previous is null || settings.LaunchpadEnabled != previous.LaunchpadEnabled
			|| !settings.Hotkeys.SequenceEqual(previous.Hotkeys))
		{
			var results = _globalHotkeyService.RegisterHotkeys(ActiveHotkeys(settings));
			_settingsWindow.RefreshHotkeyRegistrationResults(results);
		}
	}
}
