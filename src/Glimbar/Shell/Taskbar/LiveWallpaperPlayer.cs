using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Windowing;
using SharpGen.Runtime;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.MediaFoundation;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class LiveWallpaperPlayer : IDisposable
{
	private readonly Action _requestRefresh;
	private readonly nint _windowHandle;
	private string _videoPath = "";
	private (int Width, int Height) _sourceSize;
	private bool _useNv12;
	private volatile bool _suspended;
	private double _resumeSeconds;
	private long _minimumTimestamp;
	private long _warmupDeadline;
	private long _resumeStarted;
	private ID3D11Device? _device;
	private IMFDXGIDeviceManager? _deviceManager;
	private LiveWallpaperReader? _reader;
	private IDXGISwapChain1? _swapChain;
	private IDXGISwapChainMedia? _swapChainMedia;
	private FramePresentationMode? _presentationMode;
	private int _framesSinceModeCheck;
	private nint _surfaceHandle;
	private IUnknown? _compositionSurface;
	private IDCompositionDesktopDevice? _compositionDevice;
	private IDCompositionTarget? _compositionTarget;
	private IDCompositionVisual2? _rootVisual;
	private readonly List<IDCompositionVisual2> _screenVisuals = new();
	private Thread? _presenter;
	private readonly double? _failureDelaySeconds = WallpaperFailureInjection.GetFailureDelay();
	private long _firstPresentation;
	private readonly ManualResetEventSlim _presentationEnabled = new(false);
	private readonly AutoResetEvent _frameAvailable = new(false);
	private volatile bool _stopping;
	private bool _mediaFoundationStarted;
	private nint _frameTimer;
	private IReadOnlyList<ScreenRect> _screens;
	private ScreenRect _virtualBounds;
	private (int Width, int Height) _outputSize;
	private long _lastFrameTimestamp;
	private long _renderedFrames;
	private long _droppedFrames;

	public bool HasPresentedFrame { get; private set; }

	public bool NeedsResize { get; private set; }

	private double _peakJitterMs;
	private long _lastPresentedAt;

	public string Nv12FormatSupport { get; private set; } = "";
	private static readonly bool ForceBgra = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_BGRA") == "1";
	private static readonly bool TracePlayback = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
	private WallpaperColour _colour = WallpaperColour.Default;
	private long _nextDueAt;
	private int _resumeSignal;
	private readonly Lock _captureLock = new();
	private ID3D11Texture2D? _captureTexture;
	private ID3D11Texture2D? _captureStaging;
	private D3D11VideoProcessor? _captureProcessor;
	private (int Width, int Height) _captureSize;
	private bool _disposed;
	private static readonly string? PreferredAdapter = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_CARD");

	public string? LastError { get; private set; }

	public (long Rendered, long Dropped, double Jitter) PresentationStatistics => (Rendered: Interlocked.Read(in _renderedFrames), Dropped: Interlocked.Read(in _droppedFrames), Jitter: Volatile.Read(in _peakJitterMs));

	public static Action<string>? DiagnosticSink
	{
		get => PlatformLog.DiagnosticSink;
		set => PlatformLog.DiagnosticSink = value;
	}

	public (int InHand, double NextDueSeconds, bool Decoding) DecoderStatistics
	{
		get
		{
			if (_reader is not { } reader) return default;
			int count = reader.TextureRingBuffer.GetCount();
			long nextDue = Volatile.Read(ref _nextDueAt);
			double remaining = count == 0 || nextDue == 0 ? 0 : Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), nextDue).TotalSeconds;
			return (count, remaining, reader.IsDecoding);
		}
	}

	public double GetPlaybackSeconds()
	{
		if (_suspended) return _resumeSeconds;
		if (_reader is not { FrameDurationTicks: > 0 } reader) return 0;
		long timestamp = Volatile.Read(ref _lastFrameTimestamp);
		long loopTicks = reader.LastLoopAdjustmentTicks;
		return (loopTicks > 0 ? timestamp % loopTicks : timestamp) / (double)TimeSpan.TicksPerSecond;
	}

	public double GetMaxLoopSeekMilliseconds() => _reader?.MaxLoopSeekMilliseconds ?? 0;

	public double GetFramesPerSecond() => _suspended ? 0 : _reader?.FramesPerSecond ?? 0;

	public double TakePeakJitter() => Interlocked.Exchange(ref _peakJitterMs, 0);

	private LiveWallpaperPlayer(nint windowHandle, Action requestRefresh, ScreenRect virtualBounds, IReadOnlyList<ScreenRect> screens)
	{
		_windowHandle = windowHandle;
		_requestRefresh = requestRefresh;
		_virtualBounds = virtualBounds;
		_screens = screens;
	}

	public static LiveWallpaperPlayer Start(string videoPath, nint windowHandle, ScreenRect virtualBounds, IReadOnlyList<ScreenRect> screens, double startSeconds, Action requestRefresh, bool preferBgra = false)
	{
		LiveWallpaperPlayer player = new LiveWallpaperPlayer(windowHandle, requestRefresh, virtualBounds, screens);
		try
		{
			player.InitializePlayback(videoPath, startSeconds, preferBgra);
		}
		catch (Exception exception)
		{
			player.LastError = $"could not open the video ({exception.GetType().Name}: {exception.Message})";
			AppLogger.Log("Live wallpaper: " + player.LastError);
		}
		return player;
	}

	private void InitializePlayback(string videoPath, double startSeconds, bool preferBgra)
	{
		using (IDXGIAdapter1? adapter = FindPrimaryAdapter())
		{
			D3D11.D3D11CreateDevice(adapter, adapter is null ? DriverType.Hardware : DriverType.Unknown, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, new FeatureLevel[4]
			{
				FeatureLevel.Level_11_1,
				FeatureLevel.Level_11_0,
				FeatureLevel.Level_10_1,
				FeatureLevel.Level_10_0
			}, out _device).CheckError();
			if (_device is null)
			{
				throw new InvalidOperationException("Windows made no graphics device for the wallpaper");
			}
			string adapterName = adapter is null ? "Windows' default graphics chip" : adapter.Description1.Description.Trim();
			AppLogger.Log($"Live wallpaper: decoding on {adapterName} (vendor {GetVendorId(_device):X4})");
		}
		using (ID3D11Multithread multithread = _device.QueryInterface<ID3D11Multithread>())
		{
			multithread.SetMultithreadProtected(true);
		}
		MediaFactory.MFStartup(useLightVersion: true).CheckError();
		_mediaFoundationStarted = true;
		_deviceManager = MediaFactory.MFCreateDXGIDeviceManager();
		_deviceManager.ResetDevice(_device).CheckError();
		RecordMemoryCheckpoint("device");
		try
		{
			Nv12FormatSupport = _device.CheckFormatSupport(Format.NV12).ToString();
		}
		catch (SharpGenException exception)
		{
			Nv12FormatSupport = exception.ResultCode.ToString();
		}
		bool overlayRequiresBgra = WallpaperStartResult.ShouldKeepBgraFrames(GetVendorId(_device), CardRecorderService.IsShadowPlayEnabled());
		if (overlayRequiresBgra)
		{
			AppLogger.Log("Live wallpaper: NVIDIA's overlay is on; frames kept BGRA (its game filters crashed on NV12 frames, 2 Dec 2026)");
		}
		else if (preferBgra)
		{
			AppLogger.Log("Live wallpaper: frames kept BGRA (a run here died as NV12 frames began to play)");
		}
		bool useNv12 = !ForceBgra && !preferBgra && !overlayRequiresBgra && SupportsNv12SwapChain(_device);
		_videoPath = videoPath;
		_reader = CreateReader(_device, _deviceManager, startSeconds, useNv12, (width, height) => _outputSize = AlignOutputSize(ScreenVideoGeometry.ComputeThumbnailSize(width, height, _screens), useNv12), true);
		RecordMemoryCheckpoint("decoder open, frame ring made");
		LogVideoFormat(_reader);
		_swapChain = CreateSwapChain(_device, _reader.UsesNv12, _reader.FrameHeight);
		if (_swapChain is null && _reader.UsesNv12)
		{
			AppLogger.Log("Live wallpaper: no NV12 swap chain here; frames are kept as BGRA");
			_reader.Dispose();
			_reader = CreateReader(_device, _deviceManager, startSeconds, false, (width, height) => _outputSize = ScreenVideoGeometry.ComputeThumbnailSize(width, height, _screens), true);
			_swapChain = CreateSwapChain(_device, false, _reader.FrameHeight);
		}
		if (_swapChain is null)
		{
			throw new InvalidOperationException("Windows made no swap chain for the wallpaper");
		}
		_useNv12 = _reader.UsesNv12;
		_sourceSize = (Width: _reader.DisplayWidth, Height: _reader.DisplayHeight);
		RecordMemoryCheckpoint("swap chain made");
		Marshal.ThrowExceptionForHR(Win32NativeApi.DCompositionCreateDevice2(0, typeof(IDCompositionDesktopDevice).GUID, out var nativePtr));
		_compositionDevice = new IDCompositionDesktopDevice(nativePtr);
		_compositionDevice.CreateTargetForHwnd(_windowHandle, true, out _compositionTarget).CheckError();
		if (_surfaceHandle != 0)
		{
			_compositionDevice.CreateSurfaceFromHandle(_surfaceHandle, out _compositionSurface).CheckError();
		}
		_rootVisual = _compositionDevice.CreateVisual();
		_rootVisual.SetBitmapInterpolationMode(BitmapInterpolationMode.Linear);
		_compositionTarget.SetRoot(_rootVisual);
		RebuildScreenVisuals();
		_frameTimer = CreateWaitableTimerExW(0, null, 2u, 2031619u);
		Volatile.Write(ref _minimumTimestamp, (long)(startSeconds * TimeSpan.TicksPerSecond));
		Volatile.Write(ref _lastFrameTimestamp, (long)(startSeconds * TimeSpan.TicksPerSecond));
		_presenter = CreatePresenter(_reader, _device, _swapChain);
		_reader.Start();
		_presenter.Start();
		if (TracePlayback || DiagnosticSink != null)
		{
			Task.Delay(3000).ContinueWith(delegate
			{
				if (!_stopping) RecordMemoryCheckpoint("playing 3 s");
			}, TaskScheduler.Default);
		}
	}

	private void LogVideoFormat(LiveWallpaperReader reader)
	{
		string display = reader.DisplayWidth == reader.FrameWidth && reader.DisplayHeight == reader.FrameHeight
			? "" : $" (seen as {reader.DisplayWidth}x{reader.DisplayHeight})";
		string rotation = reader.RotationDegrees == 0 ? ""
			: $", stored turned: turned {RotationGeometry.NormalizeRotationForVideoProcessor(reader.RotationDegrees)} degrees clockwise to stand upright";
		string colour = reader.IsP010
			? $"; 10-bit, made for {reader.SourceVideoLight}{(reader.UsesShaderConversion ? ", turned by our own program on the card" : "")}" : "";
		string decoder = reader.UsesHardwareDecoder ? "; the decoder is fed by hand, never started over" : "";
		AppLogger.Log($"Live wallpaper: {reader.FrameWidth}x{reader.FrameHeight} at {reader.FramesPerSecond:0.##} a second{display}{rotation}, " +
			$"shown at {_outputSize.Width}x{_outputSize.Height}, up to {reader.FrameCapacity - 1} frames in hand " +
			$"({(reader.UsesNv12 ? "NV12" : "BGRA")}), sound not read{colour}{decoder}");
	}

	public bool IsNv12Output() => _useNv12;

	public bool UsesHardwareDecoder() => _reader?.UsesHardwareDecoder ?? false;

	public IEnumerable<string> DescribeVideoFormats() =>
		_device is null ? Array.Empty<string>() : D3D11VideoProcessor.DescribeFormatSupport(_device);

	private static int GetVendorId(ID3D11Device device)
	{
		try
		{
			using IDXGIDevice dxgiDevice = device.QueryInterface<IDXGIDevice>();
			using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
			return (int)adapter.Description.VendorId;
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidCastException)
		{
			return 0;
		}
	}

	private static bool SupportsNv12SwapChain(ID3D11Device device)
	{
		try
		{
			FormatSupport formatSupport = device.CheckFormatSupport(Format.NV12);
			return formatSupport.HasFlag(FormatSupport.RenderTarget) && formatSupport.HasFlag(FormatSupport.VideoProcessorOutput);
		}
		catch (SharpGenException)
		{
			return false;
		}
	}

	internal static (int Width, int Height) AlignOutputSize((int Width, int Height) size, bool useNv12)
	{
		if (!useNv12)
		{
			return size;
		}
		return (Width: size.Width + (size.Width & 1), Height: size.Height + (size.Height & 1));
	}

	private IDXGISwapChain1? CreateSwapChain(ID3D11Device device, bool useNv12, int frameHeight)
	{
		using IDXGIDevice dxgiDevice = device.QueryInterface<IDXGIDevice>();
		using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
		using IDXGIFactory2 factory = adapter.GetParent<IDXGIFactory2>();
		IDXGISwapChain1? swapChain = null;
		try
		{
			SwapChainDescription1 swapChainDescription = new SwapChainDescription1
			{
				Width = (uint)_outputSize.Width,
				Height = (uint)_outputSize.Height,
				Format = useNv12 ? Format.NV12 : Format.B8G8R8A8_UNorm,
				SampleDescription = new SampleDescription(1u, 0u),
				BufferUsage = Usage.RenderTargetOutput,
				BufferCount = 2u,
				Scaling = Scaling.Stretch,
				SwapEffect = SwapEffect.FlipSequential,
				AlphaMode = AlphaMode.Ignore
			};
			if (!useNv12)
			{
				return factory.CreateSwapChainForComposition(device, swapChainDescription);
			}
			DComp.DCompositionCreateSurfaceHandle(3, null, out _surfaceHandle).CheckError();
			using (IDXGIFactoryMedia media = factory.QueryInterface<IDXGIFactoryMedia>())
			{
				swapChainDescription.Flags = SwapChainFlags.YuvVideo;
				swapChain = media.CreateSwapChainForCompositionSurfaceHandle(device, _surfaceHandle, swapChainDescription);
			}
			using IDXGISwapChain3 colorChain = swapChain.QueryInterface<IDXGISwapChain3>();
			colorChain.SetColorSpace1(frameHeight >= 720 ? ColorSpaceType.YcbcrStudioG22LeftP709 : ColorSpaceType.YcbcrStudioG22LeftP601);
			return swapChain;
		}
		catch (SharpGenException exception) when (useNv12)
		{
			AppLogger.Log($"Live wallpaper: NV12 swap chain refused ({exception.ResultCode})");
			swapChain?.Dispose();
			if (_surfaceHandle != 0)
			{
				CloseHandle(_surfaceHandle);
				_surfaceHandle = 0;
			}
			return null;
		}
	}

	public void LogMemoryUsage(string stage)
	{
		RecordMemoryCheckpoint(stage);
	}

	public static string DescribeAdapterMemory()
	{
		try
		{
			using IDXGIAdapter1? adapter = FindPrimaryAdapter();
			if (adapter is null)
			{
				return "no adapter";
			}
			using IDXGIAdapter3 memoryAdapter = adapter.QueryInterface<IDXGIAdapter3>();
			ulong localBytes = memoryAdapter.QueryVideoMemoryInfo(0u, MemorySegmentGroup.Local).CurrentUsage;
			ulong sharedBytes = memoryAdapter.QueryVideoMemoryInfo(0u, MemorySegmentGroup.NonLocal).CurrentUsage;
			return $"card {(double)localBytes / 1048576.0:0.0} MB, shared {(double)sharedBytes / 1048576.0:0.0} MB";
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidCastException)
		{
			return exception.Message;
		}
	}

	private void RecordMemoryCheckpoint(string stage)
	{
		if ((!TracePlayback && DiagnosticSink == null) || _device is null)
		{
			return;
		}
		try
		{
			using IDXGIDevice dxgiDevice = _device.QueryInterface<IDXGIDevice>();
			using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
			using IDXGIAdapter3 memoryAdapter = adapter.QueryInterface<IDXGIAdapter3>();
			ulong localBytes = memoryAdapter.QueryVideoMemoryInfo(0u, MemorySegmentGroup.Local).CurrentUsage;
			ulong sharedBytes = memoryAdapter.QueryVideoMemoryInfo(0u, MemorySegmentGroup.NonLocal).CurrentUsage;
			string message = $"Live wallpaper memory, {stage}: card {(double)localBytes / 1048576.0:0.0} MB, shared {(double)sharedBytes / 1048576.0:0.0} MB (the whole process, this chip)";
			if (TracePlayback)
			{
				AppLogger.Log(message);
			}
			DiagnosticSink?.Invoke(message);
		}
		catch (Exception exception) when (exception is SharpGenException or InvalidCastException)
		{
			DiagnosticSink?.Invoke($"Live wallpaper memory unavailable at {stage}: {exception.Message}");
		}
	}

	private static IDXGIAdapter1? FindPrimaryAdapter()
	{
		nint primaryMonitor = Win32NativeApi.MonitorFromPoint(default(PixelPoint), 1u);
		using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
		IDXGIAdapter1 adapter;
		for (uint adapterIndex = 0u; factory.EnumAdapters1(adapterIndex, out adapter).Success; adapterIndex++)
		{
			string? preferredName = PreferredAdapter;
			if (preferredName != null && preferredName.Length > 0)
			{
				if (adapter.Description1.Description.Contains(preferredName, StringComparison.OrdinalIgnoreCase))
				{
					return adapter;
				}
				adapter.Dispose();
				continue;
			}
			IDXGIOutput output;
			for (uint outputIndex = 0u; adapter.EnumOutputs(outputIndex, out output).Success; outputIndex++)
			{
				using (output)
				{
					if (output.Description.Monitor == primaryMonitor)
					{
						return adapter;
					}
				}
			}
			adapter.Dispose();
		}
		return null;
	}

	public void Dispose()
	{
		lock (_captureLock)
		{
			if (_disposed) return;
			_disposed = true;
			_stopping = true;
		}
		_presentationEnabled.Set();
		_frameAvailable.Set();
		Thread? presenter = _presenter;
		if (presenter != null && presenter.IsAlive && !presenter.Join(2000))
		{
			AppLogger.Log("Live wallpaper: the presenter did not stop in time; its graphics objects are kept rather than freed under it");
			ThreadPool.QueueUserWorkItem(_ =>
			{
				presenter.Join();
				ReleaseResources();
			});
			return;
		}
		ReleaseResources();
	}

	private void ReleaseResources()
	{
		ReleaseCaptureTextures();
		_reader?.Dispose();
		_rootVisual?.RemoveAllVisuals();
		_compositionDevice?.Commit();
		foreach (IDCompositionVisual2 visual in _screenVisuals)
		{
			visual.Dispose();
		}
		_screenVisuals.Clear();
		_rootVisual?.Dispose();
		_compositionTarget?.Dispose();
		_compositionDevice?.Dispose();
		_compositionSurface?.Dispose();
		_swapChainMedia?.Dispose();
		_swapChain?.Dispose();
		if (_surfaceHandle != 0)
		{
			CloseHandle(_surfaceHandle);
			_surfaceHandle = 0;
		}
		_deviceManager?.Dispose();
		_device?.Dispose();
		if (_mediaFoundationStarted)
		{
			MediaFactory.MFShutdown();
		}
		_mediaFoundationStarted = false;
		if (_frameTimer != 0)
		{
			CloseHandle(_frameTimer);
		}
		_frameTimer = 0;
		_presentationEnabled.Dispose();
		_frameAvailable.Dispose();
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWaitableTimerExW")]
	private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

	[DllImport("kernel32.dll", EntryPoint = "SetWaitableTimer")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint callback, nint state, [MarshalAs(UnmanagedType.Bool)] bool resume);

	[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject")]
	private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CloseHandle(nint handle);
}
