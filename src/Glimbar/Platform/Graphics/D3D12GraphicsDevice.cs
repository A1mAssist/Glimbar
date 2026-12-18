using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Glimbar.App;
using SkiaSharp;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Debug;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Graphics;

internal sealed class D3D12GraphicsDevice
{
	// Skia keeps glyph and texture caches for several concurrent surfaces on this device;
	// 16 MB thrashes during animated glass/garland frames.
	public const long DefaultCacheBytes = 48L * 1024 * 1024;

	private static readonly Dictionary<(long Chip, int Thread), D3D12GraphicsDevice> Devices = new Dictionary<(long, int), D3D12GraphicsDevice>();

	private static readonly Dictionary<(long Chip, int Thread), FrameRateTracker> BuildFailures = new Dictionary<(long, int), FrameRateTracker>();

	private static readonly string _testGraphicsMode = Environment.GetEnvironmentVariable("GLIMBAR_TEST_GRAPHICS") ?? "";

	private static int _deviceSerial;

	private static D3D12GraphicsDevice? _current;

	private volatile bool _hasPresented;

	public bool SimulateSwapChainRefusal { get; }

	private readonly (long Chip, int Thread) _key;

	private int _hostCount;

	private readonly long _createdTicks = Environment.TickCount64;

	public IDXGIFactory4 Factory { get; }

	public IDXGIAdapter1 Adapter { get; }

	public ID3D12Device2 Device { get; }

	public ID3D12CommandQueue CommandQueue { get; }

	private ID3D12Fence Fence { get; }

	public D3D12FenceTimeline Timeline { get; }

	private readonly GRContext _context;

	private readonly GRVorticeD3DBackendContext _backendContext;

	private const double WatchdogIntervalSeconds = 2.0;

	private static readonly WorkItemSlot<D3D12GraphicsDevice> _workItems = new WorkItemSlot<D3D12GraphicsDevice>();

	[ThreadStatic]
	private static bool _watchdogRunning;

	private static readonly string _lateGpuTestMode = Environment.GetEnvironmentVariable("GLIMBAR_TEST_GPU_LATE") ?? "";

	private const long TestReleaseDelayMs = 5000L;

	private readonly Dispatcher? _dispatcher;

	public static Action? BeforeDeviceCreation { get; set; }

	public ID3D12InfoQueue? DebugQueue { get; }

	public static bool HasCurrentDevicePresented() => _current?._hasPresented == true;

	public void MarkFramePresented() => _hasPresented = true;

	public GRContext GetSkiaContext() => _context;

	public bool IsOwnerThread => Environment.CurrentManagedThreadId == _key.Thread;

	private D3D12GraphicsDevice((long, int) key, IDXGIFactory4 factory, IDXGIAdapter1 adapter)
	{
		_key = key;
		_dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
		this.Factory = factory;
		this.Adapter = adapter;
		try
		{
			this.Device = D3D12.D3D12CreateDevice<ID3D12Device2>(adapter, FeatureLevel.Level_11_0);
			this.CommandQueue = Device.CreateCommandQueue(CommandListType.Direct, CommandQueuePriority.Normal);
			DebugQueue = Device.QueryInterfaceOrNull<ID3D12InfoQueue>();
			this.Fence = Device.CreateFence(0uL);
			_backendContext = new GRVorticeD3DBackendContext
			{
				Adapter = adapter,
				Device = Device,
				Queue = CommandQueue
			};
			_context = GRContext.CreateDirect3D(_backendContext) ?? throw new InvalidOperationException("GRContext.CreateDirect3D returned null.");
			Timeline = new D3D12FenceTimeline(new(SubmitPendingWork, value => CommandQueue.Signal(Fence, value),
				() => Fence.CompletedValue, Fence.SetEventOnCompletion, () => Device.DeviceRemovedReason.Failure,
				_context.CheckAsyncWorkCompletion));
			GetSkiaContext().SetResourceCacheLimit(DefaultCacheBytes);
			int deviceSerial = Interlocked.Increment(ref _deviceSerial);
			SimulateSwapChainRefusal = _testGraphicsMode switch
			{
				"refused" => deviceSerial == 2,
				"refusedcard" => deviceSerial >= 2 && (adapter.Description1.Flags & AdapterFlags.Software) == 0,
				"refusedall" => deviceSerial >= 2,
				_ => false
			};
		}
		catch
		{
			_context?.Dispose();
			_backendContext?.Dispose();
			Timeline?.Dispose();
			Fence?.Dispose();
			DebugQueue?.Dispose();
			CommandQueue?.Dispose();
			Device?.Dispose();
			adapter.Dispose();
			factory.Dispose();
			throw;
		}
	}

	private void SubmitPendingWork()
	{
		_context.Flush();
		_context.Submit();
	}

