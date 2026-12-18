using System;
using System.IO;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private WallpaperStartGuard WallpaperStartGuard => _wallpaperStartGuard ??= new WallpaperStartGuard(TrimWorkingSet);

	private void ReleaseWallpaperSafetyGuard()
	{
		_wallpaperSafetyGuardActive = false;
		WallpaperSafetyGuard.ClearRecovery();
	}

	private void RequestWallpaperRefresh()
	{
		_forceWallpaperRefresh = true;
		InvalidateIsland();
	}

	private WallpaperColour WallpaperColour => new WallpaperColour(_settings.LiveWallpaperHue, _settings.LiveWallpaperSaturation, _settings.LiveWallpaperBrightness, _settings.LiveWallpaperContrast).Clamped();

	private void TickLiveWallpaper(double nowSeconds)
	{
		string videoPath = _settings.LiveWallpaperFile;
		bool enabled = _settings.LiveWallpaper && videoPath.Length > 0;
		if (!enabled && _wallpaperSignalWindow == null && _wallpaperWindow == null && _liveWallpaperPlayer == null)
		{
			return;
		}
		_liveWallpaperPlayer?.CheckReaderError();
		LiveWallpaperPlayer? activePlayer = _liveWallpaperPlayer;
		if (activePlayer != null && activePlayer.ConsumeResumeSignal())
		{
			WallpaperStartGuard.MarkFirstFrame();
			ReportWallpaperMoment(WallpaperMoment.WakeFirstFrame, "its first new frame is up");
		}
		WallpaperColour wallpaperColour = WallpaperColour;
		if (wallpaperColour != _lastWallpaperColour && _liveWallpaperPlayer != null)
		{
			_lastWallpaperColour = wallpaperColour;
			_liveWallpaperPlayer.SetWallpaperColour(wallpaperColour);
		}
		if (_liveWallpaperPlayer is { HasPresentedFrame: true } player && _wallpaperWindow != null && !_wallpaperLayerVisible)
		{
			_wallpaperWindow.ShowBehindIcons();
			_wallpaperLayerVisible = true;
			StartupProfiler.RecordMilestoneOnce("the wallpaper's first frame is up");
			WallpaperStartGuard.MarkFirstFrame();
			LogWallpaperStartGuard(nowSeconds, "the wallpaper's first frame is up");
			PublishWallpaperFrameSource(player);
		}
		bool forceRefresh = _forceWallpaperRefresh;
		_forceWallpaperRefresh = false;
		bool revealRequested = _wallpaperSignalWindow?.ConsumeRevealRequest() ?? false;
		WallpaperSignalWindow? signalWindow = _wallpaperSignalWindow;
		if (signalWindow != null && signalWindow.ConsumeDisplayChange())
		{
			HandleWallpaperDisplayChange();
			forceRefresh = true;
		}
		string? readerError = _liveWallpaperPlayer?.LastError;
		if (readerError != null)
		{
			HandleWallpaperStartFailure(nowSeconds, readerError);
		}
		if (TraceWallpaperLoop)
		{
			LiveWallpaperPlayer? statsPlayer = _liveWallpaperPlayer;
			if (statsPlayer != null && nowSeconds >= _nextWallpaperStatsAt)
			{
				LogWallpaperFrameStats(statsPlayer, nowSeconds);
			}
		}
		if (!forceRefresh && nowSeconds < _nextWallpaperActionAt)
		{
			return;
		}
		_wallpaperRetryBackoff.ResetForSource(enabled ? videoPath : "", nowSeconds);
		bool fileAvailable = MediaFileTypes.IsSupportedFile(videoPath) && File.Exists(videoPath);
		if (enabled && !AllowWallpaperOverOthers && nowSeconds >= _nextBackdropCaptureAt)
		{
			_nextBackdropCaptureAt = nowSeconds + 5.0;
			_hasBackdropWindows = WindowBackdropCapture.FindWallpaperWindows(excludeCurrentProcess: true).Count > 0;
		}
		if (_overlayScreenRects.Count == 0)
		{
			_overlayScreenRects = OverlayWindowLocator.GetScreens();
		}
		bool desktopVisible = enabled && OverlayWindowLocator.HasVisibleDesktop(_overlayScreenRects);
		bool locked = _wallpaperSignalWindow?.IsSessionLocked ?? false;
		bool displayOff = _wallpaperSignalWindow?.IsDisplayOff ?? false;
		bool outOfSight = !desktopVisible || locked || displayOff;
		if (!outOfSight)
		{
			_wallpaperOutOfSightSince = -1.0;
		}
		else if (_wallpaperOutOfSightSince < 0.0)
		{
			_wallpaperOutOfSightSince = nowSeconds;
		}
		WallpaperFacts facts = new WallpaperFacts(enabled, fileAvailable, _hasBackdropWindows, desktopVisible, HasVisibleFullscreenIsland(), locked, displayOff, outOfSight ? (nowSeconds - _wallpaperOutOfSightSince) : 0.0);
		WallpaperAction action = WallpaperActionPlanner.ChooseAction(facts);
		WatchWallpaperRevealTimeout(facts, nowSeconds);
		if (DisableWallpaperPlayback && action == WallpaperAction.Play)
		{
			action = WallpaperAction.Pause;
		}
		_nextWallpaperActionAt = nowSeconds + ((action == WallpaperAction.Play) ? 2.0 : 1.0);
		if (revealRequested)
		{
			_wallpaperRevealGraceUntil = nowSeconds + 1.5;
		}
		if (nowSeconds < _wallpaperRevealGraceUntil && action != WallpaperAction.Play)
		{
			_nextWallpaperActionAt = Math.Min(_nextWallpaperActionAt, nowSeconds + 0.25);
		}
		if (action != _lastWallpaperAction)
		{
			AppLogger.Log($"Live wallpaper: {action} ({(WallpaperActionPlanner.Explain(facts))}){DescribeWallpaperPauseReason(facts)}");
		}
		_lastWallpaperAction = action;
		bool allowStart = action == WallpaperAction.Play || (!facts.GameInFront && !facts.Locked && !facts.DisplayOff);
		ApplyWallpaperAction(action, videoPath, nowSeconds, allowStart);
		UpdateWallpaperStandstill(action, nowSeconds);
		WallpaperWhy reasonCode = WallpaperActionPlanner.Explain(facts);
		UpdateWallpaperVisibility(reasonCode, nowSeconds);
		if (action != WallpaperAction.Play || _wallpaperLayerVisible)
		{
			_wallpaperPlayingSince = -1.0;
		}
		else if (_wallpaperPlayingSince < 0.0)
		{
			_wallpaperPlayingSince = nowSeconds;
		}
		if (_wallpaperPlayingSince >= 0.0 && nowSeconds - _wallpaperPlayingSince >= 10.0 && !_loggedWallpaperStall)
		{
			_loggedWallpaperStall = true;
			string reason = _wallpaperWindowCreationFailed
				? "Explorer gave no place behind the desktop icons"
				: _liveWallpaperPlayer == null ? "no player" : "the player has no frame yet";
			AppLogger.Log($"Live wallpaper: no picture 10 s after it was due ({reason})");
		}
		WindowServices.Settings.WallpaperStatusText = BuildWallpaperStatusText(reasonCode, (_wallpaperPlayingSince >= 0.0) ? (nowSeconds - _wallpaperPlayingSince) : 0.0);
	}

	private void UpdateWallpaperVisibility(WallpaperWhy why, double playingSeconds)
	{
		WallpaperWindow? wallpaperWindow = _wallpaperWindow;
		if (wallpaperWindow == null || !_wallpaperLayerVisible || why != WallpaperWhy.Playing)
		{
			_wallpaperRevealSince = -1.0;
			if (why != WallpaperWhy.Playing)
			{
				_wallpaperRevealBecameVisible = false;
			}
			return;
		}
		switch (wallpaperWindow.GetLayerPlacement())
		{
			case LayerPlace.InView:
				_wallpaperRevealSince = -1.0;
				_wallpaperRevealBecameVisible = false;
				return;
			case LayerPlace.Under:
				if (_wallpaperPauseGate.TryBeginPause(playingSeconds))
				{
					wallpaperWindow.RestoreZOrder();
					if (RepeatedEventLog.ShouldWrite(_wallpaperPauseGate.TotalPauseCount))
					{
						AppLogger.Log($"Live wallpaper: Windows' own layer was above it; put back under the icons ({_wallpaperPauseGate.TotalPauseCount})");
					}
				}
				else
				{
					_wallpaperRevealBecameVisible = true;
				}
				return;
		}
		if (_wallpaperRevealSince < 0.0)
		{
			_wallpaperRevealSince = playingSeconds;
		}
		if (playingSeconds - _wallpaperRevealSince < 3.0)
		{
			return;
		}
		_wallpaperRevealBecameVisible = true;
		if (_wallpaperPauseGate.TryBeginPause(playingSeconds))
		{
			_wallpaperRevealSince = -1.0;
			bool reparented = wallpaperWindow.TryReparent();
			if (RepeatedEventLog.ShouldWrite(_wallpaperPauseGate.TotalPauseCount))
			{
				AppLogger.Log($"Live wallpaper: its place behind the icons is not on screen; {(reparented ? "moved to one that is" : "Explorer has no other")} ({_wallpaperPauseGate.TotalPauseCount})");
			}
		}
	}

	private void ApplyWallpaperAction(WallpaperAction action, string videoPath, double nowSeconds, bool allowStart)
	{
		if (action == WallpaperAction.Stop)
		{
			_wallpaperResumePosition = 0.0;
			StopWallpaperSignalWindow();
			return;
		}
		if (_wallpaperSignalWindow == null)
		{
			_wallpaperSignalWindow = new WallpaperSignalWindow(RequestWallpaperRefresh);
		}
		if ((_liveWallpaperPlayer == null && !allowStart) || !EnsureWallpaperPlayer(videoPath, nowSeconds))
		{
			return;
		}
		LiveWallpaperPlayer? activePlayer = _liveWallpaperPlayer;
		switch (action)
		{
			case WallpaperAction.Free:
				ReleaseWallpaperSafetyGuard();
				activePlayer.PausePresentation();
				if (activePlayer.HasPresentedFrame && !activePlayer.IsSuspended())
				{
					activePlayer.SuspendDecoder();
					_wallpaperMomentGate.ShouldEmit(WallpaperMoment.Rest);
				}
				break;
			case WallpaperAction.Play:
				if (activePlayer.IsSuspended())
				{
					ReportWallpaperMoment(WallpaperMoment.WakeBeforeDecoder, "its decoder is about to be made");
					WallpaperStartGuard.Start("the wallpaper wakes");
				}
				if (!activePlayer.TryResumeDecoder())
				{
					WallpaperStartGuard.Stop();
					break;
				}
				activePlayer.ResumePresentation();
				if (!_wallpaperSafetyGuardActive)
				{
					WallpaperSafetyGuard.RecordPlaybackStart(!activePlayer.IsNv12Output());
					_wallpaperSafetyGuardActive = true;
				}
				break;
			default:
				_wallpaperSafetyGuardActive = false;
				activePlayer.PausePresentation();
				break;
		}
	}

	[System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(_liveWallpaperPlayer))]
	private bool EnsureWallpaperPlayer(string videoPath, double nowSeconds)
	{
		WallpaperWindow? wallpaperWindow = _wallpaperWindow;
		if (wallpaperWindow != null && !wallpaperWindow.IsWindowValid())
		{
			StopLiveWallpaper();
		}
		if (_wallpaperVideoPath != videoPath)
		{
			StopLiveWallpaper();
			_wallpaperResumePosition = 0.0;
		}
		if (_liveWallpaperPlayer != null)
		{
			return true;
		}
		if (!_wallpaperRetryBackoff.ShouldAttempt(nowSeconds))
		{
			return false;
		}
		if (ShouldDeferWallpaperStart(nowSeconds))
		{
			return false;
		}
		_overlayScreenRects = OverlayWindowLocator.GetScreens();
		ScreenRect screenRect = OverlayWindowLocator.GetVirtualBounds(_overlayScreenRects);
		if (_wallpaperWindow == null)
		{
			_wallpaperWindow = WallpaperWindow.TryCreate(screenRect);
		}
		_wallpaperWindowCreationFailed = _wallpaperWindow == null;
		if (_wallpaperWindow == null)
		{
			return false;
		}
		_wallpaperVideoPath = videoPath;
		StartupProfiler.RecordMilestoneOnce("the wallpaper opens");
		LogWallpaperStartGuard(nowSeconds, "the wallpaper opens");
		WallpaperStartGuard.Start("the wallpaper opens");
		bool preferBgra = WallpaperSafetyGuard.ShouldPreferBgra();
		WallpaperSafetyGuard.RecordPlaybackStart(preferBgra);
		_wallpaperSafetyGuardActive = true;
		_liveWallpaperPlayer = LiveWallpaperPlayer.Start(videoPath, _wallpaperWindow.Handle, screenRect,
			_overlayScreenRects, _wallpaperResumePosition, RequestWallpaperRefresh, preferBgra);
		if (_liveWallpaperPlayer.LastError != null)
		{
			WallpaperStartGuard.Stop();
		}
		StartupProfiler.RecordMilestoneOnce("the wallpaper's decoder is ready");
		LogWallpaperStartGuard(nowSeconds, "the wallpaper's decoder is ready");
		_lastWallpaperColour = WallpaperColour;
		_liveWallpaperPlayer.SetWallpaperColour(_lastWallpaperColour);
		if (_liveWallpaperPlayer.LastError == null)
		{
			WallpaperSafetyGuard.RecordPlaybackFormat(!_liveWallpaperPlayer.IsNv12Output());
		}
		return _liveWallpaperPlayer.LastError == null;
	}

	private bool ShouldDeferWallpaperStart(double nowSeconds)
	{
		if (_wallpaperStartDecisionMade)
		{
			return false;
		}
		if (nowSeconds > 15.0)
		{
			_wallpaperStartDecisionMade = true;
			return false;
		}
		if (_wallpaperRevealDetectedAt < 0.0)
		{
			_wallpaperRevealDetectedAt = nowSeconds;
		}
		TaskbarOverlayController? taskbar = _primaryTaskbarOverlay;
		bool taskbarPending = taskbar != null && !taskbar.IsHidden() && !_hasRenderedPrimaryTaskbar;
		if ((!_hasRenderedIsland || taskbarPending) && nowSeconds - _wallpaperRevealDetectedAt < 0.15)
		{
			_nextWallpaperActionAt = 0.0;
			InvalidateIsland();
			return true;
		}
		_wallpaperStartDecisionMade = true;
		if (TraceRenderLoop)
		{
			AppLogger.Log($"Live wallpaper: its turn {(nowSeconds - _wallpaperRevealDetectedAt) * 1000.0:0} ms after it was first wanted (island drawn: {_hasRenderedIsland}, bar still due: {taskbarPending})");
		}
		return false;
	}

	private bool IsWallpaperRevealBlocked(double nowSeconds)
	{
		return BarRevealPolicy.ShouldRevealBar(nowSeconds, 15.0, _wallpaperRevealDetectedAt >= 0.0 && !_wallpaperStartDecisionMade, _liveWallpaperPlayer != null, _wallpaperLayerVisible, _liveWallpaperPlayer?.LastError != null || _wallpaperRetryBackoff.FailureCount > 0);
	}

	private void PublishWallpaperFrameSource(LiveWallpaperPlayer player)
	{
		WallpaperHostWindows.Current = new WallpaperHostWindows(_overlayScreenRects, player.TryCopyScreenFrame);
	}

	private void HandleWallpaperDisplayChange()
	{
		_overlayScreenRects = OverlayWindowLocator.GetScreens();
		if (_wallpaperWindow == null)
		{
			return;
		}
		if (_wallpaperWindow.IsWindowValid())
		{
			LiveWallpaperPlayer? activePlayer = _liveWallpaperPlayer;
			if (activePlayer == null || !activePlayer.NeedsResize)
			{
				ScreenRect screenRect = OverlayWindowLocator.GetVirtualBounds(_overlayScreenRects);
				_wallpaperWindow.SetScreenRect(screenRect);
				_liveWallpaperPlayer?.UpdateScreenLayout(screenRect, _overlayScreenRects);
				LiveWallpaperPlayer? resizedPlayer = _liveWallpaperPlayer;
				if (resizedPlayer != null && resizedPlayer.NeedsResize)
				{
					if (!resizedPlayer.TryApplyResize())
					{
						StopLiveWallpaper();
						return;
					}
					_wallpaperMomentGate.ShouldEmit(WallpaperMoment.Rest);
					_wallpaperRevealPending = true;
					_wallpaperRevealPendingSince = -1.0;
					AppLogger.Log("Live wallpaper: the screens changed size; resting with its picture laid out again, not opened again");
				}
				if (_wallpaperLayerVisible && _liveWallpaperPlayer is { } player)
				{
					PublishWallpaperFrameSource(player);
				}
				return;
			}
		}
		StopLiveWallpaper();
	}

	private void WatchWallpaperRevealTimeout(WallpaperFacts facts, double nowSeconds)
	{
		if (!_wallpaperRevealPending)
		{
			return;
		}
		LiveWallpaperPlayer? activePlayer = _liveWallpaperPlayer;
		if (activePlayer == null)
		{
			_wallpaperRevealPending = false;
			return;
		}
		if (activePlayer.MatchesOutputSize(_overlayScreenRects))
		{
			_wallpaperRevealPending = false;
			return;
		}
		if (_wallpaperRevealPendingSince < 0.0)
		{
			_wallpaperRevealPendingSince = nowSeconds;
		}
		if (!(nowSeconds - _wallpaperRevealPendingSince < 5.0) && facts.OutOfSight && !facts.GameInFront && !HasForegroundFullscreenContent() && !facts.Locked && !facts.DisplayOff)
		{
			_wallpaperRevealPending = false;
			AppLogger.Log("Live wallpaper: opened again at the screens' new size, under the windows");
			StopLiveWallpaper();
		}
	}

	private void StopLiveWallpaper()
	{
		_firstFrameWatch.Reset();
		_lastWallpaperFrameCount = -1;
		_wallpaperPlayingSince = -1;
		ReleaseWallpaperSafetyGuard();
		_wallpaperStartGuard?.Stop();
		WallpaperHostWindows.Current = null;
		_wallpaperMomentGate.ShouldEmit(WallpaperMoment.Rest);
		if (_liveWallpaperPlayer != null && _liveWallpaperPlayer.LastError == null)
		{
			_wallpaperResumePosition = _liveWallpaperPlayer.GetPlaybackSeconds();
		}
		_liveWallpaperPlayer?.Dispose();
		_liveWallpaperPlayer = null;
		_wallpaperWindow?.Dispose();
		_wallpaperWindow = null;
		_wallpaperLayerVisible = false;
	}

	private void StopWallpaperSignalWindow()
	{
		ReleaseWallpaperSafetyGuard();
		StopLiveWallpaper();
		_wallpaperSignalWindow?.Dispose();
		_wallpaperSignalWindow = null;
		_overlayScreenRects = Array.Empty<ScreenRect>();
		_wallpaperOutOfSightSince = -1.0;
	}

	private string BuildWallpaperStatusText(WallpaperWhy why, double playingSeconds)
	{
		const string noDesktop = "Not showing: Windows has no place for it behind the desktop icons. Quit Glimbar from the tray and open it again, or restart Windows Explorer.";
		if (_wallpaperRetryBackoff.LastError is { } error && _wallpaperRetryBackoff.FailureCount >= 3)
			return $"Windows could not play this video: {error}. Choose another one.";
		return why switch
		{
			WallpaperWhy.Playing when _wallpaperRevealBecameVisible => noDesktop,
			WallpaperWhy.Playing when !_wallpaperLayerVisible && playingSeconds < 10 => "Starting the video...",
			WallpaperWhy.Playing when !_wallpaperLayerVisible => _wallpaperWindowCreationFailed
				? noDesktop : "Not showing yet: the video has not given a first picture. Try another video file.",
			WallpaperWhy.Off => "Off.",
			WallpaperWhy.NoVideo => _settings.LiveWallpaperFile.Length == 0 ? "Choose a video to play." : "The video is not where it was. Choose it again.",
			WallpaperWhy.OtherApp => "Another app (Lively or Wallpaper Engine) is showing its own live wallpaper. Turn that one off to play this one.",
			WallpaperWhy.Game => "Paused while a game or a fullscreen app is in front.",
			WallpaperWhy.OutOfSight => "Paused while windows cover the desktop.",
			_ => "Playing."
		};
	}

	private void LogWallpaperStartGuard(double nowSeconds, string stage)
	{
		if (_cardWarmUpStarted || nowSeconds > 15.0)
		{
			return;
		}
		WallpaperStartGuard? guard = _wallpaperStartGuard;
		if (guard != null && guard.WasTrimmedWithin(20.0))
		{
			AppLogger.Log($"Memory: not handed back at startup, {stage}: the wake guard handed back {20.0:0} ms ago or less");
		}
		else
		{
			Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
			if (TraceRenderLoop)
			{
				AppLogger.Log("Memory: handed back at startup, " + stage);
			}
		}
	}
}
