using System;
using SharpGen.Runtime;
using Vortice.DXGI;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void TickGraphicsAdapterWatcher(double nowSeconds)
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
		foreach (TaskbarOverlayController overlay in GetTaskbarOverlays())
		{
			overlay.CheckForAdapterChange();
		}
		_ringController?.CheckForAdapterChange();
	}

	private void RequestGraphicsAdapterRecheck()
	{
		_adapterRecheckRequested = true;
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
}
