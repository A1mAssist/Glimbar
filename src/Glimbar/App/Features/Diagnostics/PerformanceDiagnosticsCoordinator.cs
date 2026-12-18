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
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using AppDirectories = Glimbar.Core.UiSupport.WellKnownPlaces.WellKnownPlacesValue;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class PerformanceDiagnosticsCoordinator
{
	private static readonly bool TraceMemory;
	private static readonly AppDirectories AppLocations;

	private readonly Func<AppSettings> _settings;
	private readonly Func<IReadOnlyList<IslandWindow>> _islandWindows;
	private readonly Func<double> _nowSeconds;
	private readonly Func<bool> _isOnBatteryPower;
	private readonly Func<bool> _cardRecorderActive;
	private readonly Func<double> _playingWallpaperFrameRate;
	private readonly Func<WallpaperAction> _wallpaperAction;
	private readonly Func<IslandWindow, bool> _isFlyoutOnMonitor;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly Action<bool, bool, bool, bool, double> _syncCapturePolicy;
	private readonly Action<bool, double> _setPhoneShareGlassEffect;
	private readonly bool _lowEndHardware;
	private readonly Func<int> _visibleDesktopWidgets;
	private readonly Func<bool> _taskbarShown;
	private readonly Func<IslandMode> _islandMode;
  private readonly MemoryCoordinator _memory;
  private readonly SettingsCoordinator _settingsCoordinator;
	private readonly Action _simulateDeviceLoss;
	private readonly Func<LoopReportSample> _reportSample;
	private readonly Func<bool, bool, bool, LoopSlowPassSample> _slowPassSample;

	private double _nextOverlayModuleCheckAt;
	private int _overlayModuleScanPending;
	private readonly HashSet<string> _detectedOverlayModules = new HashSet<string>();
	private (bool On, double Fps, bool Frozen) _fpsCounterState;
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
		Func<IslandWindow, bool> isFlyoutOnMonitor,
    TaskbarOverlayCoordinator taskbarOverlays,
		Action<bool, bool, bool, bool, double> syncCapturePolicy,
		Action<bool, double> setPhoneShareGlassEffect,
		bool lowEndHardware,
		Func<int> visibleDesktopWidgets,
		Func<bool> taskbarShown,
		Func<IslandMode> islandMode,
    MemoryCoordinator memory,
    SettingsCoordinator settingsCoordinator,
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
		_isFlyoutOnMonitor = isFlyoutOnMonitor;
    _taskbarOverlays = taskbarOverlays;
		_syncCapturePolicy = syncCapturePolicy;
		_setPhoneShareGlassEffect = setPhoneShareGlassEffect;
		_lowEndHardware = lowEndHardware;
		_visibleDesktopWidgets = visibleDesktopWidgets;
		_taskbarShown = taskbarShown;
		_islandMode = islandMode;
    _memory = memory;
    _settingsCoordinator = settingsCoordinator;
		_simulateDeviceLoss = simulateDeviceLoss;
		_reportSample = reportSample;
		_slowPassSample = slowPassSample;
	}

	internal (bool On, double Fps) GlassCaptureState => (_fpsCounterState.On, _fpsCounterState.Fps);

	internal LoopDiagnosticsTracker StartLoopDiagnostics(double nowSeconds) =>
    new LoopDiagnosticsTracker(nowSeconds, _nowSeconds, context => _memory.LogMemoryGrowth(context), _settingsCoordinator.Store.QueueEdit, _simulateDeviceLoss, _reportSample, _slowPassSample);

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
		bool freezeGlass = captureGlass && CaptureCoordinator.CaptureGlassSnapshot && _nowSeconds() > 8;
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

		bool snapshotSettled = CaptureCoordinator.CaptureGlassSnapshot && _nowSeconds() > 10;
		if (WindowCaptureService.SetGlassInRecordingsEnabled(_settings().GlassInRecordings && BorderlessCapturePermission.IsAccessGranted()))
		{
			AppLogger.Log(WindowCaptureService.IsWindowCaptureEnabled() ? "Glass: now in screenshots and recordings (window capture)" : "Glass: reads the screen again");
			UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
      _taskbarOverlays.ResetTaskbarOverlays();
		}
		if (CaptureExclusionState.SetHideFromCaptures(_settings().HideFromCaptures))
		{
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
      _taskbarOverlays.ResetTaskbarOverlays();
		}

		_syncCapturePolicy(captureGlass, snapshotSettled, cardShowing, atRest, _nowSeconds());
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
