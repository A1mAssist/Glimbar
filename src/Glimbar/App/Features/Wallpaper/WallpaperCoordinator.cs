using System;
using System.Collections.Generic;
using System.IO;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App.Features.Wallpaper;

internal sealed class WallpaperCoordinator : IDisposable
{
	private static readonly bool DisableWallpaperPlayback = Environment.GetEnvironmentVariable("GLIMBAR_NO_WALLPAPER_PLAY") == "1";
	private static readonly bool TraceWallpaperLoop = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
	private static readonly bool AllowWallpaperOverOthers = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_OVER_OTHERS") == "1";

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly MemoryCoordinator _memory;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly SettingsWindowService _settingsWindow;
	private readonly bool _traceRenderLoop;
	private DisplayCoordinator _display = null!;
	private FrameLoopCoordinator _frameLoop = null!;
	private CardWarmUpCoordinator _cardWarmUp = null!;

	private double _wallpaperRevealGraceUntil;
	private bool _wallpaperStartDecisionMade;
	private double _wallpaperRevealDetectedAt = -1.0;
	private bool _wallpaperFirstFrameLogged;
	private WallpaperStartGuard? _wallpaperStartGuard;
	private readonly WallpaperMomentGate _wallpaperMomentGate = new WallpaperMomentGate();
	private bool _wallpaperSafetyGuardActive;
	private WallpaperSignalWindow? _wallpaperSignalWindow;
	private WallpaperWindow? _wallpaperWindow;
	private LiveWallpaperPlayer? _liveWallpaperPlayer;
	private bool _wallpaperLayerVisible;
	private double _wallpaperPlayingSince = -1.0;
	private bool _wallpaperWindowCreationFailed;
	private string _wallpaperVideoPath = "";
	private bool _wallpaperRevealPending;
	private double _wallpaperRevealPendingSince = -1.0;
	private double _wallpaperResumePosition;
	private double _nextWallpaperActionAt;
	private double _nextBackdropCaptureAt;
	private bool _hasBackdropWindows;
	private double _wallpaperOutOfSightSince = -1.0;
	private readonly WallpaperRetryBackoff _wallpaperRetryBackoff = new WallpaperRetryBackoff();
	private long _lastWallpaperFrameCount = -1L;
	private WallpaperAction _lastWallpaperAction;
	private IReadOnlyList<ScreenRect> _overlayScreenRects = Array.Empty<ScreenRect>();
	private volatile bool _forceWallpaperRefresh;
	private double _nextWallpaperStatsAt;
	private long _lastRenderedFrameCount;
	private long _lastDroppedFrameCount;
	private WallpaperColour _lastWallpaperColour = global::Glimbar.Core.Common.WallpaperColour.Default;
	private bool _loggedWallpaperStall;
	private double _wallpaperRevealSince = -1.0;
	private bool _wallpaperRevealBecameVisible;
	private readonly WallpaperPauseGate _wallpaperPauseGate = new WallpaperPauseGate();
	private readonly StandstillDetector _standstillDetector = new StandstillDetector();
	private readonly FirstFrameWatch _firstFrameWatch = new FirstFrameWatch();

	internal WallpaperCoordinator(
		RuntimeSettingsStore settingsStore,
		MemoryCoordinator memory,
		TaskbarOverlayCoordinator taskbarOverlays,
		SettingsWindowService settingsWindow,
		bool traceRenderLoop)
	{
		_settingsStore = settingsStore;
		_memory = memory;
		_taskbarOverlays = taskbarOverlays;
		_settingsWindow = settingsWindow;
		_traceRenderLoop = traceRenderLoop;
	}

	internal void AttachCollaborators(DisplayCoordinator display, FrameLoopCoordinator frameLoop, CardWarmUpCoordinator cardWarmUp)
	{
		_display = display;
		_frameLoop = frameLoop;
		_cardWarmUp = cardWarmUp;
	}

	private bool IsPrimaryTaskbarPending => _taskbarOverlays.PrimaryOverlay is { } taskbar
		&& !taskbar.IsHidden() && !_taskbarOverlays.HasRenderedPrimaryTaskbar;

