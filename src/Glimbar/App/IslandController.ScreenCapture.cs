using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Core.Integrations;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TakeScreenshot()
	{
		ScheduleCapture(CaptureKind.Screenshot);
	}

	private void ScheduleCapture(CaptureKind kind)
	{
		if (Interlocked.CompareExchange(ref _captureInProgress, 1, 0) != 0)
		{
			return;
		}
		foreach (IslandWindow item in _islandWindows)
		{
			item.CloseUntilPointerLeaves();
		}
		_performance.NoteCaptureRequested(kind, _uptimeStopwatch.Elapsed.TotalSeconds);
		_performance.UpdatePerformanceBudget();
		InvalidateIsland();
		Task.Delay(TimeSpan.FromSeconds(1.55)).ContinueWith(delegate
		{
			InvalidateIsland();
		}, TaskScheduler.Default);
	}

	private void RunCaptureJob(CaptureKind kind, IslandCaptureInput input)
	{
		bool includeGlass = input.GlassReadsScreen && !input.HideChosen && Volatile.Read(in _requestedCapturePhase) == 0;
		_showCaptureWarning = !includeGlass && IslandCapturePolicy.ShouldShowGlassCaptureWarning(input.HideChosen, input.GlassReadsScreen, _captureWarningShown);
		_captureWarningShown |= _showCaptureWarning;
		_ = Task.Run(() => RunCaptureAsync(kind, includeGlass));
	}

	private async Task RunCaptureAsync(CaptureKind kind, bool includeGlass)
	{
		int started = 0;
		void CaptureOnce()
		{
			if (Interlocked.Exchange(ref started, 1) != 0) return;
			try
			{
				if (kind == CaptureKind.Snip)
				{
					ScreenshotLauncher.LaunchSnippingTool();
					SnipSaver.WatchForSnipAndSave(path =>
					{
						_pendingCaptureNotices.Enqueue((path, "Snip", @"Pictures\Screenshots"));
						InvalidateIsland();
					});
				}
				else
				{
					string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
					string path = ScreenshotLauncher.SaveVirtualScreenCapture(folder);
					_pendingCaptureNotices.Enqueue((path, GlimbarLocalization.Translate("Screenshot"), @"Pictures\Screenshots"));
				}
			}
			catch (Exception ex)
			{
				AppLogger.Log("Screenshot failed: " + ex.Message);
				ShowNotification(GlimbarLocalization.Translate("Screenshot failed"), ex.Message, null, 0f, NoticeGlyph.Warning);
			}
		}

		try
		{
			await Task.Delay(150);
			if (includeGlass)
				await CaptureScreenshotAsync(kind == CaptureKind.Snip ? ScreenshotKey.SnipChord : ScreenshotKey.PrintScreen, CaptureOnce);
			else
				CaptureOnce();
		}
		finally
		{
			Interlocked.Exchange(ref _captureInProgress, 0);
			InvalidateIsland();
		}
	}

	private static string GetCaptureGlassWarning()
	{
		return GlimbarLocalization.Translate("Glass looks can't appear in captures; pick a solid look such as Black.");
	}

	private void ToggleScreenRecording()
	{
		if (_screenRecorder.IsRecording())
		{
			_screenRecorder.StopRecording();
			return;
		}
		string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Glimbar");
		if (!_screenRecorder.TryStartRecording(text, out string recordingError))
		{
			ShowNotification(GlimbarLocalization.Translate("Recording"), recordingError, null, 0f, NoticeGlyph.Warning);
		}
		_performance.UpdatePerformanceBudget();
		if (_screenRecorder.IsRecording() && IslandCapturePolicy.ShouldShowGlassCaptureWarning(_performance.CaptureInput.HideChosen, _performance.CaptureInput.GlassReadsScreen, _captureWarningShown))
		{
			_captureWarningShown = true;
			ShowNotification(GlimbarLocalization.Translate("Recording"), GetCaptureGlassWarning(), null, 0f, NoticeGlyph.Warning);
		}
	}

	private bool SyncScreenshotKeyHook(bool enabled)
	{
		bool includeInScreenshot = (_currentCapturePhase = Volatile.Read(in _requestedCapturePhase)) == 2 && !_settings.HideFromCaptures;
		if (CaptureExclusionState.SetScreenshotActive(includeInScreenshot))
		{
			ResetTaskbarOverlays();
			UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
		}
		_screenshotHookEnabled = enabled && !WindowCaptureService.IsWindowCaptureEnabled() && !_settings.HideFromCaptures && !HasVisibleFullscreenIsland() && !_performance.CaptureGlassSnapshot;
		if (_screenshotHookEnabled && _screenshotKeyHook == null)
		{
			_screenshotKeyHook = new ScreenshotKeyHook(() => _screenshotHookEnabled && Volatile.Read(in _requestedCapturePhase) == 0, TriggerScreenshotCapture);
		}
		return includeInScreenshot;
	}

	private void PublishScreenshotHookState()
	{
		Volatile.Write(ref _acknowledgedCapturePhase, _currentCapturePhase);
	}

	private void TriggerScreenshotCapture(ScreenshotKey key, Action action)
	{
		_ = CaptureScreenshotAsync(key, action);
	}

	private async Task CaptureScreenshotAsync(ScreenshotKey key, Action action)
	{
		bool captured = false;
		try
		{
			try
			{
				ScreenCaptureService.SetPausedForScreenshot(true);
				await SetCapturePhaseAndWait(1).ConfigureAwait(continueOnCapturedContext: false);
				if (!(await ScreenCaptureService.WaitForCapturesToFinishAsync(TimeSpan.FromMilliseconds(250L)).ConfigureAwait(continueOnCapturedContext: false)))
				{
					AppLogger.Log("Screenshots: a glass read was still going; this shot leaves the glass out");
					return;
				}
				await SetCapturePhaseAndWait(2).ConfigureAwait(continueOnCapturedContext: false);
				await Task.Delay(150).ConfigureAwait(continueOnCapturedContext: false);
				action();
				captured = true;
				AppLogger.Log($"Screenshots: {key} went on with the glass let in");
				long tickCount = Environment.TickCount64;
				await Task.Delay(1500).ConfigureAwait(continueOnCapturedContext: false);
				while (Environment.TickCount64 - tickCount < 60000 && ScreenshotKeyHook.IsSnippingOverlayVisible())
				{
					await Task.Delay(200).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screenshots: " + exception.Message);
			}
		}
		finally
		{
			if (!captured)
			{
				action();
			}
			await SetCapturePhaseAndWait(3).ConfigureAwait(continueOnCapturedContext: false);
			await Task.Delay(150).ConfigureAwait(continueOnCapturedContext: false);
			ScreenCaptureService.SetPausedForScreenshot(false);
			Volatile.Write(ref _requestedCapturePhase, 0);
			InvalidateIsland();
		}
	}

	private async Task SetCapturePhaseAndWait(int phase)
	{
		Volatile.Write(ref _requestedCapturePhase, phase);
		InvalidateIsland();
		long deadlineTicks = Environment.TickCount64 + 300;
		while (Volatile.Read(in _acknowledgedCapturePhase) != phase && Environment.TickCount64 < deadlineTicks)
		{
			await Task.Delay(4).ConfigureAwait(continueOnCapturedContext: false);
		}
	}
}
