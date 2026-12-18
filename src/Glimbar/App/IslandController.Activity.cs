using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Clipboard;
using Glimbar.App.Features.Demo;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TickLiveActivity(double nowSeconds)
	{
		_downloadFolderWatcher.PollDownloads();
		_exportFolderWatcher.PollExports();
		_activeDurationTracker.Observe(_audioSessionMonitor.MicSnapshot.ByApp || DemoEnvironment.CallState.Length > 0, nowSeconds);
		WarnMicrophoneInUse();
		UpdateCurrentEventText(nowSeconds);
		TickSystemServices(nowSeconds);
		_agents.Tick(nowSeconds);
		bool callActive = _settings.ShowCallActivity && _activeDurationTracker.IsSessionActive;
		bool recordingActive = DemoEnvironment.Recording || IslandCapturePolicy.ShouldShowRecordingActivity(_screenRecorder.IsRecording(), IslandCapturePolicy.CanIncludeIslandInCapture(_performance.CaptureInput.HideChosen, _performance.CaptureInput.GlassReadsScreen));
		bool agentActive = _agents.HasNonIdleAgentSession();
		bool exportActive = _exportFolderWatcher.HasActiveExports();
		bool downloadActive = _settings.ShowDownloadActivity && _downloadFolderWatcher.HasActiveDownloads();
		foreach (IslandWindow islandWindow in _islandWindows)
		{
			if (islandWindow.PanelController.SetLiveActivities(callActive, recordingActive, agentActive, exportActive, downloadActive))
				islandWindow.NeedsRedraw = true;
		}
		bool showCallPreview = false;
		bool callPanelStillActive = false;
		if (_settings.CameraEnabled && _callPreview)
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
		if (_callPreview)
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
				_callPreview = false;
		}
		if (_shelfSelection.Active)
		{
			bool shelfPanelStillActive = false;
			foreach (IslandWindow window in _islandWindows)
			{
				if (window.PanelController.CurrentPanel == CardPanel.Shelf
					&& (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsAnimating))
				{
					shelfPanelStillActive = true;
					break;
				}
			}
			if (!shelfPanelStillActive)
				_shelfSelection = global::Glimbar.Core.Widgets.Data.ShelfSelection.Empty;
		}
		if (showCallPreview)
		{
			_cameraCaptureService.StartCapture();
		}
		else
		{
			_cameraCaptureService.StopCapture();
		}
	}

	private void WarnMicrophoneInUse()
	{
		MicSnapshot micSnapshot = _audioSessionMonitor.MicSnapshot;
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
			ShowNotification(GlimbarLocalization.Translate("Your mic is muted"), GlimbarLocalization.TranslateFormat("{0} is listening but hears nothing. Click to unmute.", text), () =>
			{
				PostToMainThread(() =>
				{
					if (_audioSessionMonitor.MicSnapshot.Muted)
					{
						_audioSessionMonitor.RequestMuteToggle("from the muted-mic notice");
					}
				});
			}, _islandMetrics.NotificationSeconds + 4f, NoticeGlyph.Warning);
		}
	}

	private void HandleMicMuteChanged()
	{
		MicSnapshot micSnapshot = _audioSessionMonitor.MicSnapshot;
		_privacyConsentMonitor.UpdateMicrophoneActivity(micSnapshot.InUse, _audioSessionMonitor.GetMicrophoneAppIds());
		bool? previousMicMuted = _previousMicMuted;
		if (!previousMicMuted.HasValue)
		{
			_previousMicMuted = micSnapshot.Muted;
		}
		else if (micSnapshot.Muted != _previousMicMuted)
		{
			_previousMicMuted = micSnapshot.Muted;
			AppLogger.Log("Microphone is now " + (micSnapshot.Muted ? "muted" : "live"));
			if (_settings.ShowMicHud)
			{
				ShowHud(micSnapshot.Muted ? HudKind.MicMuted : HudKind.MicLive, _islandMetrics.HudSeconds, "");
			}
		}
		InvalidateIsland();
	}

	private void ShowDownloadDoneHud(string name)
	{
		if (_settings.ShowDownloadActivity)
		{
			ShowHud(HudKind.DownloadDone, _islandMetrics.HudSeconds + 1f, name);
		}
	}
}
