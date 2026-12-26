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
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Settings;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using AppDirectories = Glimbar.Core.UiSupport.WellKnownPlaces.WellKnownPlacesValue;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class PerformanceDiagnosticsCoordinator
{
	private static readonly bool TraceMemory;
	private static readonly AppDirectories AppLocations;

	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly bool _lowEndHardware;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly MemoryCoordinator _memory;
  private readonly SystemStatsCoordinator _systemStats;
  private readonly FocusTimerCoordinator _focus;
  private readonly AudioCoordinator _audio;
  private readonly AltTabRingCoordinator _altTabRing;
  private readonly SettingsCoordinator _settingsCoordinator;
	// Built later in composition; diagnostics only reads them once the frame loop runs.
	private DisplayCoordinator _display = null!;
	private LiveActivityCoordinator _activity = null!;
	private CardRecorderCoordinator _cardRecorder = null!;
	private WallpaperCoordinator _wallpaper = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private CaptureCoordinator _capture = null!;
	private PhoneShareCoordinator _phoneShare = null!;
	private DesktopWidgetCoordinator _desktopWidgets = null!;

	private double _nextOverlayModuleCheckAt;
	private int _overlayModuleScanPending;
	private readonly HashSet<string> _detectedOverlayModules = new HashSet<string>();
	private (bool On, double Fps, bool Frozen) _fpsCounterState;
	private double _nextMemoryDiagnosticAt;
	private int _previousGen0Collections;
	private int _previousGen2Collections;
	private long _previousCaptureFrames;
	private bool[]? _budgetBackdropFrozen;
	private bool _budgetInitialized;
	private AppSettings? _budgetSettings;
	private bool _budgetCaptureGlass;
	private bool _budgetFreezeGlass;
	private bool _budgetOnBattery;
	private bool _budgetGlassInRecordings;
	private double _budgetWallpaperFrameRate;
	private double _budgetMotionStepInterval;

	static PerformanceDiagnosticsCoordinator()
	{
		TraceMemory = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
		AppLocations = new AppDirectories(Environment.GetFolderPath(Environment.SpecialFolder.Windows), AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
	}

	internal PerformanceDiagnosticsCoordinator(
		IReadOnlyList<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
		bool lowEndHardware,
    TaskbarOverlayCoordinator taskbarOverlays,
    MemoryCoordinator memory,
    SettingsCoordinator settingsCoordinator,
		SystemStatsCoordinator systemStats,
		FocusTimerCoordinator focus,
		AudioCoordinator audio,
		AltTabRingCoordinator altTabRing)
	{
		_islandWindows = islandWindows;
		_budgetBackdropFrozen = new bool[islandWindows.Count];
		_uptimeStopwatch = uptimeStopwatch;
		_lowEndHardware = lowEndHardware;
    _taskbarOverlays = taskbarOverlays;
    _memory = memory;
    _settingsCoordinator = settingsCoordinator;
		_systemStats = systemStats;
		_focus = focus;
		_audio = audio;
		_altTabRing = altTabRing;
	}

	internal void AttachCollaborators(
		DisplayCoordinator display,
		LiveActivityCoordinator activity,
		CardRecorderCoordinator cardRecorder,
		WallpaperCoordinator wallpaper,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		CaptureCoordinator capture,
		PhoneShareCoordinator phoneShare,
		DesktopWidgetCoordinator desktopWidgets)
	{
		_display = display;
		_activity = activity;
		_cardRecorder = cardRecorder;
		_wallpaper = wallpaper;
		_taskbarFlyouts = taskbarFlyouts;
		_capture = capture;
		_phoneShare = phoneShare;
		_desktopWidgets = desktopWidgets;
	}

	private AppSettings _settings => _settingsCoordinator.Current;

	private volatile FrameTimingLog? _frameTimings;
	internal FrameTimingLog? FrameTimings => _frameTimings;

	internal void SetFrameTimingsEnabled(bool enabled)
	{
		if (enabled) _frameTimings ??= new FrameTimingLog();
		else _frameTimings = null;
	}

	internal bool SaveFrameTimings() =>
		_frameTimings?.Save(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) == true;

	internal (bool On, double Fps) GlassCaptureState => (_fpsCounterState.On, _fpsCounterState.Fps);

	internal LoopDiagnosticsTracker StartLoopDiagnostics(double nowSeconds) =>
		new LoopDiagnosticsTracker(nowSeconds, () => _uptimeStopwatch.Elapsed.TotalSeconds, context => _memory.LogMemoryGrowth(context),
			_settingsCoordinator.Store.QueueEdit, SimulateDeviceLoss, ReportSample, SlowPassSample);

	private void SimulateDeviceLoss()
	{
		_islandWindows[0].CompositionRenderer.SimulateDeviceLoss();
		_taskbarOverlays.PrimaryOverlay?.SimulateDeviceLoss();
		foreach (TaskbarOverlayController bar in _taskbarOverlays.SecondaryOverlays)
			bar.SimulateDeviceLoss();
	}

	private LoopReportSample ReportSample()
	{
		IslandWindow window = _islandWindows[0];
		return new LoopReportSample(
			Mode: window.PanelController.Mode.ToString(),
			Panel: window.PanelController.CurrentPanel.ToString(),
			OverlayActive: window.PanelController.OverlayActive,
			PanelAnimating: window.PanelController.IsAnimating,
			RendererNeedsRedraw: window.Renderer.NeedsRedraw,
			RendererNeedsAnimationFrame: window.Renderer.NeedsAnimationFrame,
			AnimationRequester: window.Renderer.AnimationRequester,
			StatsNeeded: _systemStats.NeedsSystemStats(),
			DownloadsPolling: _activity.NeedsDownloadPolling(),
			ActiveDuration: _audio.IsCallSessionActive,
			FocusTimerRunning: _focus.IsRunning(),
			IslandHidden: window.IsHidden,
			QuietSeconds: _memory.QuietSeconds(_uptimeStopwatch.Elapsed.TotalSeconds));
	}

	private LoopSlowPassSample SlowPassSample(bool island, bool bar, bool ring)
	{
		IslandWindow window = _islandWindows[0];
		return new LoopSlowPassSample(
			IslandFrameTimings: island ? window.CompositionRenderer.DescribeFrameTimings() : "no frame",
			TaskbarFrameTimings: bar ? _taskbarOverlays.PrimaryOverlay?.FrameTimings ?? "" : "no frame",
			AltTabFrameTimings: ring ? _altTabRing.FrameTimings : "no frame",
			Panel: window.PanelController.CurrentPanel.ToString(),
			Mode: window.PanelController.Mode.ToString());
	}

	private bool ShouldCaptureIslandGlass() =>
		ThemePalette.UsesGlassBlur(_settings.Surface) && !GlassBackdropUnderlay.IsSupported && !_cardRecorder.Active;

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
		GetMotionFrameStepIntervalSeconds(_display.IsOnBatteryPower(), _wallpaper.PlayingFrameRate);

	private double GetMotionFrameStepIntervalSeconds(bool onBattery, double playingWallpaperFrameRate)
	{
		int targetFps = _settings.Motion switch
		{
			"fluid" => 45,
			"saver" => 12,
			_ => onBattery ? 15 : 30
		};
		return PerformanceBudget.ClampStepInterval(targetFps, _settings.Motion, onBattery,
			_lowEndHardware, playingWallpaperFrameRate);
	}

	internal void UpdatePerformanceBudget()
	{
		AppSettings settings = _settings;
		bool captureGlass = ShouldCaptureIslandGlass();
		bool freezeGlass = captureGlass && CaptureCoordinator.CaptureGlassSnapshot && _uptimeStopwatch.Elapsed.TotalSeconds > 8;
		bool onBattery = _display.IsOnBatteryPower();
		double playingWallpaperFrameRate = _wallpaper.PlayingFrameRate;
		double motionStepInterval = GetMotionFrameStepIntervalSeconds(onBattery, playingWallpaperFrameRate);
		bool cardShowing = false;
		bool atRest = true;
		bool captureChanged = false;
		bool backdropChanged = !_budgetInitialized || _budgetBackdropFrozen is null || _budgetBackdropFrozen.Length != _islandWindows.Count;
		bool hasPrimaryOverlay = _taskbarOverlays.PrimaryOverlay is not null;
		for (int index = 0; index < _islandWindows.Count; index++)
		{
			IslandWindow window = _islandWindows[index];
			captureChanged |= window.GlassCaptureWanted != captureGlass;
			bool flyoutOnMonitor = hasPrimaryOverlay && _taskbarFlyouts.IsFlyoutOnMonitor(window.Monitor.Bounds);
			if (_budgetBackdropFrozen is null || index >= _budgetBackdropFrozen.Length || _budgetBackdropFrozen[index] != flyoutOnMonitor)
				backdropChanged = true;
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.Expansion > 0.01f))
				cardShowing = true;
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsAnimating))
				atRest = false;
		}

		bool glassInputsChanged = !_budgetInitialized || captureChanged || !ReferenceEquals(_budgetSettings, settings)
			|| _budgetCaptureGlass != captureGlass || _budgetFreezeGlass != freezeGlass
			|| _budgetOnBattery != onBattery || _budgetWallpaperFrameRate != playingWallpaperFrameRate
			|| _budgetMotionStepInterval != motionStepInterval;
		if (glassInputsChanged)
		{
			ScreenCaptureService.QualityScale = PerformanceBudget.GetQualityScale(_lowEndHardware, settings.Motion, onBattery);
			WallpaperFrameService.FrameIntervalMs = PerformanceBudget.GetFrameCap(settings.Motion, onBattery, _lowEndHardware);
			ScreenCaptureService.WallpaperFrameIntervalMs = PerformanceBudget.GetTargetFrameRate(settings.Motion, onBattery, _lowEndHardware, playingWallpaperFrameRate);
			foreach (IslandWindow window in _islandWindows)
				window.UpdateGlassCapture(captureGlass, motionStepInterval, freezeGlass, settings.Motion, onBattery);
			WindowCaptureRegion.FreezeGlass = freezeGlass;
			var captureSettings = (On: captureGlass, Fps: motionStepInterval, Frozen: freezeGlass);
			if (captureSettings != _fpsCounterState)
			{
				_fpsCounterState = captureSettings;
				_phoneShare.SetGlassEffect(captureSettings.On, captureSettings.Fps);
			}
			_budgetSettings = settings;
			_budgetCaptureGlass = captureGlass;
			_budgetFreezeGlass = freezeGlass;
			_budgetOnBattery = onBattery;
			_budgetWallpaperFrameRate = playingWallpaperFrameRate;
			_budgetMotionStepInterval = motionStepInterval;
		}
		if (backdropChanged)
		{
			_budgetBackdropFrozen ??= new bool[_islandWindows.Count];
			if (_budgetBackdropFrozen.Length != _islandWindows.Count)
				_budgetBackdropFrozen = new bool[_islandWindows.Count];
			for (int index = 0; index < _islandWindows.Count; index++)
			{
				IslandWindow window = _islandWindows[index];
				bool flyoutOnMonitor = hasPrimaryOverlay && _taskbarFlyouts.IsFlyoutOnMonitor(window.Monitor.Bounds);
				_budgetBackdropFrozen[index] = flyoutOnMonitor;
				window.SetBackdropFrozen(flyoutOnMonitor);
			}
		}

		bool snapshotSettled = CaptureCoordinator.CaptureGlassSnapshot && _uptimeStopwatch.Elapsed.TotalSeconds > 10;
		bool glassInRecordings = settings.GlassInRecordings && BorderlessCapturePermission.IsAccessGranted();
		if (!_budgetInitialized || _budgetGlassInRecordings != glassInRecordings)
		{
			_budgetGlassInRecordings = glassInRecordings;
			if (WindowCaptureService.SetGlassInRecordingsEnabled(glassInRecordings))
			{
				AppLogger.Log(WindowCaptureService.IsWindowCaptureEnabled() ? "Glass: now in screenshots and recordings (window capture)" : "Glass: reads the screen again");
				UiDispatcher.Post(CaptureExclusionState.RefreshExcludedWindowAffinities);
				UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
				_taskbarOverlays.ResetTaskbarOverlays();
			}
		}
		if (CaptureExclusionState.SetHideFromCaptures(settings.HideFromCaptures))
		{
			UiDispatcher.Post(GlimbarDrawerWindow.RefreshWindowDisplayAffinities);
			_taskbarOverlays.ResetTaskbarOverlays();
		}
		_budgetInitialized = true;

		_capture.SyncCapturePolicy(captureGlass, snapshotSettled, cardShowing, atRest, _uptimeStopwatch.Elapsed.TotalSeconds);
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
		int visibleWidgets = _settings.DesktopWidgets.Count(widget => _desktopWidgets.IsOnScreen(widget.Tile));
		bool taskbarShown = _taskbarOverlays.PrimaryOverlay is { } taskbar && !taskbar.IsHidden();
		IslandMode islandMode = _islandWindows[0].PanelController.Mode;
		AppLogger.Log($"mem: {privateWorkingSetMb:0} MB private, {BytesToMegabytes(GC.GetTotalMemory(forceFullCollection: false)):0} MB managed; wallpaper {_wallpaper.LastAction}, " +
			$"widget follow {(WallpaperFrameService.IsCaptureRunning() ? "reading" : "off")}, widgets in view {visibleWidgets}, " +
			$"bar {(taskbarShown ? "shown" : "hidden")}, island {islandMode}, " +
			$"window feeds {WindowCaptureService.GetActiveSessionCount()}" + deltas);
	}

	private static double BytesToMegabytes(long bytes)
	{
		return (double)bytes / 1048576.0;
	}
}