	internal WallpaperAction LastAction => _lastWallpaperAction;

	internal bool IsPlaying => _lastWallpaperAction == WallpaperAction.Play;

	internal double PlayingFrameRate => IsPlaying ? _liveWallpaperPlayer?.GetFramesPerSecond() ?? 0.0 : 0.0;

	public void Dispose()
	{
		StopWallpaperSignalWindow();
	}

	private WallpaperStartGuard WallpaperStartGuard => _wallpaperStartGuard ??= new WallpaperStartGuard(_memory.TrimWorkingSet);

	private void ReleaseWallpaperSafetyGuard()
	{
		_wallpaperSafetyGuardActive = false;
		WallpaperSafetyGuard.ClearRecovery();
	}

	private void RequestWallpaperRefresh()
	{
		_forceWallpaperRefresh = true;
		_display.InvalidateIsland();
	}

	private WallpaperColour WallpaperColour => new WallpaperColour(_settingsStore.Current.LiveWallpaperHue, _settingsStore.Current.LiveWallpaperSaturation, _settingsStore.Current.LiveWallpaperBrightness, _settingsStore.Current.LiveWallpaperContrast).Clamped();

	internal void Tick(double nowSeconds)
	{
		string videoPath = _settingsStore.Current.LiveWallpaperFile;
		bool enabled = _settingsStore.Current.LiveWallpaper && videoPath.Length > 0;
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
		WallpaperFacts facts = new WallpaperFacts(enabled, fileAvailable, _hasBackdropWindows, desktopVisible, _display.HasVisibleFullscreenIsland(), locked, displayOff, outOfSight ? (nowSeconds - _wallpaperOutOfSightSince) : 0.0);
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
		_settingsWindow.WallpaperStatusText = BuildWallpaperStatusText(reasonCode, (_wallpaperPlayingSince >= 0.0) ? (nowSeconds - _wallpaperPlayingSince) : 0.0);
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
		bool taskbarPending = IsPrimaryTaskbarPending;
		bool islandRendered = _frameLoop.HasRenderedIsland;
		if ((!islandRendered || taskbarPending) && nowSeconds - _wallpaperRevealDetectedAt < 0.15)
		{
			_nextWallpaperActionAt = 0.0;
			_display.InvalidateIsland();
			return true;
		}
		_wallpaperStartDecisionMade = true;
		if (_traceRenderLoop)
		{
			AppLogger.Log($"Live wallpaper: its turn {(nowSeconds - _wallpaperRevealDetectedAt) * 1000.0:0} ms after it was first wanted (island drawn: {islandRendered}, bar still due: {taskbarPending})");
		}
		return false;
	}

	internal bool IsRevealBlocked(double nowSeconds)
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
		if (!(nowSeconds - _wallpaperRevealPendingSince < 5.0) && facts.OutOfSight && !facts.GameInFront && !_display.HasForegroundFullscreenContent() && !facts.Locked && !facts.DisplayOff)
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
			WallpaperWhy.NoVideo => _settingsStore.Current.LiveWallpaperFile.Length == 0 ? "Choose a video to play." : "The video is not where it was. Choose it again.",
			WallpaperWhy.OtherApp => "Another app (Lively or Wallpaper Engine) is showing its own live wallpaper. Turn that one off to play this one.",
			WallpaperWhy.Game => "Paused while a game or a fullscreen app is in front.",
			WallpaperWhy.OutOfSight => "Paused while windows cover the desktop.",
			_ => "Playing."
		};
	}

	private void LogWallpaperStartGuard(double nowSeconds, string stage)
	{
		if (_cardWarmUp.Started || nowSeconds > 15.0)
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
			if (_traceRenderLoop)
			{
				AppLogger.Log("Memory: handed back at startup, " + stage);
			}
		}
	}

	internal void LogStartupOnce(double nowSeconds)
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
			if (_traceRenderLoop)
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
		_memory.TrimWorkingSet();
		if (_traceRenderLoop)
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

	private sealed class FirstFrameWatch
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
		_wallpaperRetryBackoff.RecordFailure(_settingsStore.Current.LiveWallpaperFile, source, nowSeconds);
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
