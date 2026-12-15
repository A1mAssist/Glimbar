using System.Linq;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Clipboard;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TickLiveActivity(double nowSeconds)
	{
		_downloadFolderWatcher.PollDownloads();
		_exportFolderWatcher.PollExports();
		_activeDurationTracker.Observe(_audioSessionMonitor.MicSnapshot.ByApp || DemoCallState.Length > 0, nowSeconds);
		WarnMicrophoneInUse();
		UpdateCurrentEventText(nowSeconds);
		TickSystemServices(nowSeconds);
		TickAgentSessions(nowSeconds);
		LiveActivity liveActivity;
		if (_settings.ShowCallActivity && _activeDurationTracker.IsSessionActive)
		{
			liveActivity = LiveActivity.Call;
		}
		else if (IslandCapturePolicy.ShouldShowRecordingActivity(_screenRecorder.IsRecording(), _obsClient.ObsState.Active || DemoRecording, IslandCapturePolicy.CanIncludeIslandInCapture(_captureInput.HideChosen, _captureInput.GlassReadsScreen)))
		{
			liveActivity = LiveActivity.Recording;
		}
		else if (HasNonIdleAgentSession())
		{
			liveActivity = LiveActivity.Agent;
		}
		else
		{
			liveActivity = (_exportFolderWatcher.HasActiveExports() ? LiveActivity.Export : ((_settings.ShowDownloadActivity && _downloadFolderWatcher.HasActiveDownloads()) ? LiveActivity.Download : LiveActivity.None));
		}
		foreach (IslandWindow islandWindow in _islandWindows)
			islandWindow.PanelController.SetLiveActivity(liveActivity);
		bool showCallPreview = _settings.CameraEnabled && _callPreview && _islandWindows.Any((IslandWindow expandedWindow) => !expandedWindow.IsHidden && expandedWindow.PanelController.Mode == IslandMode.Expanded && expandedWindow.PanelController.CurrentPanel == CardPanel.Call);
		if (_callPreview && !_islandWindows.Any((IslandWindow callWindow) => callWindow.PanelController.CurrentPanel == CardPanel.Call && (callWindow.PanelController.Mode == IslandMode.Expanded || callWindow.PanelController.IsAnimating)))
		{
			_callPreview = false;
		}
		if (_shelfSelection.Active && !_islandWindows.Any((IslandWindow shelfWindow) => shelfWindow.PanelController.CurrentPanel == CardPanel.Shelf && (shelfWindow.PanelController.Mode == IslandMode.Expanded || shelfWindow.PanelController.IsAnimating)))
		{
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
