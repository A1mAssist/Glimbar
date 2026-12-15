using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;
using SkiaSharp;
using Vortice.DXGI;
using Vortice.Direct3D12;
using Vortice.DirectComposition;

namespace Glimbar.Platform.Graphics;

public sealed partial class D3D12CompositionRenderer
{
	private void CreateSwapChain()
	{
		SwapChainDescription1 desc = new SwapChainDescription1
		{
			Width = (uint)Width,
			Height = (uint)Height,
			Format = _swapChainFormat,
			Stereo = false,
			SampleDescription = new SampleDescription(1u, 0u),
			BufferUsage = Usage.RenderTargetOutput,
			BufferCount = 2u,
			Scaling = Scaling.Stretch,
			SwapEffect = SwapEffect.FlipSequential,
			AlphaMode = AlphaMode.Premultiplied,
			Flags = SwapChainFlags.FrameLatencyWaitableObject
		};
		var device = GraphicsDevice;
		if (device.SimulateSwapChainRefusal)
		{
			throw new COMException("Test: the swap chain is refused (DXGI_ERROR_ACCESS_DENIED).", -2005270485);
		}
		_swapChain = device.Factory.CreateSwapChainForComposition(device.CommandQueue, desc);
		_swapChain2 = _swapChain.QueryInterface<IDXGISwapChain2>();
		_swapChain3 = _swapChain.QueryInterface<IDXGISwapChain3>();
		_swapChain2.MaximumFrameLatency = 1u;
		_frameLatencyWaitable = _swapChain2.FrameLatencyWaitableObject;
		AcquireBackBuffers();
	}

	private void AcquireBackBuffers()
	{
		for (int index = 0; index < BufferCount; index++)
		{
			_backBuffers[index] = SwapChain.GetBuffer<ID3D12Resource>((uint)index);
		}
	}

	private void ReleasePerFrameResources()
	{
		for (int index = 0; index < BufferCount; index++)
		{
			_surfaces[index]?.Dispose();
			_surfaces[index] = null;
			_pixelGeometrySurfaces[index]?.Dispose();
			_pixelGeometrySurfaces[index] = null;
			_renderTargets[index]?.Dispose();
			_renderTargets[index] = null;
			_textureResourceInfos[index]?.Dispose();
			_textureResourceInfos[index] = null;
			_backBuffers[index]?.Dispose();
			_backBuffers[index] = null;
		}
	}

	private SKSurface GetOrCreateSurface(int bufferIndex, ID3D12Resource resource)
	{
		var geometry = UseDisplayPixelGeometry ? DisplayPixelGeometry.Current : SKPixelGeometry.Unknown;
		if (geometry == SKPixelGeometry.Unknown)
		{
			return _surfaces[bufferIndex] ??= CreateSurface(GetOrCreateRenderTarget(bufferIndex, resource), geometry);
		}
		var cached = _pixelGeometrySurfaces[bufferIndex];
		if (cached is not null && _surfacePixelGeometries[bufferIndex] == geometry)
		{
			return cached;
		}
		_pixelGeometrySurfaces[bufferIndex] = null;
		cached?.Dispose();
		var surface = CreateSurface(GetOrCreateRenderTarget(bufferIndex, resource), geometry);
		_surfacePixelGeometries[bufferIndex] = geometry;
		return _pixelGeometrySurfaces[bufferIndex] = surface;
	}

	private GRBackendRenderTarget GetOrCreateRenderTarget(int bufferIndex, ID3D12Resource resource)
	{
		GRBackendRenderTarget? cachedTarget = _renderTargets[bufferIndex];
		if (cachedTarget != null)
		{
			return cachedTarget;
		}
		GRVorticeD3DTextureResourceInfo textureInfo = new GRVorticeD3DTextureResourceInfo
		{
			Resource = resource,
			ResourceState = ResourceStates.RenderTarget,
			Format = _swapChainFormat,
			LevelCount = 1u,
			SampleCount = 1u
		};
		_textureResourceInfos[bufferIndex] = textureInfo;
		return _renderTargets[bufferIndex] = new GRBackendRenderTarget(Width, Height, textureInfo);
	}

	private SKSurface CreateSurface(GRBackendRenderTarget renderTarget, SKPixelGeometry pixelGeometry)
	{
		using var properties = new SKSurfaceProperties(pixelGeometry);
		return SKSurface.Create(SkiaContext, renderTarget, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888, properties) ?? throw new InvalidOperationException("SKSurface.Create returned null.");
	}

	private void CreateCommandResources()
	{
		_commandList?.Dispose();
		_commandList = null;
		for (int index = 0; index < BufferCount; index++)
		{
			_commandAllocators[index]?.Dispose();
			_commandAllocators[index] = null;
			_commandAllocators[index] = Device.CreateCommandAllocator(CommandListType.Direct);
		}
		_commandList = Device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, GetAllocator(0));
		_commandList.Close();
	}

	private void TransitionResource(int bufferIndex, ID3D12Resource resource, ResourceStates before, ResourceStates after)
	{
		var commands = _commandList ?? throw new InvalidOperationException("Command list unavailable.");
		commands.Reset(GetAllocator(bufferIndex));
		commands.ResourceBarrierTransition(resource, before, after);
		commands.Close();
		GraphicsDevice.CommandQueue.ExecuteCommandList(commands);
	}

	public IDCompositionDesktopDevice IDCompositionDesktopDevice
	{
		get
		{
			ThrowIfNotReady();
			return _compositionDevice ?? throw new InvalidOperationException("Composition device unavailable.");
		}
	}

	public IDCompositionVisual2 IDCompositionVisual2
	{
		get
		{
			ThrowIfNotReady();
			return _compositionVisual ?? throw new InvalidOperationException("Composition visual unavailable.");
		}
	}

	public void CommitComposition()
	{
		IDCompositionDesktopDevice.Commit().CheckError();
	}

	public void InitializeChild(D3D12CompositionRenderer parent, int width, int height)
	{
		parent.ThrowIfNotReady();
		_parent = parent;
		Initialize(parent._targetHwnd, width, height);
	}

	private void AttachToCompositionTarget(nint hwnd)
	{
		D3D12CompositionRenderer? parentRenderer = _parent;
		if (parentRenderer != null)
		{
			_compositionDevice = parentRenderer.IDCompositionDesktopDevice.QueryInterface<IDCompositionDesktopDevice>();
			_compositionVisual = _compositionDevice.CreateVisual();
			_compositionVisual.SetContent(SwapChain).CheckError();
			parentRenderer.IDCompositionVisual2.AddVisual(_compositionVisual, true, null).CheckError();
			_compositionDevice.Commit().CheckError();
		}
		else
		{
			Marshal.ThrowExceptionForHR(Win32NativeApi.DCompositionCreateDevice2(0, typeof(IDCompositionDesktopDevice).GUID, out var compositionDevicePtr));
			_compositionDevice = new IDCompositionDesktopDevice(compositionDevicePtr);
			_compositionDevice.CreateTargetForHwnd(hwnd, true, out _compositionTarget).CheckError();
			_compositionVisual = _compositionDevice.CreateVisual();
			_compositionVisual.SetContent(SwapChain).CheckError();
			_compositionTarget.SetRoot(_compositionVisual).CheckError();
			_compositionDevice.Commit().CheckError();
		}
	}
}
