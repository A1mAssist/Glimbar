using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void LogWallpaperStartupOnce(double nowSeconds)
	{
		if (!_wallpaperFirstFrameLogged)
		{
			_wallpaperFirstFrameLogged = true;
			StartupProfiler.RecordMilestoneOnce("the first frames are about to be drawn");
			LogWallpaperStartGuard(nowSeconds, "the first frames are about to be drawn");
		}
	}

	private void ReportWallpaperMoment(WallpaperMoment moment, string source)
	{
		if (!_wallpaperMomentGate.ShouldEmit(moment))
		{
			if (TraceRenderLoop)
			{
				AppLogger.Log("Memory: not handed back at the wallpaper's wake (" + source + "): no wake's milestone, or said again");
			}
			return;
		}
		if (moment == WallpaperMoment.WakeFirstFrame)
		{
			WallpaperStartGuard? guard = _wallpaperStartGuard;
			if (guard != null && guard.WasTrimmedWithin(20.0))
			{
				AppLogger.Log($"Memory: not handed back at the wallpaper's wake, {source}: the wake guard handed back {20.0:0} ms ago or less");
				return;
			}
		}
		TrimWorkingSet();
		if (TraceRenderLoop)
		{
			AppLogger.Log("Memory: handed back at the wallpaper's wake, " + source);
		}
	}

	private string DescribeWallpaperPauseReason(WallpaperFacts facts)
	{
		if (WallpaperActionPlanner.Explain(facts) != WallpaperWhy.OutOfSight)
		{
			return "";
		}
		if (facts.Locked)
		{
			return ": the PC is locked";
		}
		if (facts.DisplayOff)
		{
			return ": the screen is off";
		}
		return ": under " + OverlayWindowLocator.DescribeOccludingWindows(3);
	}

	private readonly FirstFrameWatch _firstFrameWatch = new();

	internal sealed class FirstFrameWatch
	{
		private double? _waitingSince;

		internal void Reset() => _waitingSince = null;

		internal bool TimedOut(double nowSeconds, WallpaperAction action, bool waitingForFrame)
		{
			if (action != WallpaperAction.Play || !waitingForFrame)
			{
				Reset();
				return false;
			}
			_waitingSince ??= nowSeconds;
			return nowSeconds - _waitingSince.Value >= StandstillDetector.StillSeconds;
		}
	}

	private void UpdateWallpaperStandstill(WallpaperAction action, double nowSeconds)
	{
		LiveWallpaperPlayer? player = _liveWallpaperPlayer;
		LiveWallpaperPlayer? activePlayer = ((player != null && player.LastError == null && !player.IsSuspended()) ? player : null);
		long renderedFrames = activePlayer?.PresentationStatistics.Rendered ?? (-1);
		bool shouldBePlaying = action == WallpaperAction.Play && activePlayer != null && _wallpaperLayerVisible;
		bool frameAdvanced = shouldBePlaying && _lastWallpaperFrameCount >= 0 && renderedFrames > _lastWallpaperFrameCount;
		_lastWallpaperFrameCount = renderedFrames;
		_wallpaperRetryBackoff.Observe(nowSeconds, frameAdvanced);
		var (framesInHand, nextDueSeconds, decoding) = activePlayer?.DecoderStatistics ?? default((int, double, bool));
		StandstillLook standstillLook = _standstillDetector.Observe(nowSeconds, shouldBePlaying, frameAdvanced, framesInHand, activePlayer?.GetFramesPerSecond() ?? 0.0);
		if (_firstFrameWatch.TimedOut(nowSeconds, action, activePlayer is { HasPresentedFrame: false } && !_wallpaperLayerVisible))
		{
			HandleWallpaperStartFailure(nowSeconds, "no first frame after 10 s of playback");
			return;
		}
		if (standstillLook.Step != StandstillStep.None && activePlayer != null)
		{
			string text = $"Live wallpaper: playing with the desktop in sight, but no new frame for {standstillLook.StillSeconds:0} s ({framesInHand} frames in hand, the next one due in {nextDueSeconds:0.0} s, the decoder {(decoding ? "at work" : "ended")})";
			AppLogger.Log(text + standstillLook.Step switch
			{
				StandstillStep.Restart => "; its decoder is started again from the same place",
				StandstillStep.Fail => "; starting its decoder again brought no frame",
				_ => "; a video this slow is waiting for its next frame's time",
			});
			if (standstillLook.Step == StandstillStep.Fail)
			{
				HandleWallpaperStartFailure(nowSeconds, "it stood still and starting its decoder again brought no frame");
			}
			else if (standstillLook.Step == StandstillStep.Restart)
			{
				activePlayer.PausePresentation();
				activePlayer.SuspendDecoder();
				_wallpaperMomentGate.ShouldEmit(WallpaperMoment.Rest);
				RequestWallpaperRefresh();
			}
		}
	}

	private void HandleWallpaperStartFailure(double nowSeconds, string source)
	{
		_wallpaperRetryBackoff.RecordFailure(_settings.LiveWallpaperFile, source, nowSeconds);
		string text;
		if (_wallpaperRetryBackoff.FailureCount >= 3)
		{
			if (!_wallpaperRetryBackoff.HasPlayedSuccessfully)
			{
				text = "; it waits for another video or a restart";
			}
			else
			{
				text = $"; it has played here before, so it is tried again every {5.0:0} minutes";
			}
		}
		else
		{
			text = "";
		}
		string value = text;
		AppLogger.Log($"Live wallpaper failed ({_wallpaperRetryBackoff.FailureCount} of {3}): {source}{value}");
		StopLiveWallpaper();
	}

	private void LogWallpaperFrameStats(LiveWallpaperPlayer player, double nowSeconds)
	{
		double elapsedSeconds = ((_nextWallpaperStatsAt == 0.0) ? 0.0 : (nowSeconds - _nextWallpaperStatsAt + 10.0));
		_nextWallpaperStatsAt = nowSeconds + 10.0;
		var (renderedFrames, droppedFrames, _) = player.PresentationStatistics;
		double peakJitter = player.TakePeakJitter();
		if (elapsedSeconds > 0.0 && renderedFrames >= _lastRenderedFrameCount)
		{
			AppLogger.Log($"Live wallpaper: {(double)(renderedFrames - _lastRenderedFrameCount) / elapsedSeconds:0.0} frames/s, {droppedFrames - _lastDroppedFrameCount} dropped, longest gap {peakJitter:0.0} ms ({_lastWallpaperAction})");
		}
		_lastRenderedFrameCount = renderedFrames;
		_lastDroppedFrameCount = droppedFrames;
	}
}
