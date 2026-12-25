using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Runtime;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class MemoryCoordinator : IDisposable
{
	private const double IdleTrimIntervalSeconds = 120;
	private const long MemoryGrowthThresholdBytes = 16 * 1024 * 1024;
	private static readonly bool TrackMemoryGrowth = ProcessMemoryReader.DebugEnabled;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly TaskbarLayoutCoordinator _taskbarLayout;
	private readonly bool _traceRenderLoop;
	private readonly FootprintLogThrottle _footprintLogThrottle = new FootprintLogThrottle();
	private DisplayCoordinator _display = null!;
	private CardWarmUpCoordinator _cardWarmUp = null!;
	private WallpaperCoordinator _wallpaper = null!;

	private volatile bool _settingsCleanupPending;
	private double _nextPressureCheckAt = 14.0;
	private double _lastTrimAt = double.NegativeInfinity;
	private double _lastInteractionAt;
	private long _lastProcessMemoryBytes;
	private Func<string, bool>? _memoryDumpHandler;

	internal MemoryCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		IReadOnlyList<IslandWindow> islandWindows,
		TaskbarLayoutCoordinator taskbarLayout,
		bool traceRenderLoop)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_islandWindows = islandWindows;
		_taskbarLayout = taskbarLayout;
		_traceRenderLoop = traceRenderLoop;
	}

	internal void AttachCollaborators(DisplayCoordinator display, CardWarmUpCoordinator cardWarmUp, WallpaperCoordinator wallpaper)
	{
		_display = display;
		_cardWarmUp = cardWarmUp;
		_wallpaper = wallpaper;
	}

	internal double QuietSeconds(double nowSeconds) => nowSeconds - _lastInteractionAt;

	internal void MarkInteraction(double nowSeconds) => _lastInteractionAt = nowSeconds;

	internal void NotifySettingsWindowReleased()
	{
		_settingsCleanupPending = true;
		_display.InvalidateIsland();
	}

	internal void TickMemoryMaintenance(bool userActive)
	{
		double nowSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (userActive || (!_settingsCleanupPending && nowSeconds < _nextPressureCheckAt)
			|| nowSeconds - _lastInteractionAt < 5 || _cardWarmUp.IsActive(nowSeconds))
			return;

		// EmptyWorkingSet also evicts hot rendering pages. Idle time alone isn't memory pressure.
		_settingsCleanupPending = false;
		_nextPressureCheckAt = nowSeconds + IdleTrimIntervalSeconds;
		if (nowSeconds - Volatile.Read(ref _lastTrimAt) < IdleTrimIntervalSeconds || !ProcessMemoryReader.IsUnderPressure())
			return;

		TrimWorkingSet();
	}

	internal void TrimWorkingSet()
	{
		if (Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess()))
		{
			Volatile.Write(ref _lastTrimAt, _uptimeStopwatch.Elapsed.TotalSeconds);
			if (_traceRenderLoop) AppLogger.Log("Memory: trimmed the working set");
		}
	}

	internal bool LogMemoryGrowth(string context)
	{
		if (!TrackMemoryGrowth)
			return false;

		long currentBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
		long previousBytes = Interlocked.Exchange(ref _lastProcessMemoryBytes, currentBytes);
		long growthBytes = currentBytes - previousBytes;
		if (previousBytes <= 0 || growthBytes <= MemoryGrowthThresholdBytes)
			return false;

		AppLogger.Log($"mem jump: +{BytesToMegabytes(growthBytes):0} MB by {context} (now {BytesToMegabytes(currentBytes):0} MB)");
		return true;
	}

	internal void HookRendererMemoryDump()
	{
		if (!TrackMemoryGrowth)
			return;
		_memoryDumpHandler = message => LogMemoryGrowth($"{message} ({Environment.CurrentManagedThreadId})");
		D3D12CompositionRenderer.ShouldDumpMemory = _memoryDumpHandler;
	}

	internal void TrimMemoryAndLog(string reason)
	{
		if (!ProcessMemoryReader.IsUnderPressure()) return;
		long beforeBytes = ProcessMemoryReader.GetPrivateWorkingSetBytes();
		TrimWorkingSet();
		AppLogger.Log($"Memory: the screens changed, {reason}: {BytesToMegabytes(beforeBytes):0} MB, {BytesToMegabytes(ProcessMemoryReader.GetPrivateWorkingSetBytes()):0} MB after handing back");
	}

	internal void LogMemoryFootprint(double nowSeconds)
	{
		if (_footprintLogThrottle.ShouldLog(nowSeconds))
		{
			double megabytes = BytesToMegabytes(ProcessMemoryReader.GetPrivateWorkingSetBytes());
			if (_footprintLogThrottle.ShouldLogSpike(nowSeconds, megabytes))
			{
				AppLogger.Log($"Memory: {megabytes:0} MB, over {180.0:0} ({BytesToMegabytes(GC.GetTotalMemory(forceFullCollection: false)):0} MB of it Glimbar's own data); {_islandWindows.Count} island(s), {_taskbarLayout.GetTaskbarOverlays().Count} taskbar(s), {_settingsStore.Current.DesktopWidgets.Count} widget(s), live wallpaper {_wallpaper.LastAction}, {WindowCaptureService.GetActiveSessionCount()} window(s) behind the glass, quiet for {Math.Max(0.0, nowSeconds - _lastInteractionAt):0} s");
			}
		}
	}

	private static double BytesToMegabytes(long bytes)
	{
		return (double)bytes / 1048576.0;
	}

	public void Dispose()
	{
		if (_memoryDumpHandler != null && D3D12CompositionRenderer.ShouldDumpMemory == _memoryDumpHandler)
		{
			D3D12CompositionRenderer.ShouldDumpMemory = null;
		}
		_memoryDumpHandler = null;
	}
}