	public static D3D12GraphicsDevice Acquire(IDXGIFactory4 factory, IDXGIAdapter1 adapter)
	{
		(long, int) key = (PackLuid(adapter.Description1.Luid), Environment.CurrentManagedThreadId);
		lock (Devices)
		{
			if (Devices.TryGetValue(key, out D3D12GraphicsDevice? device))
			{
				if (!device.IsDeviceRemoved())
				{
					device._hostCount++;
					adapter.Dispose();
					factory.Dispose();
					return device;
				}
				Devices.Remove(key);
			}
			BeforeDeviceCreation?.Invoke();
			device = new D3D12GraphicsDevice(key, factory, adapter)
			{
				_hostCount = 1
			};
			Devices[key] = device;
			_current = device;
			return device;
		}
	}

	private static long PackLuid(Luid luid)
	{
		return ((long)luid.HighPart << 32) | luid.LowPart;
	}

	public void RecordBuildFailure(Exception error)
	{
		string? firstFailure = null;
		bool discardDevice;
		lock (Devices)
		{
			if (IsDeviceRemoved())
			{
				return;
			}
			if (!BuildFailures.TryGetValue(_key, out FrameRateTracker? failures))
			{
				failures = (BuildFailures[_key] = new FrameRateTracker());
			}
			if (failures.SampleCount == 0)
			{
				firstFailure = $"A graphics build was refused on {Adapter.Description1.Description.Trim()} (0x{error.HResult:X8}); its shared device is {(Environment.TickCount64 - _createdTicks) / 1000} s old and held by {_hostCount} host(s)";
			}
			discardDevice = failures.ShouldReport();
			if (discardDevice && Devices.TryGetValue(_key, out D3D12GraphicsDevice? cached) && cached == this)
			{
				Devices.Remove(_key);
			}
		}
		if (firstFailure != null)
		{
			AppLogger.Log(firstFailure);
		}
		if (discardDevice)
		{
			AppLogger.Log($"The graphics device keeps refusing to build on it (0x{error.HResult:X8}): a fresh one is made for the next build.");
		}
	}

	public void ResetBuildFailures()
	{
		lock (Devices)
		{
			if (BuildFailures.TryGetValue(_key, out FrameRateTracker? failureTracker))
			{
				failureTracker.Reset();
			}
		}
	}

	public bool IsDeviceRemoved()
	{
		try
		{
			return Device.DeviceRemovedReason.Failure;
		}
		catch (Exception)
		{
			return true;
		}
	}

	public void ReleaseHost(bool deferRelease)
	{
		lock (Devices)
		{
			if (--_hostCount > 0)
			{
				return;
			}
			if (Devices.TryGetValue(_key, out D3D12GraphicsDevice? registeredDevice) && registeredDevice == this)
			{
				Devices.Remove(_key);
			}
		}
		// Owner slots are FIFO. The last deferred host already guards the device's lifetime.
		if (deferRelease)
		{
			EnqueueRelease(static () => true, DisposeResources);
		}
		else
		{
			_workItems.RunOwnerSlots(this, LogFailure);
			DisposeResources();
		}
	}

	private void DisposeResources()
	{
		GetSkiaContext().Dispose();
		_backendContext.Dispose();
		Timeline.Dispose();
		Fence.Dispose();
		DebugQueue?.Dispose();
		CommandQueue.Dispose();
		Device.Dispose();
		Adapter.Dispose();
		Factory.Dispose();
	}

	public static bool IsDelayedReleaseTestEnabled()
	{
		return _lateGpuTestMode.Length > 0;
	}

	private void EnqueueRelease(Func<bool> ready, Action release)
	{
		_workItems.Add(this, _key.Thread, ready, release);
		_dispatcher?.BeginInvoke(new Action(StartWatchdog));
	}

	public void DeferUntilGpuIdle(Action release, ulong target = 0)
	{
		long submittedAt = Environment.TickCount64;
		EnqueueRelease(Ready, release);

		bool Ready()
		{
			if (_lateGpuTestMode == "keep" || IsDelayedReleaseTestEnabled() && Environment.TickCount64 - submittedAt < TestReleaseDelayMs)
			{
				return false;
			}
			return Timeline.CanRelease(ref target);
		}
	}

	public static bool ReleaseCompletedWork()
	{
		int releasedCount = _workItems.RunReadySlots(Environment.CurrentManagedThreadId, LogFailure);
		if (releasedCount > 0)
		{
			AppLogger.Log($"Graphics: the GPU is done; what was kept for it is freed now ({releasedCount})");
		}
		return releasedCount > 0;
	}

	private static void LogFailure(Exception exception)
	{
		AppLogger.Log("Graphics: something kept for the GPU could not be freed: " + exception.Message);
	}

	private static async void StartWatchdog()
	{
		if (_watchdogRunning) return;
		_watchdogRunning = true;
		try
		{
			while (_workItems.HasSlot(Environment.CurrentManagedThreadId))
			{
				ReleaseCompletedWork();
				if (!_workItems.HasSlot(Environment.CurrentManagedThreadId)) break;
				await Task.Delay(TimeSpan.FromSeconds(WatchdogIntervalSeconds));
			}
		}
		finally { _watchdogRunning = false; }
	}
}
