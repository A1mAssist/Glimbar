using System;
using System.Collections.Generic;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Background;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Activity;

internal sealed class LiveActivityCoordinator
{
	private const double BackgroundMaintenanceSeconds = 0.25;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly AudioCoordinator _audio;
	private readonly AgentsCoordinator _agents;
	private readonly BackgroundServicesCoordinator _backgroundServices;
	private readonly NotificationCoordinator _notifications;
	private readonly HudCoordinator _hud;
	private readonly ShelfCoordinator _shelf;
	private readonly CaptureCoordinator _capture;
	private readonly PrivacyConsentMonitor _privacyConsentMonitor;
	private readonly Action<Action> _postToMainThread;
	private readonly DisplayCoordinator _display;
	private readonly float _notificationSeconds;
	private readonly float _hudSeconds;
	private readonly DownloadFolderWatcher _downloadFolderWatcher = new DownloadFolderWatcher();
	private readonly CameraCaptureService _cameraCaptureService = new CameraCaptureService();
	private readonly MaintenanceCadence _maintenance = new(BackgroundMaintenanceSeconds);
	private bool? _privacyCallActive;
	private bool? _previousMicMuted;
	private bool _mutedMicNoticeShown;

	internal LiveActivityCoordinator(
		RuntimeSettingsStore settingsStore,
		IReadOnlyList<IslandWindow> islandWindows,
		AudioCoordinator audio,
		AgentsCoordinator agents,
		BackgroundServicesCoordinator backgroundServices,
		NotificationCoordinator notifications,
		HudCoordinator hud,
		ShelfCoordinator shelf,
		CaptureCoordinator capture,
		PrivacyConsentMonitor privacyConsentMonitor,
		Action<Action> postToMainThread,
		DisplayCoordinator display,
		float notificationSeconds,
		float hudSeconds)
	{
		_settingsStore = settingsStore;
		_islandWindows = islandWindows;
		_audio = audio;
		_agents = agents;
		_backgroundServices = backgroundServices;
		_notifications = notifications;
		_hud = hud;
		_shelf = shelf;
		_capture = capture;
		_privacyConsentMonitor = privacyConsentMonitor;
		_postToMainThread = postToMainThread;
		_display = display;
		_notificationSeconds = notificationSeconds;
		_hudSeconds = hudSeconds;
	}

	internal DownloadFolderWatcher Downloads => _downloadFolderWatcher;

	internal CameraCaptureService Camera => _cameraCaptureService;

	internal IReadOnlyList<DownloadProgress> ActiveDownloads => _downloadFolderWatcher.ActiveDownloads;

	internal CameraFrame? CameraFrame => _cameraCaptureService.CameraFrame;

	internal CameraState CameraState => _cameraCaptureService.State;

	internal bool HasActiveDownloads() => _downloadFolderWatcher.HasActiveDownloads();

	internal bool NeedsDownloadPolling() => _downloadFolderWatcher.NeedsPolling();

