using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Security;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice.DXGI;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Vortice.DirectComposition;

namespace Glimbar.Platform.Graphics;

public sealed partial class D3D12CompositionRenderer : IDisposable
{
	private sealed class SkiaTraceMemoryDump : SKTraceMemoryDump
	{
		public readonly List<(string Name, ulong Bytes)> Allocations = new List<(string, ulong)>();

		public readonly Dictionary<string, string> Labels = new Dictionary<string, string>();

		public SkiaTraceMemoryDump()
			: base(detailedDump: true, dumpWrappedObjects: true)
		{
		}

		protected override void OnDumpNumericValue(string name, string key, string unitOrValue, ulong bytes)
		{
			if (key == "size")
			{
				Allocations.Add((name, bytes));
			}
		}

		protected override void OnDumpStringValue(string name, string key, string unitOrValue)
		{
			Labels[name] = (Labels.TryGetValue(name, out string? existingLabel) ? (existingLabel + " " + key + "=" + unitOrValue) : (key + "=" + unitOrValue));
		}
	}

	private const int BufferCount = 2;

	private static readonly Format _swapChainFormat = Format.B8G8R8A8_UNorm;

	private D3D12GraphicsDevice? _device;

	private readonly ulong[] _bufferFences = new ulong[BufferCount];

	private readonly ID3D12CommandAllocator?[] _commandAllocators = new ID3D12CommandAllocator?[BufferCount];

	private ID3D12GraphicsCommandList? _commandList;

	private IDXGISwapChain1? _swapChain;

	private IDXGISwapChain2? _swapChain2;

	private IDXGISwapChain3? _swapChain3;

	private nint _frameLatencyWaitable;

	private readonly ID3D12Resource?[] _backBuffers = new ID3D12Resource[BufferCount];

	private IDCompositionDesktopDevice? _compositionDevice;

	private IDCompositionTarget? _compositionTarget;

	private IDCompositionVisual2? _compositionVisual;

	private readonly GRVorticeD3DTextureResourceInfo?[] _textureResourceInfos = new GRVorticeD3DTextureResourceInfo[BufferCount];

	private readonly GRBackendRenderTarget?[] _renderTargets = new GRBackendRenderTarget[BufferCount];

	private readonly SKSurface?[] _surfaces = new SKSurface[BufferCount];

	private readonly SKSurface?[] _pixelGeometrySurfaces = new SKSurface[BufferCount];

	private readonly SKPixelGeometry[] _surfacePixelGeometries = new SKPixelGeometry[BufferCount];

	public bool UseDisplayPixelGeometry { get; set; }

	private readonly Lock _disposeLock = new();

	private volatile bool _disposed;

	private bool _needsFrameRecovery;

	private nint _targetHwnd;

	private bool _initialized;

	private const uint ReleaseTimeoutMs = 3000u;

	public double RecordMs { get; private set; }

	public double FlushMs { get; private set; }

	public double PresentMs { get; private set; }

	public double GpuWaitMs { get; private set; }

	public double FramePacingMs { get; private set; }

	public double FrameWorkMs { get; private set; }

	internal long LastPresentationTimestamp { get; private set; }

	public int Width { get; private set; }

	public int Height { get; private set; }

	public string AdapterName { get; private set; } = "unknown";

	public bool UsesSoftwareAdapter { get; private set; }

	private static readonly string _testGraphicsMode = Environment.GetEnvironmentVariable("GLIMBAR_TEST_GRAPHICS") ?? "";

	private static bool _forceSoftwareRendering;

	private static volatile bool _adapterFallbackAttempted;

	private static readonly HashSet<string> _failedAdapterKeys = new HashSet<string>();

	private string _currentAdapterKey = "";

	public static readonly bool TestAdapterMove = Environment.GetEnvironmentVariable("GLIMBAR_TEST_CHIP_MOVE") == "1";

	private bool _testMoveApplied;

	private static string _lastAdapterDescription = "";

	private D3D12CompositionRenderer? _parent;

	public int DeviceGeneration { get; private set; }

	public static Func<string, bool>? ShouldDumpMemory;

	private long _frameIndex;

	public uint FenceTimeoutMs
	{
		get;
		set => field = value == uint.MaxValue ? D3D12FenceTimeline.DefaultTimeoutMs : value;
	} = D3D12FenceTimeline.DefaultTimeoutMs;

	public bool FramePacingEnabled { get; set; }

	public int SyncInterval { get; set; } = 1;

	private const uint FrameLatencyWaitMs = 100u;

	private const uint SkipBusyFrameLatencyWaitMs = 34u;

	public bool SkipBusyFrames { get; set; }

	public bool LastFrameSkipped { get; private set; }

	public static string? AffectedAdapterName { get; set; }

