using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using Glimbar.Windowing;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice.DXGI;
using Vortice.Direct3D12;

namespace Glimbar.Platform.Graphics;

public sealed partial class D3D12CompositionRenderer
{
	private static readonly double MillisecondsPerTick = 1000.0 / (double)Stopwatch.Frequency;

	public void RenderOffscreen(Action<SKCanvas> draw)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (_needsFrameRecovery || IsDeviceLost())
		{
			return;
		}
		ID3D12Resource? backBuffer = _backBuffers[0];
		if (backBuffer is null)
		{
			return;
		}
		var texture = Device.CreateCommittedResource<ID3D12Resource>(new HeapProperties(HeapType.Default), HeapFlags.None, backBuffer.Description, ResourceStates.RenderTarget);
		GRVorticeD3DTextureResourceInfo? info = null;
		GRBackendRenderTarget? renderTarget = null;
		SKSurface? surface = null;
		ulong target = 0;
		bool pending = false;
		try
		{
			info = new GRVorticeD3DTextureResourceInfo
			{
				Resource = texture,
				ResourceState = ResourceStates.RenderTarget,
				Format = _swapChainFormat,
				LevelCount = 1u,
				SampleCount = 1u
			};
			renderTarget = new GRBackendRenderTarget(Width, Height, info);
			surface = CreateSurface(renderTarget, DisplayPixelGeometry.Current);
			pending = true;
			surface.Canvas.Clear(SKColors.Transparent);
			draw(surface.Canvas);
			target = Timeline.SubmitAndSignal();
			WaitForFenceOrThrow(target, FenceTimeoutMs);
			SkiaContext.CheckAsyncWorkCompletion();
			pending = false;
		}
		finally
		{
			if (pending) GraphicsDevice.DeferUntilGpuIdle(Release, target);
			else Release();
		}

