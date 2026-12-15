using System;
using System.Collections.Generic;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

public sealed partial class D3D12CompositionRenderer
{
	public void Dispose()
	{
		lock (_disposeLock)
		{
			if (_disposed) return;
			_disposed = true;
		}
		ReleasePipeline();
	}

	private void ReleasePipeline()
	{
		_initialized = false;
		var device = _device;
		ulong target = 0;
		bool defer = device != null && (!device.IsOwnerThread ||
			!device.Timeline.TryWaitForIdle(ReleaseTimeoutMs, out target) || D3D12GraphicsDevice.IsDelayedReleaseTestEnabled());
		if (_parent is { _initialized: true, _compositionVisual: { } parentVisual, _compositionDevice: { } parentDevice }
			&& _compositionVisual is not null)
		{
			parentVisual.RemoveVisual(_compositionVisual);
			parentDevice.Commit();
		}
		_compositionVisual?.Dispose();
		_compositionVisual = null;
		_compositionTarget?.Dispose();
		_compositionTarget = null;
		_compositionDevice?.Dispose();
		_compositionDevice = null;
		if (_frameLatencyWaitable != 0)
		{
			Win32NativeApi.CloseHandle(_frameLatencyWaitable);
		}
		_frameLatencyWaitable = 0;
		if (defer && device is not null)
		{
			DeferResourceRelease(device, target);
		}
		else
		{
			ReleaseResourcesNow();
		}
		device?.ReleaseHost(defer);
		_device = null;
		_commandList = null;
		Array.Clear(_commandAllocators);
		_swapChain = null;
		_swapChain2 = null;
		_swapChain3 = null;
		Array.Clear(_bufferFences);
		_needsFrameRecovery = false;
	}

	private void ReleaseResourcesNow()
	{
		ReleasePerFrameResources();
		_swapChain3?.Dispose();
		_swapChain2?.Dispose();
		_swapChain?.Dispose();
		_commandList?.Dispose();
		foreach (var allocator in _commandAllocators)
		{
			allocator?.Dispose();
		}
	}

	private void DeferResourceRelease(D3D12GraphicsDevice device, ulong target)
	{
		// Capture the old pipeline. A retry can populate these slots before the fence completes.
		var pending = new List<IDisposable?>();
		for (int index = 0; index < BufferCount; index++)
		{
			pending.Add(_surfaces[index]);
			pending.Add(_pixelGeometrySurfaces[index]);
			pending.Add(_renderTargets[index]);
			pending.Add(_textureResourceInfos[index]);
			pending.Add(_backBuffers[index]);
			_surfaces[index] = null;
			_pixelGeometrySurfaces[index] = null;
			_renderTargets[index] = null;
			_textureResourceInfos[index] = null;
			_backBuffers[index] = null;
		}
		pending.Add(_swapChain3);
		pending.Add(_swapChain2);
		pending.Add(_swapChain);
		pending.Add(_commandList);
		pending.AddRange(_commandAllocators);
		device.DeferUntilGpuIdle(() =>
		{
			foreach (var resource in pending)
			{
				resource?.Dispose();
			}
		}, target);
	}
}
