using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using AppDirectories = Glimbar.Core.UiSupport.WellKnownPlaces.WellKnownPlacesValue;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class PerformanceDiagnosticsCoordinator
{
	private static readonly bool CaptureGlassSnapshotFlag = Environment.GetEnvironmentVariable("GLIMBAR_GLASS_SNAPSHOT") == "1";
	private static readonly bool TraceMemory;
	private static readonly AppDirectories AppLocations;

	private readonly Func<AppSettings> _settings;
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly Func<double> _nowSeconds;
	private readonly Func<bool> _isOnBatteryPower;
	private readonly Func<bool> _cardRecorderActive;
	private readonly Func<double> _playingWallpaperFrameRate;
	private readonly Func<WallpaperAction> _wallpaperAction;
	private readonly Func<bool> _isRecording;
	private readonly Func<bool> _ownShotActive;
	private readonly Func<IslandWindow, bool> _isFlyoutOnMonitor;
	private readonly Action _resetTaskbarOverlays;
	private readonly Func<bool, bool> _syncScreenshotKeyHook;
	private readonly Action _publishScreenshotHookState;
	private readonly Action<CaptureKind, IslandCaptureInput> _runCaptureJob;
	private readonly Action<bool, double> _setPhoneShareGlassEffect;
	private readonly bool _lowEndHardware;
	private readonly Func<int> _visibleDesktopWidgets;
	private readonly Func<bool> _taskbarShown;
	private readonly Func<IslandMode> _islandMode;
	private readonly Action<string> _logMemoryGrowth;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action _simulateDeviceLoss;
	private readonly Func<LoopReportSample> _reportSample;
	private readonly Func<bool, bool, bool, LoopSlowPassSample> _slowPassSample;

	private double _nextOverlayModuleCheckAt;
	private int _overlayModuleScanPending;
	private readonly HashSet<string> _detectedOverlayModules = new HashSet<string>();
	private (bool On, double Fps, bool Frozen) _fpsCounterState;
	private IslandCaptureState _captureState = IslandCaptureState.CreateInitialState();
	private IslandCaptureInput _captureInput;
	private CaptureKind? _lastCaptureKind;
	private double _captureRequestedAt;
	private bool _captureExclusionEnabled;
	private double _nextMemoryDiagnosticAt;
	private int _previousGen0Collections;
	private int _previousGen2Collections;
	private long _previousCaptureFrames;

	static PerformanceDiagnosticsCoordinator()
	{
		TraceMemory = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
		AppLocations = new AppDirectories(Environment.GetFolderPath(Environment.SpecialFolder.Windows), AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
	}

	internal PerformanceDiagnosticsCoordinator(
		Func<AppSettings> settings,
		Func<IReadOnlyList<IslandWindow>> islandWindows,
		Func<double> nowSeconds,
		Func<bool> isOnBatteryPower,
		Func<bool> cardRecorderActive,
		Func<double> playingWallpaperFrameRate,
		Func<WallpaperAction> wallpaperAction,
		Func<bool> isRecording,
		Func<bool> ownShotActive,
		Func<IslandWindow, bool> isFlyoutOnMonitor,
		Action resetTaskbarOverlays,
		Func<bool, bool> syncScreenshotKeyHook,
		Action publishScreenshotHookState,
		Action<CaptureKind, IslandCaptureInput> runCaptureJob,
		Action<bool, double> setPhoneShareGlassEffect,
		bool lowEndHardware,
		Func<int> visibleDesktopWidgets,
		Func<bool> taskbarShown,
		Func<IslandMode> islandMode,
		Action<string> logMemoryGrowth,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action simulateDeviceLoss,
		Func<LoopReportSample> reportSample,
		Func<bool, bool, bool, LoopSlowPassSample> slowPassSample)
	{
		_settings = settings;
		_islandWindows = islandWindows;
		_nowSeconds = nowSeconds;
		_isOnBatteryPower = isOnBatteryPower;
		_cardRecorderActive = cardRecorderActive;
		_playingWallpaperFrameRate = playingWallpaperFrameRate;
		_wallpaperAction = wallpaperAction;
		_isRecording = isRecording;
		_ownShotActive = ownShotActive;
		_isFlyoutOnMonitor = isFlyoutOnMonitor;
		_resetTaskbarOverlays = resetTaskbarOverlays;
		_syncScreenshotKeyHook = syncScreenshotKeyHook;
		_publishScreenshotHookState = publishScreenshotHookState;
		_runCaptureJob = runCaptureJob;
		_setPhoneShareGlassEffect = setPhoneShareGlassEffect;
		_lowEndHardware = lowEndHardware;
		_visibleDesktopWidgets = visibleDesktopWidgets;
		_taskbarShown = taskbarShown;
		_islandMode = islandMode;
		_logMemoryGrowth = logMemoryGrowth;
		_queueSettingsEdit = queueSettingsEdit;
		_simulateDeviceLoss = simulateDeviceLoss;
		_reportSample = reportSample;
		_slowPassSample = slowPassSample;
	}

	internal bool CaptureGlassSnapshot => CaptureGlassSnapshotFlag;

	internal IslandCaptureInput CaptureInput => _captureInput;

	internal bool CaptureExclusionEnabled => _captureExclusionEnabled;

	internal (bool On, double Fps) GlassCaptureState => (_fpsCounterState.On, _fpsCounterState.Fps);

	internal void NoteCaptureRequested(CaptureKind kind, double nowSeconds)
	{
		_lastCaptureKind = kind;
		_captureRequestedAt = nowSeconds;
	}

	internal LoopDiagnosticsTracker StartLoopDiagnostics(double nowSeconds) =>
		new LoopDiagnosticsTracker(nowSeconds, _nowSeconds, _logMemoryGrowth, _queueSettingsEdit, _simulateDeviceLoss, _reportSample, _slowPassSample);

	private bool ShouldCaptureIslandGlass() =>
		ThemePalette.UsesGlassBlur(_settings().Surface) && !_cardRecorderActive();

	internal void DetectOverlayModules(double nowSeconds)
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

	internal double GetMotionFrameStepIntervalSeconds() =>
		GetMotionFrameStepIntervalSeconds(_isOnBatteryPower(), _playingWallpaperFrameRate());

	private double GetMotionFrameStepIntervalSeconds(bool onBattery, double playingWallpaperFrameRate)
	{
		int targetFps = _settings().Motion switch
		{
			"fluid" => 45,
			"saver" => 12,
			_ => onBattery ? 15 : 30
		};
		return PerformanceBudget.ClampStepInterval(targetFps, _settings().Motion, onBattery,
			_lowEndHardware, playingWallpaperFrameRate);
	}

	internal void UpdatePerformanceBudget()
	{
		bool captureGlass = ShouldCaptureIslandGlass();
		bool freezeGlass = captureGlass && CaptureGlassSnapshot && _nowSeconds() > 8;
		bool onBattery = _isOnBatteryPower();
		double playingWallpaperFrameRate = _playingWallpaperFrameRate();
		double motionStepInterval = GetMotionFrameStepIntervalSeconds(onBattery, playingWallpaperFrameRate);
		ScreenCaptureService.QualityScale = PerformanceBudget.GetQualityScale(_lowEndHardware, _settings().Motion, onBattery);
		WallpaperFrameService.FrameIntervalMs = PerformanceBudget.GetFrameCap(_settings().Motion, onBattery, _lowEndHardware);
		ScreenCaptureService.WallpaperFrameIntervalMs = PerformanceBudget.GetTargetFrameRate(_settings().Motion, onBattery, _lowEndHardware, playingWallpaperFrameRate);
		bool cardShowing = false;
		bool atRest = true;
		foreach (IslandWindow window in _islandWindows())
		{
			window.UpdateGlassCapture(captureGlass, motionStepInterval, freezeGlass, _settings().Motion, onBattery);
			bool flyoutOnMonitor = _isFlyoutOnMonitor(window);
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
			_setPhoneShareGlassEffect(captureSettings.On, captureSettings.Fps);
		}

		bool snapshotSettled = CaptureGlassSnapshot && _nowSeconds() > 10;
		if (WindowCaptureService.SetGlassInRecordingsEnabled(_settings().GlassInRecordings && BorderlessCapturePermission.IsAccessGranted()))
		{
			AppLogger.Log(WindowCaptureService.IsWindowCaptureEnabled() ? "Glass: now in screenshots and recordings (window capture)" : "Glass: reads the screen again");
			UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
			_resetTaskbarOverlays();
		}
		if (CaptureExclusionState.SetHideFromCaptures(_settings().HideFromCaptures))
		{
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
			_resetTaskbarOverlays();
		}

		bool includeInScreenshot = _syncScreenshotKeyHook(captureGlass);
		var input = new IslandCaptureInput(
			HideChosen: _settings().HideFromCaptures,
			GlassReadsScreen: captureGlass && !snapshotSettled && !WindowCaptureService.IsWindowCaptureEnabled(),
			OwnShotActive: _ownShotActive(),
			OwnRecording: _isRecording(),
			CardShowing: cardShowing,
			AtRest: atRest,
			Now: _nowSeconds());
		_captureState = IslandCapturePolicy.UpdateCaptureState(_captureState, in input);
		_captureInput = input;
		bool excludeFromCapture = IslandCapturePolicy.ShouldExcludeFromCapture(_captureState, in input) && !includeInScreenshot;
		if (excludeFromCapture != _captureExclusionEnabled)
		{
			_captureExclusionEnabled = excludeFromCapture;
			foreach (IslandWindow window in _islandWindows())
				window.SetExcludedFromCapture(excludeFromCapture);
		}
		_publishScreenshotHookState();
		if (_lastCaptureKind is { } captureKind && IslandCapturePolicy.CanProceedWithCapture(_captureState, in input, _captureRequestedAt))
		{
			_lastCaptureKind = null;
			_runCaptureJob(captureKind, input);
		}
	}

	internal void LogPerformanceDiagnostics(double nowSeconds)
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
		int visibleWidgets = _visibleDesktopWidgets();
		AppLogger.Log($"mem: {privateWorkingSetMb:0} MB private, {BytesToMegabytes(GC.GetTotalMemory(forceFullCollection: false)):0} MB managed; wallpaper {_wallpaperAction()}, " +
			$"widget follow {(WallpaperFrameService.IsCaptureRunning() ? "reading" : "off")}, widgets in view {visibleWidgets}, " +
			$"bar {(_taskbarShown() ? "shown" : "hidden")}, island {_islandMode()}, " +
			$"window feeds {WindowCaptureService.GetActiveSessionCount()}" + deltas);
	}

	private static double BytesToMegabytes(long bytes)
	{
		return (double)bytes / 1048576.0;
	}
}
