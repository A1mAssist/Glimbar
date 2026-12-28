using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Clipboard;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Widgets;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Integrations;
using Glimbar.Core.Notifications;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Settings;

internal sealed class SettingsCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Action<Action> _postToMainThread;
	private readonly SettingsWindowService _settingsWindow;
	private readonly MessageDialogService _dialogs;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
  private readonly GlobalHotkeyService _globalHotkeyService;
  // These collaborators are built later in composition and only read settings lazily, so they attach after construction.
  private DisplayCoordinator _display = null!;
  private CaptureCoordinator _capture = null!;
  private LifecycleCoordinator _lifecycle = null!;
  private NotificationCoordinator _notifications = null!;
  private WidgetCoordinator _widgets = null!;
  private DesktopWidgetCoordinator _desktopWidgets = null!;
  private ClipboardCoordinator _clipboard = null!;
  private OnboardingCoordinator _onboarding = null!;
  private MediaCoordinator _media = null!;
  private AudioCoordinator _audio = null!;
  private RemindersCoordinator _reminders = null!;
  private Action _toggleLaunchpad = null!;
	private Func<bool> _saveFrameTimings = null!;
	private CpuTemperatureMonitor _cpuTemperature = null!;
	private CardPanel _lastCardPanel;

	internal SettingsCoordinator(
		AppSettings initialSettings,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> postToMainThread,
		SettingsWindowService settingsWindow,
		MessageDialogService dialogs,
		PrivacyConsentMonitor privacyConsentMonitor,
    GlobalHotkeyService globalHotkeyService)
	{
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
		_settingsWindow = settingsWindow;
		_dialogs = dialogs;
		_privacyConsentMonitor = privacyConsentMonitor;
    _globalHotkeyService = globalHotkeyService;
		_settingsStore = new RuntimeSettingsStore(initialSettings, OnSettingsSaveFailed);
	}

	internal void AttachRuntime(DisplayCoordinator display, CaptureCoordinator capture, LifecycleCoordinator lifecycle,
		Func<bool> saveFrameTimings, CpuTemperatureMonitor cpuTemperature)
	{
		_display = display;
		_capture = capture;
		_lifecycle = lifecycle;
		_saveFrameTimings = saveFrameTimings;
		_cpuTemperature = cpuTemperature;
	}

  internal void AttachCollaborators(
    NotificationCoordinator notifications,
    WidgetCoordinator widgets,
    DesktopWidgetCoordinator desktopWidgets,
    ClipboardCoordinator clipboard,
    OnboardingCoordinator onboarding,
    MediaCoordinator media,
    AudioCoordinator audio,
    RemindersCoordinator reminders,
    Action toggleLaunchpad)
  {
    _notifications = notifications;
    _widgets = widgets;
    _desktopWidgets = desktopWidgets;
    _clipboard = clipboard;
    _onboarding = onboarding;
    _media = media;
    _audio = audio;
    _reminders = reminders;
    _toggleLaunchpad = toggleLaunchpad;
  }

	internal AppSettings Current => _settingsStore.Current;

	internal RuntimeSettingsStore Store => _settingsStore;

	internal SettingsContext CreateSettingsContext() => new(
		isPackaged: WindowsPackageIdentity.IsPackaged,
		isStartupEnabled: StartupRegistration.GetCachedEnabledState,
		setStartup: StartupRegistration.SetEnabled,
		monitorCount: Win32NativeApi.EnumerateMonitors().Count,
		hasFpsPermission: FpsCounterPermission.IsPerformanceLoggingUser,
		isFpsGroupMember: FpsCounterPermission.TryGetPermission,
		grantFpsPermission: FpsCounterPermission.GrantPermission,
		widgetPreview: _widgets.RenderWidgetTileAsync,
		clearDesktopWidgets: () => _postToMainThread(_desktopWidgets.ClearDesktopWidgets),
		mediaApps: () => _media.Session.GetSeenAppIds(),
		privacyApps: GetPrivacyApps,
		isVolumeFlyoutHidden: () => _audio.HasVolumeFlyout)
	{
		WindowsNotificationAccess = () => _notifications is null ? SystemNotificationAccessStatus.Unspecified : _notifications.RefreshWindowsNotificationAccess(),
		RequestWindowsNotificationAccess = () => _notifications is null ? Task.FromResult(SystemNotificationAccessStatus.Unavailable) : _notifications.RequestWindowsNotificationAccessAsync(),
		WindowsNotificationApps = () => _notifications is null ? Array.Empty<SystemNotificationApp>() : _notifications.GetWindowsNotificationApps(),
		ArrangeDesktopWidgets = () => _postToMainThread(() => _desktopWidgets.Arrange(null)),
		RunCaptureAction = action => _postToMainThread(() =>
		{
			if (action == IslandActionCatalog.Screenshot) _capture.BeginCapture(_islandWindows[0], CaptureKind.Screenshot);
			else if (action == IslandActionCatalog.ScreenRecord) _capture.BeginCapture(_islandWindows[0], CaptureKind.Recording);
		}),
		RequestUpdateRestart = () => _lifecycle.RequestShutdown("installing an update"),
		CommitImport = _settingsStore.TryCommitImport,
		SaveFrameTimings = _saveFrameTimings,
		CpuTemperature = _cpuTemperature,
		ClearClipboardHistory = () => _postToMainThread(() => _clipboard.ClearAll()),
		StartTour = () => _postToMainThread(_onboarding.StartTour),
		OpenLaunchpad = () => _postToMainThread(_toggleLaunchpad),
		HotkeyRegistrations = () => _globalHotkeyService.RegistrationResults,
		AddReminder = (settings, reminder) => _reminders.AddToSettings(settings, reminder),
		ShowReminderEditor = (settings, onSave, initialText, onClosed) => _reminders.ShowReminderEditor(settings, onSave, initialText, onClosed)
	};

	private IReadOnlyList<string> GetPrivacyApps()
	{
		var active = _privacyConsentMonitor.AllSensorUses.Select(sensor => sensor.Id);
		return SensorActivityReader.DistinctProcesses(active.Concat(PrivacyConsentMonitor.GetRecentSensorApps()));
	}

	internal void OpenSettingsSection(string section, string item)
	{
		_settingsWindow.PendingSettingsTarget = (section, item);
		OpenSettingsWindow();
	}

	internal void OpenSettingsWindow()
	{
		_settingsWindow.ShowSettingsWindow(Current, CreateSettingsContext(), QueueSettingsEdit);
	}

	internal void QueueSettingsEdit(Func<AppSettings, AppSettings> edit)
	{
		_settingsStore.QueueEdit(edit);
		_display.InvalidateIsland();
	}

	internal static AppSettings? DrainSettingsEdits(AppSettings current, ConcurrentQueue<Func<AppSettings, AppSettings>> edits)
	{
		return RuntimeSettingsStore.DrainEdits(current, edits);
	}

	internal void TrackActiveCardPanel(CardPanel panel) => _lastCardPanel = panel;

	internal void PersistActiveCardPanel()
	{
		foreach (var window in _islandWindows)
		{
			var selected = window.PanelController.LastPanel;
			if (selected == _lastCardPanel) continue;

			_lastCardPanel = selected;
			_settingsStore.Replace(Current with { LastPanel = selected.ToString() });
			foreach (var other in _islandWindows)
				other.PanelController.LastPanel = selected;
			break;
		}
	}

	internal void QueueSettingsSave() => _settingsStore.Save();

	private void OnSettingsSaveFailed() => _postToMainThread(() => _notifications.Show(
		GlimbarLocalization.Translate("Settings not saved"),
		GlimbarLocalization.Translate("We'll try again automatically. Click to retry now."),
		_settingsStore.RetrySave, 6f, NoticeGlyph.Warning));

	internal void WarnUnsafeSurface()
	{
		if (SurfaceSafetyGuard.ConsumeLastFailure() != null)
		{
			_dialogs.ShowInformationDialog(Current, "Back to Black", "Glimbar closed while using a see-through surface, so it's back to Black. You can try it again in Settings > Appearance.");
		}
	}

	internal void WarnUnsafeWallpaper()
	{
		if (WallpaperSafetyGuard.DisabledAfterCrash)
		{
			_dialogs.ShowInformationDialog(Current, GlimbarLocalization.Translate("Live wallpaper turned off"),
				GlimbarLocalization.Translate("Glimbar closed while starting the wallpaper. If you use the NVIDIA overlay, disable Game Filters and Photo Mode in the NVIDIA app. Try again in Settings > Desktop visuals."));
		}
	}

	internal void OpenSettingsFromExternalLaunch() => _postToMainThread(OpenSettingsWindow);
}