		void Release()
		{
			surface?.Dispose();
			renderTarget?.Dispose();
			info?.Dispose();
			texture.Dispose();
		}
	}

	public void SetResourceCacheLimit(long bytes)
	{
		if (!_disposed && !IsDeviceLost())
		{
			SkiaContext.SetResourceCacheLimit(bytes);
		}
	}

	public void RenderFrame(Action<SKCanvas> draw, Action? afterPresent = null)
	{
		ThrowIfNotReady();
		try
		{
			uint remaining = FenceTimeoutMs;
			if (_needsFrameRecovery)
			{
				Result reason = Device.DeviceRemovedReason;
				if (reason.Failure) throw new InvalidOperationException($"The graphics device was lost ({reason}).");
				remaining = RebuildBuffers(Width, Height);
				PlatformLog.Log("Recovered the frame pipeline after a failed frame.");
			}
			DrawAndPresent(draw, afterPresent, remaining);
		}
		catch (Exception)
		{
			if (IsDeviceLost())
			{
				PlatformLog.Log("Frame failed with the device lost (" + (_initialized ? Device.DeviceRemovedReason.ToString() : "pipeline let go") + ").");
			}
			throw;
		}
	}

	private void DumpMemoryStatistics(string reason)
	{
		Func<string, bool>? shouldDump = ShouldDumpMemory;
		if (shouldDump == null || !shouldDump(reason))
		{
			return;
		}
		try
		{
			using SkiaTraceMemoryDump dump = new SkiaTraceMemoryDump();
			SkiaContext.DumpMemoryStatistics(dump);
			SkiaContext.GetResourceCacheUsage(out var maxResources, out var maxResourceBytes);
			PlatformLog.Log($"mem jump: in a frame of {Width}x{Height}, frame {_frameIndex}");
			double totalBytes = dump.Allocations.Sum(item => (double)item.Bytes);
			PlatformLog.Log($"mem jump: Skia holds {maxResources} things, {maxResourceBytes / 1048576.0:0.0} MB in its cache; {dump.Allocations.Count} sized, {totalBytes / 1048576.0:0.0} MB in all");
			foreach (var (name, bytes) in dump.Allocations.OrderByDescending(item => item.Bytes).Take(12))
			{
				PlatformLog.Log($"mem jump:   {bytes / 1048576.0:0.00} MB {name} {dump.Labels.GetValueOrDefault(name, "")}");
			}
		}
		catch (Exception exception)
		{
			PlatformLog.Log("mem jump: no dump: " + exception.Message);
		}
	}

	private void DrawAndPresent(Action<SKCanvas> draw, Action? afterPresent, uint remaining)
	{
		_frameIndex++;
		LastFrameSkipped = false;
		var chain = _swapChain3 ?? throw new InvalidOperationException("Back buffer chain unavailable.");
		if (SkipBusyFrames)
		{
			int currentBackBufferIndex = (int)chain.CurrentBackBufferIndex;
			if (!Timeline.IsComplete(_bufferFences[currentBackBufferIndex]))
			{
				LastFrameSkipped = true;
				FrameWorkMs = PresentMs = FlushMs = RecordMs = GpuWaitMs = FramePacingMs = 0;
				return;
			}
		}
		long started = Stopwatch.GetTimestamp();
		if (FramePacingEnabled && _frameLatencyWaitable != 0 && remaining > 0)
		{
			uint limit = Math.Min(remaining, SkipBusyFrames ? SkipBusyFrameLatencyWaitMs : FrameLatencyWaitMs);
			if (Win32NativeApi.WaitForSingleObject(_frameLatencyWaitable, limit) == uint.MaxValue)
				throw new Win32Exception();
			remaining = (uint)Math.Max(0, remaining - (Stopwatch.GetTimestamp() - started) * MillisecondsPerTick);
		}
		int bufferIndex = (int)chain.CurrentBackBufferIndex;
		long paced = Stopwatch.GetTimestamp();
		FramePacingMs = (double)(paced - started) * MillisecondsPerTick;
		remaining = WaitForFenceOrThrow(_bufferFences[bufferIndex], remaining);
		DumpMemoryStatistics("a frame's wait");
		long fenceReady = Stopwatch.GetTimestamp();
		ID3D12Resource backBuffer = _backBuffers[bufferIndex] ?? throw new InvalidOperationException("Back buffer missing.");
		// Until Common and a valid marker are both recorded, even a draw timeout needs a rebuild.
		_needsFrameRecovery = true;
		GetAllocator(bufferIndex).Reset();
		TransitionResource(bufferIndex, backBuffer, ResourceStates.Common, ResourceStates.RenderTarget);
		SKSurface surface = GetOrCreateSurface(bufferIndex, backBuffer);
		DumpMemoryStatistics("a frame's surface");
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		draw(canvas);
		DumpMemoryStatistics("a frame's drawing");
		long drawn = Stopwatch.GetTimestamp();
		SkiaContext.Flush();
		DumpMemoryStatistics("a frame's flush");
		SkiaContext.Submit();
		DumpMemoryStatistics("a frame's submit");
		long submitted = Stopwatch.GetTimestamp();
		TransitionResource(bufferIndex, backBuffer, ResourceStates.RenderTarget, ResourceStates.Common);
		if (afterPresent != null)
		{
			_bufferFences[bufferIndex] = Timeline.Signal();
			_needsFrameRecovery = false;
			WaitForFenceOrThrow(_bufferFences[bufferIndex], remaining);
		}
		DumpMemoryStatistics("a frame's wait for the card");
		_needsFrameRecovery = true;
		SwapChain.Present((uint)Math.Clamp(SyncInterval, 1, 4), PresentFlags.None).CheckError();
		GraphicsDevice.MarkFramePresented();
		DumpMemoryStatistics("a frame's present");
		_bufferFences[bufferIndex] = Timeline.Signal();
		_needsFrameRecovery = false;
		afterPresent?.Invoke();
		DumpMemoryStatistics("a frame's window move");
		long presented = Stopwatch.GetTimestamp();
		LastPresentationTimestamp = presented;
		GpuWaitMs = (double)(fenceReady - paced) * MillisecondsPerTick;
		RecordMs = (double)(drawn - fenceReady) * MillisecondsPerTick;
		FlushMs = (double)(submitted - drawn) * MillisecondsPerTick;
		PresentMs = (double)(presented - submitted) * MillisecondsPerTick;
		// A resize explicitly drains the GPU and moves the HWND; neither is recurring draw work.
		FrameWorkMs = GpuWaitMs + RecordMs + FlushMs + (afterPresent is null ? PresentMs : 0);
	}

	private uint WaitForFenceOrThrow(ulong fenceValue, uint remaining)
	{
		long started = Environment.TickCount64;
		if (!Timeline.Wait(fenceValue, remaining))
		{
			throw new TimeoutException("The GPU did not finish a frame in " + FenceTimeoutMs + " ms.");
		}
		return (uint)Math.Max(0, remaining - (Environment.TickCount64 - started));
	}
}
