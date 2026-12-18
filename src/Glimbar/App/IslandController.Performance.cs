using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private bool ShouldCaptureIslandGlass() =>
		ThemePalette.UsesGlassBlur(_settings.Surface) && !_cardRecorderActive;

	private void DetectOverlayModules(double nowSeconds)
	{
		if (nowSeconds < _nextOverlayModuleCheckAt)
			return;

		_nextOverlayModuleCheckAt = nowSeconds + 300;
		if (Interlocked.Exchange(ref _overlayModuleScanPending, 1) == 1)
			return;

		Task.Run(() =>
		{
			try
			{
				using Process process = Process.GetCurrentProcess();
				string[] modulePaths = process.Modules.Cast<ProcessModule>().Select(module => module.FileName).ToArray();
				foreach (string overlay in OverlayModuleCatalog.ResolveModules(modulePaths))
				{
					if (TryRegisterOverlayModule(overlay))
						AppLogger.Log($"Overlay in Glimbar: {overlay}. If a black box shows around the island, turn that overlay off for Glimbar.exe, or use Settings > Advanced > Draw with the processor.");
				}
				foreach (string module in WellKnownPlaces.BuildQuickLinks(modulePaths, AppLocations))
				{
					if (TryRegisterOverlayModule(module))
						AppLogger.Log($"Other program's code in Glimbar: {module}");
				}
			}
			catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
			{
				AppLogger.Log($"Overlay check: {exception.Message}");
			}
			finally
			{
				Volatile.Write(ref _overlayModuleScanPending, 0);
			}
		});
	}

	private bool TryRegisterOverlayModule(string module)
	{
		lock (_detectedOverlayModules)
			return _detectedOverlayModules.Add(module);
	}

	private double GetMotionFrameStepIntervalSeconds() =>
		GetMotionFrameStepIntervalSeconds(IsOnBatteryPower(), GetPlayingWallpaperFrameRate());

	private double GetMotionFrameStepIntervalSeconds(bool onBattery, double playingWallpaperFrameRate)
	{
		int targetFps = _settings.Motion switch
		{
			"fluid" => 45,
			"saver" => 12,
			_ => onBattery ? 15 : 30
		};
		return PerformanceBudget.ClampStepInterval(targetFps, _settings.Motion, onBattery,
			IsLowEndHardware, playingWallpaperFrameRate);
	}

	private double GetPlayingWallpaperFrameRate() =>
		_lastWallpaperAction == WallpaperAction.Play ? _liveWallpaperPlayer?.GetFramesPerSecond() ?? 0.0 : 0.0;

	private void UpdatePerformanceBudget()
	{
		bool captureGlass = ShouldCaptureIslandGlass();
		bool freezeGlass = captureGlass && CaptureGlassSnapshot && _uptimeStopwatch.Elapsed.TotalSeconds > 8;
		bool onBattery = IsOnBatteryPower();
		double playingWallpaperFrameRate = GetPlayingWallpaperFrameRate();
		double motionStepInterval = GetMotionFrameStepIntervalSeconds(onBattery, playingWallpaperFrameRate);
		ScreenCaptureService.QualityScale = PerformanceBudget.GetQualityScale(IsLowEndHardware, _settings.Motion, onBattery);
		WallpaperFrameService.FrameIntervalMs = PerformanceBudget.GetFrameCap(_settings.Motion, onBattery, IsLowEndHardware);
		ScreenCaptureService.WallpaperFrameIntervalMs = PerformanceBudget.GetTargetFrameRate(_settings.Motion, onBattery, IsLowEndHardware, playingWallpaperFrameRate);
		bool cardShowing = false;
		bool atRest = true;
		foreach (IslandWindow window in _islandWindows)
		{
			window.UpdateGlassCapture(captureGlass, motionStepInterval, freezeGlass, _settings.Motion, onBattery);
			bool flyoutOnMonitor = _primaryTaskbarOverlay != null && _taskbarFlyoutPoint is { } flyout &&
				RectContainsPoint(window.Monitor.Bounds, flyout);
			window.SetBackdropFrozen(flyoutOnMonitor);
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.Expansion > 0.01f))
				cardShowing = true;
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsAnimating))
				atRest = false;
		}

		WindowCaptureRegion.FreezeGlass = freezeGlass;
		var captureSettings = (On: captureGlass, Fps: motionStepInterval, Frozen: freezeGlass);
		if (captureSettings != _fpsCounterState)
		{
			_fpsCounterState = captureSettings;
			_phoneDrawer?.SetGlassEffect(captureSettings.On, captureSettings.Fps);
		}

		bool snapshotSettled = CaptureGlassSnapshot && _uptimeStopwatch.Elapsed.TotalSeconds > 10;
		if (WindowCaptureService.SetGlassInRecordingsEnabled(_settings.GlassInRecordings && BorderlessCapturePermission.IsAccessGranted()))
		{
			AppLogger.Log(WindowCaptureService.IsWindowCaptureEnabled() ? "Glass: now in screenshots and recordings (window capture)" : "Glass: reads the screen again");
			UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
			ResetTaskbarOverlays();
		}
		if (CaptureExclusionState.SetHideFromCaptures(_settings.HideFromCaptures))
		{
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
			ResetTaskbarOverlays();
		}

		bool includeInScreenshot = SyncScreenshotKeyHook(captureGlass);
		var input = new IslandCaptureInput(
			HideChosen: _settings.HideFromCaptures,
			GlassReadsScreen: captureGlass && !snapshotSettled && !WindowCaptureService.IsWindowCaptureEnabled(),
			OwnShotActive: Volatile.Read(in _captureInProgress) > 0,
			OwnRecording: _screenRecorder.IsRecording(),
			CardShowing: cardShowing,
			AtRest: atRest,
			Now: _uptimeStopwatch.Elapsed.TotalSeconds);
		_captureState = IslandCapturePolicy.UpdateCaptureState(_captureState, in input);
		_captureInput = input;
		bool excludeFromCapture = IslandCapturePolicy.ShouldExcludeFromCapture(_captureState, in input) && !includeInScreenshot;
		if (excludeFromCapture != _captureExclusionEnabled)
		{
			_captureExclusionEnabled = excludeFromCapture;
			foreach (IslandWindow window in _islandWindows)
				window.SetExcludedFromCapture(excludeFromCapture);
		}
		PublishScreenshotHookState();
		if (_lastCaptureKind is { } captureKind && IslandCapturePolicy.CanProceedWithCapture(_captureState, in input, _captureRequestedAt))
		{
			_lastCaptureKind = null;
			RunCaptureJob(captureKind, input);
		}
	}

	private void LogPerformanceDiagnostics(double nowSeconds)
	{
		if (!TraceMemory || nowSeconds < _nextMemoryDiagnosticAt)
			return;

		_nextMemoryDiagnosticAt = nowSeconds + 1;
		double skiaCacheMb = BytesToMegabytes(SKGraphics.GetResourceCacheTotalBytesUsed());
		int gen0Collections = GC.CollectionCount(0);
		int gen2Collections = GC.CollectionCount(2);
		long captureFrames = Interlocked.Read(in WindowCaptureService.FramesReceived);
		string deltas = $"; gc0 +{gen0Collections - _previousGen0Collections}, gc2 +{gen2Collections - _previousGen2Collections}, window frames +{captureFrames - _previousCaptureFrames}, skia cache {skiaCacheMb:0.0} MB";
		_previousGen0Collections = gen0Collections;
		_previousGen2Collections = gen2Collections;
		_previousCaptureFrames = captureFrames;

		double privateWorkingSetMb = ProcessMemoryReader.TryReadCurrent(out var counters)
			? counters.PrivateWorkingSetSize / 1048576.0
			: -1.0;
		int visibleWidgets = _settings.DesktopWidgets.Count(widget => IsDesktopWidgetOnScreen(widget.Tile));
		AppLogger.Log($"mem: {privateWorkingSetMb:0} MB private, {BytesToMegabytes(GC.GetTotalMemory(forceFullCollection: false)):0} MB managed; wallpaper {_lastWallpaperAction}, " +
			$"widget follow {(WallpaperFrameService.IsCaptureRunning() ? "reading" : "off")}, widgets in view {visibleWidgets}, " +
			$"bar {(_primaryTaskbarOverlay is { } bar && !bar.IsHidden() ? "shown" : "hidden")}, island {IslandWindow.PanelController.Mode}, " +
			$"window feeds {WindowCaptureService.GetActiveSessionCount()}" + deltas);
	}
}