	// The device and chain are acquired before the composition target is ready.
	private D3D12GraphicsDevice GraphicsDevice => _device ?? throw new InvalidOperationException("Graphics device unavailable.");
	private ID3D12Device2 Device => GraphicsDevice.Device;
	internal D3D12FenceTimeline Timeline => GraphicsDevice.Timeline;
	private GRContext SkiaContext => GraphicsDevice.GetSkiaContext();
	private IDXGISwapChain1 SwapChain => _swapChain ?? throw new InvalidOperationException("Swap chain unavailable.");

	private ID3D12CommandAllocator GetAllocator(int index) =>
		_commandAllocators[index] ?? throw new InvalidOperationException("Command allocator unavailable.");

	private void ThrowIfNotReady()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (!_initialized)
		{
			throw new InvalidOperationException("The graphics pipeline is not built (the device was lost and is not back yet).");
		}
	}

	public double GetTotalRenderMilliseconds()
	{
		return GpuWaitMs + RecordMs + FlushMs + PresentMs;
	}

	public string DescribeFrameTimings()
	{
		return $"pace {FramePacingMs:0.0}, gpu wait {GpuWaitMs:0.0}, record {RecordMs:0.0}, flush {FlushMs:0.0}, present {PresentMs:0.0}";
	}

	public nint FrameLatencyWaitable => _frameLatencyWaitable;

	public static bool IsSoftwareRenderingForced() => _forceSoftwareRendering;

	public static void SetSoftwareRenderingForced(bool enabled) => _forceSoftwareRendering = enabled;

	public static string? FindAffectedAdapterName()
	{
		try
		{
			using IDXGIFactory4 factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(debug: false);
			IDXGIAdapter1 adapter;
			for (uint adapterIndex = 0u; factory.EnumAdapters1(adapterIndex, out adapter).Success; adapterIndex++)
			{
				if (adapter is null)
				{
					continue;
				}
				using (adapter)
				{
					AdapterDescription1 description = adapter.Description1;
					if ((description.Flags & AdapterFlags.Software) != 0 || !GraphicsAdapterPolicy.PrefersSoftwareByDefault(description.VendorId, description.DeviceId, description.Description) || !adapter.EnumOutputs(0u, out var outputOut).Success)
					{
						continue;
					}
					outputOut?.Dispose();
					return description.Description.Trim();
				}
			}
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidOperationException or DllNotFoundException)
		{
			PlatformLog.Log("Graphics: the adapters could not be read for the RTX 50 check: " + exception.Message);
		}
		return null;
	}

	public void Initialize(nint hwnd, int width, int height)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		try
		{
			while (true)
			{
				try
				{
					CreateDeviceResources(hwnd, width, height);
				}
				catch (Exception exception) when (!UsesSoftwareAdapter && !_adapterFallbackAttempted && GraphicsAdapterSelector.IsKnownAdapterFailure(exception.HResult) && RegisterFailedAdapter(_currentAdapterKey))
				{
					ReleasePipeline();
					PlatformLog.Log($"{AdapterName} cannot run Direct3D 12 (0x{exception.HResult:X8}): trying the next graphics adapter.");
					continue;
				}
				break;
			}
			if (!UsesSoftwareAdapter)
			{
				_adapterFallbackAttempted = true;
			}
			_initialized = true;
		}
		catch (Exception initializationError)
		{
			ReleasePipeline();
			if (initializationError is GraphicsCaptureException)
			{
				throw;
			}
			throw new GraphicsCaptureException(initializationError.Message, initializationError);
		}
	}

	private static bool RegisterFailedAdapter(string adapterKey)
	{
		if (adapterKey.Length == 0)
		{
			return false;
		}
		lock (_failedAdapterKeys)
		{
			return _failedAdapterKeys.Add(adapterKey);
		}
	}

	private static bool IsFailedAdapter(string adapterKey)
	{
		lock (_failedAdapterKeys)
		{
			return _failedAdapterKeys.Contains(adapterKey);
		}
	}

	private static string FormatAdapterKey(IDXGIAdapter1 adapter)
	{
		AdapterDescription1 description = adapter.Description1;
		return $"{description.VendorId:X}:{description.DeviceId:X}:{description.SubsystemId:X}:{description.Revision:X}:{description.Description}";
	}

	private void CreateDeviceResources(nint hwnd, int width, int height)
	{
		_targetHwnd = hwnd;
		Width = Math.Max(1, width);
		Height = Math.Max(1, height);
		_currentAdapterKey = "";
		IDXGIFactory4 factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(debug: false);
		IDXGIAdapter1 adapter;
		bool isSoftware;
		try
		{
			adapter = SelectAdapter(factory, hwnd, out isSoftware);
		}
		catch
		{
			factory.Dispose();
			throw;
		}
		UsesSoftwareAdapter = isSoftware;
		AdapterName = adapter.Description1.Description;
		if (!isSoftware)
		{
			_currentAdapterKey = FormatAdapterKey(adapter);
		}
		if (_testGraphicsMode == "chipfails" && !isSoftware)
		{
			adapter.Dispose();
			factory.Dispose();
			throw new NotSupportedException("Test: the graphics chip failed.")
			{
				HResult = -2005270524
			};
		}
		_device = D3D12GraphicsDevice.Acquire(factory, adapter);
		try
		{
			CreateCommandResources();
			CreateSwapChain();
			AttachToCompositionTarget(hwnd);
		}
		catch (Exception exception)
		{
			_device.RecordBuildFailure(exception);
			throw;
		}
		_device.ResetBuildFailures();
	}

	public bool IsDeviceLost()
	{
		if (!_initialized)
		{
			return true;
		}
		if (_device != null)
		{
			return _device.IsDeviceRemoved();
		}
		return true;
	}

	public void SimulateDeviceLoss()
	{
		if (!_initialized)
		{
			return;
		}
		using ID3D12Device5? removableDevice = Device.QueryInterfaceOrNull<ID3D12Device5>();
		if (removableDevice is null)
		{
			PlatformLog.Log("Device loss cannot be simulated on this driver.");
			return;
		}
		PlatformLog.Log("Dropping the graphics device on purpose.");
		removableDevice.RemoveDevice();
	}

	public void RecreateDevice()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		nint targetWindow = _targetHwnd;
		int width = Width;
		int height = Height;
		ReleasePipeline();
		Initialize(targetWindow, width, height);
		DeviceGeneration++;
		PlatformLog.Log("The graphics device was rebuilt after it was lost.");
	}

	public void Resize(int width, int height)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		width = Math.Max(1, width);
		height = Math.Max(1, height);
		if (width == Width && height == Height)
		{
			return;
		}
		if (!_initialized)
		{
			Width = width;
			Height = height;
			return;
		}
		RebuildBuffers(width, height);
	}

	private uint RebuildBuffers(int width, int height)
	{
		uint remaining = WaitForFenceOrThrow(Timeline.SubmitAndSignal(), FenceTimeoutMs);
		try
		{
			if (_needsFrameRecovery)
			{
				CreateCommandResources();
			}
			ResizeSwapChain(width, height);
			_needsFrameRecovery = false;
			return remaining;
		}
		catch (Exception)
		{
			PlatformLog.Log("Rebuilding the swap chain failed; releasing the graphics pipeline.");
			ReleasePipeline();
			throw;
		}
	}

	private void ResizeSwapChain(int width, int height)
	{
		DumpMemoryStatistics("before a resize");
		if (ShouldDumpMemory != null)
		{
			PlatformLog.Log($"mem jump: (a host's buffers go from {Width}x{Height} to {width}x{height})");
		}
		// Our fence has completed. Let Skia drop its submitted command buffers before DXGI resizes.
		SkiaContext.CheckAsyncWorkCompletion();
		ReleasePerFrameResources();
		Array.Clear(_bufferFences);
		Width = width;
		Height = height;
		Result resizeResult = SwapChain.ResizeBuffers(2u, (uint)width, (uint)height, _swapChainFormat, SwapChainFlags.FrameLatencyWaitableObject);
		if (resizeResult.Failure)
		{
			PlatformLog.Log($"ResizeBuffers refused ({resizeResult}); recreating the swapchain");
			if (_frameLatencyWaitable != 0)
			{
				Win32NativeApi.CloseHandle(_frameLatencyWaitable);
			}
			_frameLatencyWaitable = 0;
			_swapChain3?.Dispose();
			_swapChain3 = null;
			_swapChain2?.Dispose();
			_swapChain2 = null;
			_swapChain?.Dispose();
			_swapChain = null;
			CreateSwapChain();
			IDCompositionVisual2.SetContent(SwapChain).CheckError();
			IDCompositionDesktopDevice.Commit().CheckError();
		}
		else
		{
			AcquireBackBuffers();
		}
	}

	public IReadOnlyList<string> GetDebugMessages()
	{
		ID3D12InfoQueue? debugQueue = _device?.DebugQueue;
		if (debugQueue is null)
		{
			return Array.Empty<string>();
		}
		List<string> messages = new List<string>();
		ulong messageCount = debugQueue.NumStoredMessages;
		for (ulong messageIndex = 0uL; messageIndex < messageCount; messageIndex++)
		{
			Message message = debugQueue.GetMessage(messageIndex);
			messages.Add($"[{message.Severity}] {message.Id}: {message.Description}");
		}
		debugQueue.ClearStoredMessages();
		return messages;
	}

}
