using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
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
	private readonly Action _invalidateIsland;
	private readonly Action<string, string, Action?, float, NoticeGlyph> _showNotification;
	private readonly SettingsWindowService _settingsWindow;
	private readonly MessageDialogService _dialogs;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
	private readonly Func<WidgetTiles, Task<TilePicture?>> _widgetPreview;
	private readonly Action _clearDesktopWidgets;
	private readonly Action _arrangeDesktopWidgets;
	private readonly Action<string> _runCaptureAction;
	private readonly Action _requestUpdateRestart;
	private readonly Action _clearClipboardHistory;
	private readonly Action _startTour;
	private readonly Func<IReadOnlyDictionary<string, HotkeyRegistrationResult>> _hotkeyRegistrations;
	private readonly Func<IReadOnlyList<string>> _mediaApps;
	private readonly Func<bool> _isVolumeFlyoutHidden;
	private readonly Func<AppSettings, Reminder, AppSettings> _addReminder;
	private readonly Action<AppSettings, Action<Reminder>, string, Action?> _showReminderEditor;
	private CardPanel _lastCardPanel;

	internal SettingsCoordinator(
		AppSettings initialSettings,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> postToMainThread,
		Action invalidateIsland,
		Action<string, string, Action?, float, NoticeGlyph> showNotification,
		SettingsWindowService settingsWindow,
		MessageDialogService dialogs,
		PrivacyConsentMonitor privacyConsentMonitor,
		Func<WidgetTiles, Task<TilePicture?>> widgetPreview,
		Action clearDesktopWidgets,
		Action arrangeDesktopWidgets,
		Action<string> runCaptureAction,
		Action requestUpdateRestart,
		Action clearClipboardHistory,
		Action startTour,
		Func<IReadOnlyDictionary<string, HotkeyRegistrationResult>> hotkeyRegistrations,
		Func<IReadOnlyList<string>> mediaApps,
		Func<bool> isVolumeFlyoutHidden,
		Func<AppSettings, Reminder, AppSettings> addReminder,
		Action<AppSettings, Action<Reminder>, string, Action?> showReminderEditor)
	{
		_islandWindows = islandWindows;
		_postToMainThread = postToMainThread;
		_invalidateIsland = invalidateIsland;
		_showNotification = showNotification;
		_settingsWindow = settingsWindow;
		_dialogs = dialogs;
		_privacyConsentMonitor = privacyConsentMonitor;
		_widgetPreview = widgetPreview;
		_clearDesktopWidgets = clearDesktopWidgets;
		_arrangeDesktopWidgets = arrangeDesktopWidgets;
		_runCaptureAction = runCaptureAction;
		_requestUpdateRestart = requestUpdateRestart;
		_clearClipboardHistory = clearClipboardHistory;
		_startTour = startTour;
		_hotkeyRegistrations = hotkeyRegistrations;
		_mediaApps = mediaApps;
		_isVolumeFlyoutHidden = isVolumeFlyoutHidden;
		_addReminder = addReminder;
		_showReminderEditor = showReminderEditor;
		_settingsStore = new RuntimeSettingsStore(initialSettings, OnSettingsSaveFailed);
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
		widgetPreview: _widgetPreview,
		clearDesktopWidgets: _clearDesktopWidgets,
		mediaApps: _mediaApps,
		privacyApps: GetPrivacyApps,
		isVolumeFlyoutHidden: _isVolumeFlyoutHidden)
	{
		ArrangeDesktopWidgets = _arrangeDesktopWidgets,
		RunCaptureAction = _runCaptureAction,
		RequestUpdateRestart = _requestUpdateRestart,
		ClearClipboardHistory = _clearClipboardHistory,
		StartTour = _startTour,
		HotkeyRegistrations = _hotkeyRegistrations,
		AddReminder = _addReminder,
		ShowReminderEditor = _showReminderEditor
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
		_invalidateIsland();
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

	private void OnSettingsSaveFailed() => _postToMainThread(() => _showNotification(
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