	internal void Tick(double nowSeconds, bool invalidated = false)
	{
		WarnMicrophoneInUse();
		_backgroundServices.TickSystemServices(nowSeconds, invalidated);
		bool maintenanceDue = _maintenance.Consume(nowSeconds, invalidated);
		if (maintenanceDue)
		{
			if (_privacyCallActive is bool previous && previous != _audio.IsCallSessionActive)
				ApplyPrivacySettings(_settingsStore.Current);
			_downloadFolderWatcher.PollDownloads();
			_backgroundServices.PollExports();
			_backgroundServices.UpdateCurrentEventText(nowSeconds);
			_agents.Tick(nowSeconds);
		}
		bool callActive = _settingsStore.Current.ShowCallActivity && _audio.IsCallSessionActive;
		bool recordingActive = DemoEnvironment.Recording || _capture.IsRecordingActivityVisible;
		bool agentActive = _agents.HasNonIdleAgentSession();
		bool exportActive = _backgroundServices.HasActiveExports();
		bool downloadActive = _settingsStore.Current.ShowDownloadActivity && _downloadFolderWatcher.HasActiveDownloads();
		bool prioritizeCall = _settingsStore.Current.ScenePrioritizeCall;
		for (int i = 0; i < _islandWindows.Count; i++)
		{
			var islandWindow = _islandWindows[i];
			if (agentActive && maintenanceDue && !islandWindow.PanelController.IsSidePlacement &&
				islandWindow.PanelController.SetCompactAgentWidth(_agents.MeasurePillWidth(islandWindow.Renderer), nowSeconds))
				islandWindow.NeedsRedraw = true;
			if (islandWindow.PanelController.SetLiveActivities(callActive, recordingActive, agentActive, exportActive, downloadActive, prioritizeCall))
				islandWindow.NeedsRedraw = true;
		}
		bool showCallPreview = false;
		bool callPanelStillActive = false;
		if (_settingsStore.Current.CameraEnabled && _audio.CallPreview)
		{
			foreach (IslandWindow window in _islandWindows)
			{
				if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded
					&& window.PanelController.CurrentPanel == CardPanel.Call)
				{
					showCallPreview = true;
					break;
				}
			}
		}
		if (_audio.CallPreview)
		{
			foreach (IslandWindow window in _islandWindows)
			{
				if (window.PanelController.CurrentPanel == CardPanel.Call
					&& (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsAnimating))
				{
					callPanelStillActive = true;
					break;
				}
			}
			if (!callPanelStillActive)
				_audio.SetCallPreview(false);
		}
		_shelf.RefreshSelectionVisibility();
		if (showCallPreview)
		{
			_cameraCaptureService.StartCapture();
		}
		else
		{
			_cameraCaptureService.StopCapture();
		}
	}

	internal void ApplyMonitoringSettings(AppSettings settings, AppSettings? previous)
	{
		if (settings.ShowPrivacyIndicator != previous?.ShowPrivacyIndicator || settings.ShowCallActivity != previous?.ShowCallActivity ||
			settings.CameraEnabled != previous?.CameraEnabled)
			ApplyPrivacySettings(settings);
		if (settings.ShowDownloadActivity != previous?.ShowDownloadActivity)
			_downloadFolderWatcher.SetEnabled(settings.ShowDownloadActivity);
		if (settings.LauncherPanel != previous?.LauncherPanel)
			_capture.SetLibraryEnabled(settings.LauncherPanel);
	}

	// The first call comes after the initial render pass. Calls can need camera and screen status independently.
	private void ApplyPrivacySettings(AppSettings settings)
	{
		bool inCall = _audio.IsCallSessionActive;
		_privacyCallActive = inCall;
		_privacyConsentMonitor.SetEnabled(NeedsPrivacyMonitoring(settings, inCall));
	}

	internal static bool NeedsPrivacyMonitoring(AppSettings settings, bool inCall) =>
		settings.ShowPrivacyIndicator || (inCall && (settings.CameraEnabled || settings.ShowCallActivity));

	internal void HandleMicMuteChanged()
	{
		MicSnapshot micSnapshot = _audio.MicSnapshot;
		_privacyConsentMonitor.UpdateMicrophoneActivity(micSnapshot.InUse, _audio.GetMicrophoneAppIds());
		bool? previousMicMuted = _previousMicMuted;
		if (!previousMicMuted.HasValue)
		{
			_previousMicMuted = micSnapshot.Muted;
		}
		else if (micSnapshot.Muted != _previousMicMuted)
		{
			_previousMicMuted = micSnapshot.Muted;
			AppLogger.Log("Microphone is now " + (micSnapshot.Muted ? "muted" : "live"));
			if (_settingsStore.Current.ShowMicHud)
			{
				_hud.Show(micSnapshot.Muted ? HudKind.MicMuted : HudKind.MicLive, _hudSeconds, "");
			}
		}
		_display.InvalidateIsland();
	}

	internal void ShowDownloadDoneHud(string name)
	{
		if (_settingsStore.Current.ShowDownloadActivity)
		{
			_hud.Show(HudKind.DownloadDone, _hudSeconds + 1f, name);
		}
	}

	private void WarnMicrophoneInUse()
	{
		MicSnapshot micSnapshot = _audio.MicSnapshot;
		if (!micSnapshot.ByApp || !micSnapshot.Muted)
		{
			_mutedMicNoticeShown = false;
		}
		else
		{
			if (_mutedMicNoticeShown)
			{
				return;
			}
			_mutedMicNoticeShown = true;
			string text = ((micSnapshot.App.Length > 0) ? micSnapshot.App : GlimbarLocalization.Translate("An app"));
			AppLogger.Log("Muted-mic notice: " + ((micSnapshot.App.Length > 0) ? micSnapshot.App : "an app") + " is listening to a muted mic");
			_notifications.Show(GlimbarLocalization.Translate("Your mic is muted"), GlimbarLocalization.TranslateFormat("{0} is listening but hears nothing. Click to unmute.", text), () =>
			{
				_postToMainThread(() =>
				{
					if (_audio.MicSnapshot.Muted)
					{
						_audio.RequestMuteToggle("from the muted-mic notice");
					}
				});
			}, _notificationSeconds + 4f, NoticeGlyph.Warning);
		}
	}
}
