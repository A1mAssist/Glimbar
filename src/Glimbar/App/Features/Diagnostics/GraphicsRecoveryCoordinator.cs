using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Lifecycle;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Wallpaper;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using SharpGen.Runtime;
using Vortice.DXGI;

namespace Glimbar.App.Features.Diagnostics;

internal sealed class GraphicsRecoveryCoordinator : IDisposable
{
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly MemoryCoordinator _memory;
	private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly AltTabRingCoordinator _altTabRing;
	private readonly StallRescuePolicy _stallRescuePolicy = new StallRescuePolicy(RestartHandoffService.RestartCount);
	private readonly HoverRepeatGate _hoverRepeatGate = new HoverRepeatGate();
	private WallpaperCoordinator _wallpaper = null!;
	private LifecycleCoordinator _lifecycle = null!;

	private int _lastStallCount;
	private Action? _deviceCreationHandler;
	private bool _simulatedAdapterChange;
	private double _nextAdapterCheckAt;
	private bool _adapterRecheckRequested;
	private IDXGIFactory1? _dxgiFactory;
	private bool _adapterWatcherUnavailable;
	private int _index;
	private double _lastAdapterWarningAt = double.NegativeInfinity;

	internal GraphicsRecoveryCoordinator(
		IReadOnlyList<IslandWindow> islandWindows,
		Stopwatch uptimeStopwatch,
		MemoryCoordinator memory,
		TaskbarOverlayCoordinator taskbarOverlays,
		AltTabRingCoordinator altTabRing)
	{
		_islandWindows = islandWindows;
		_uptimeStopwatch = uptimeStopwatch;
		_memory = memory;
		_taskbarOverlays = taskbarOverlays;
		_altTabRing = altTabRing;
	}

	internal void AttachCollaborators(WallpaperCoordinator wallpaper, LifecycleCoordinator lifecycle)
	{
		_wallpaper = wallpaper;
		_lifecycle = lifecycle;
	}

	internal void ArmRepeat(double nowSeconds) => _hoverRepeatGate.ArmRepeat(nowSeconds);

	internal void RequestGraphicsAdapterRecheck()
	{
		_adapterRecheckRequested = true;
	}

	internal void TickGraphicsAdapterWatcher(double nowSeconds)
	{
		if (nowSeconds < _nextAdapterCheckAt)
		{
			return;
		}
		_nextAdapterCheckAt = nowSeconds + 2.0;
		D3D12GraphicsDevice.ReleaseCompletedWork();
		if (D3D12CompositionRenderer.TestAdapterMove && nowSeconds > 15.0 && !_simulatedAdapterChange)
		{
			_simulatedAdapterChange = (_adapterRecheckRequested = true);
		}
		bool adapterChanged = RefreshGraphicsAdapterList();
		if (!adapterChanged && !_adapterRecheckRequested)
		{
			return;
		}
		_adapterRecheckRequested = false;
		_hoverRepeatGate.ArmRepeat(nowSeconds);
		if (adapterChanged)
		{
			_index++;
			if (nowSeconds - _lastAdapterWarningAt >= 60.0)
			{
				_lastAdapterWarningAt = nowSeconds;
				AppLogger.Log($"Graphics: Windows' list of graphics adapters changed ({_index} in this run); checking which chip each screen is on");
			}
			ScreenCaptureService.ResetCaptureBackends();
		}
		foreach (IslandWindow item in _islandWindows)
		{
			item.RefreshDisplayAdapter();
		}
		_taskbarOverlays.CheckForAdapterChange();
		_altTabRing.CheckForAdapterChange();
	}

	internal void TickStallRescue(double nowSeconds)
	{
		IslandWindow island = _islandWindows[0];
		int attempts = island.DeviceRecoveryAttempts;
		if (!island.HasUnexpectedDeviceError)
		{
			if (_lastStallCount != 0)
			{
				_stallRescuePolicy.ClearStall();
			}
			_lastStallCount = 0;
		}
		else
		{
			if (attempts == _lastStallCount)
			{
				return;
			}
			_lastStallCount = attempts;
			bool fullscreen = _islandWindows.Any((IslandWindow islandWindow) => islandWindow.IsFullscreenOrGame || islandWindow.CurrentOcclusion == Occlusion.Fullscreen);
			switch (_stallRescuePolicy.NextStep(nowSeconds, D3D12CompositionRenderer.IsSoftwareRenderingForced() || island.CompositionRenderer.UsesSoftwareAdapter, fullscreen))
			{
				case RescueStep.Processor:
					{
						D3D12CompositionRenderer.SetSoftwareRenderingForced(true);
						AppLogger.Log($"Island rescue: the graphics card has refused to let it draw for {_stallRescuePolicy.ElapsedSeconds(nowSeconds):0} s; the processor draws for the rest of this run");
						break;
					}
				case RescueStep.Restart:
					{
						AppLogger.Log($"Island rescue: refused for {_stallRescuePolicy.ElapsedSeconds(nowSeconds):0} s, by the processor's drawing too; Glimbar starts itself again (time {RestartHandoffService.RestartCount + 1} of {StallRescuePolicy.MaximumRescueAttempts})");
						AppLogger.Flush();
						if (RestartHandoffService.TryStartReplacementInstance())
						{
							_lifecycle.RequestShutdown("it started itself again to bring the island back (island rescue)");
						}
						break;
					}
			}
		}
	}

	internal void HookGraphicsDeviceStall()
	{
		int renderThreadId = Environment.CurrentManagedThreadId;
		_deviceCreationHandler = () =>
		{
			if (Environment.CurrentManagedThreadId == renderThreadId && _hoverRepeatGate.TryConsumeRepeat(_uptimeStopwatch.Elapsed.TotalSeconds, IsWallpaperActionPlay()))
			{
				_memory.TrimMemoryAndLog("before a new graphics device is made");
			}
		};
		D3D12GraphicsDevice.BeforeDeviceCreation = _deviceCreationHandler;
	}

	internal void CheckStallAndMemory(double nowSeconds)
	{
		if (_hoverRepeatGate.HasQueuedRepeat && D3D12GraphicsDevice.HasCurrentDevicePresented() && _hoverRepeatGate.CompleteRepeat(IsWallpaperActionPlay()))
		{
			_memory.TrimMemoryAndLog("the new graphics device has drawn");
		}
		_memory.LogMemoryFootprint(nowSeconds);
	}

	private bool IsWallpaperActionPlay()
	{
		return _wallpaper.IsPlaying;
	}

	private bool RefreshGraphicsAdapterList()
	{
		if (_adapterWatcherUnavailable)
		{
			return false;
		}
		try
		{
			if (_dxgiFactory is not null && (bool)_dxgiFactory.IsCurrent)
			{
				return false;
			}
			bool factoryMissing = _dxgiFactory is null;
			_dxgiFactory?.Dispose();
			_dxgiFactory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
			return !factoryMissing;
		}
		catch (Exception exception) when (exception is SharpGenException || exception is InvalidOperationException || exception is DllNotFoundException)
		{
			_adapterWatcherUnavailable = true;
			AppLogger.Log("Graphics: the adapter list cannot be watched: " + exception.Message);
			return false;
		}
	}

	public void Dispose()
	{
		if (_deviceCreationHandler != null && D3D12GraphicsDevice.BeforeDeviceCreation == _deviceCreationHandler)
		{
			D3D12GraphicsDevice.BeforeDeviceCreation = null;
		}
		_deviceCreationHandler = null;
		_dxgiFactory?.Dispose();
		_dxgiFactory = null;
	}
}
