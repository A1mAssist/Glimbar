using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SharpGen.Runtime;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace Glimbar.App;

internal sealed partial class LiveWallpaperReader : IDisposable
{
	private const int FirstVideoStream = -4;
	private const int AllStreams = -2;
	private static readonly bool ForceWindowsReader = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_READER") == "1";
	private static readonly bool PreferShaderHdr = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_OWN_HDR") == "1";
	private static readonly Guid EnableHardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
	private readonly string _path;
	private readonly IMFDXGIDeviceManager _manager;
	private readonly ID3D11Device _device;
	private readonly IDXGIDevice3? _dxgiDevice;
	private readonly bool _trimWorkingSet;
	private readonly double _startSeconds;
	private readonly (int Width, int Height) _outputSize;
	private readonly bool _useNv12;
	private readonly bool _startedInP010;
	private readonly Thread _worker;
	private readonly AutoResetEvent _wake = new(false);
	private readonly double? _stallAfterSeconds = WallpaperFailureInjection.GetStallDelay();
	private readonly long _startedAt = Stopwatch.GetTimestamp();
	private readonly IntervalGate _memoryGate = new(GetRunupStep(), 0);
	private int _driverTrims;
	private int _workingSetTrims;
	private int _decodedSinceSeek;
	private volatile bool _stopping;
	private int _disposed;
	private int _resourcesReleased;
	private IMFSourceReader? _windowsReader;
	private LiveWallpaperDecoder? _decoder;
	private D3D11VideoProcessor _processor;
	private D3D11VideoFrameConverter? _hdrConverter;
	private readonly Lock _colourLock = new();
	private WallpaperColour _requestedColour = WallpaperColour.Default;
	private WallpaperColour _appliedColour = WallpaperColour.Default;
	private bool _loggedControls;
	private long _loopOffset;
	private long _lastTimestamp;
	private long? _rewindStarted;
	private long _lastLoopAdjustment;
	private long _frameDuration;

	public int FrameWidth { get; }
	public int FrameHeight { get; }
	public RawRect SourceRect { get; }
	public int DisplayWidth { get; }
	public int DisplayHeight { get; }
	public int RotationDegrees { get; }
	public double FramesPerSecond { get; }
	public double MaxLoopSeekMilliseconds { get; private set; }
	public VideoLight SourceVideoLight { get; private set; }
	public TextureRingBuffer TextureRingBuffer { get; }
	public string? LastError { get; private set; }
	public event Action? PlaybackUpdated;

	public bool UsesHardwareDecoder => _decoder != null;
	public long LastLoopAdjustmentTicks => Volatile.Read(ref _lastLoopAdjustment);
	public bool UsesNv12 => _useNv12;
	public bool IsP010 => _decoder?.IsP010 ?? false;
	public bool UsesShaderConversion => _hdrConverter != null;
	public bool IsDecoding => _worker.IsAlive;
	public long FrameDurationTicks => Volatile.Read(ref _frameDuration);
	public int FrameCapacity => TextureRingBuffer.GetCapacity();
	public void Start() => _worker.Start();
	public void NotifyFrameConsumed() => _wake.Set();

	public LiveWallpaperReader(string path, IMFDXGIDeviceManager manager, ID3D11Device device,
		Func<int, int, (int Width, int Height)> outputFor, double startSeconds, bool useNv12 = false, bool trimWorkingSet = false)
	{
		_path = path;
		_manager = manager;
		_device = device;
		_startSeconds = startSeconds;
		_useNv12 = useNv12;
		_trimWorkingSet = trimWorkingSet;
		_worker = new Thread(DecodeLoop) { IsBackground = true, Name = "Wallpaper decode" };
		try
		{
			_dxgiDevice = device.QueryInterfaceOrNull<IDXGIDevice3>();
			string reason = "GLIMBAR_WALLPAPER_READER=1";
			if (!ForceWindowsReader)
				_decoder = LiveWallpaperDecoder.TryCreate(path, manager, type => CanConvert(type, ReadVideoLight(type)), out reason);

			VideoGeometry geometry;
			if (_decoder is { } decoder)
			{
				_memoryGate.Reset(ProcessMemoryReader.GetPrivateWorkingSetBytes());
				decoder.OnWarmupFrame = TrimWarmupMemory;
				geometry = ReadGeometry(decoder.OutputMediaType, decoder.InputMediaType);
			}
			else
			{
				AppLogger.Log($"Live wallpaper: using Windows' source reader ({reason})");
				_windowsReader = OpenWindowsReader();
				using var output = _windowsReader.GetCurrentMediaType(FirstVideoStream);
				using var input = _windowsReader.GetNativeMediaType(FirstVideoStream, 0);
				geometry = ReadGeometry(output, input);
			}

			(FrameWidth, FrameHeight, SourceRect, FramesPerSecond, RotationDegrees, DisplayWidth, DisplayHeight) = geometry;
			_frameDuration = (long)(TimeSpan.TicksPerSecond / FramesPerSecond);
			_outputSize = outputFor(DisplayWidth, DisplayHeight);
			TextureRingBuffer = new(device, 4, _outputSize.Width, _outputSize.Height, useNv12);
			_processor = CreateProcessor(FrameWidth, FrameHeight);
			if (_decoder is { IsP010: true } tenBit)
			{
				_startedInP010 = true;
				var light = ReadVideoLight(tenBit.OutputMediaType, tenBit.InputMediaType);
				try { ConfigureVideoLight(light, tenBit.OutputMediaType); }
				catch (SharpGenException error) { FallBackToWindows(tenBit, $"cannot convert {light} frames ({error.Message})"); }
			}
			SeekToStart();
		}
		catch
		{
			ReleaseResources();
			throw;
		}
	}

	private static long GetRunupStep()
	{
		const long megabyte = 1024 * 1024;
		return double.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_WALL_RUNUP_STEP_MB"),
			NumberStyles.Float, CultureInfo.InvariantCulture, out double step)
			? Math.Clamp((long)(step * megabyte), 10 * megabyte, 1000 * megabyte) : 10 * megabyte;
	}

	private IMFSourceReader OpenWindowsReader()
	{
		for (int attempt = 0; attempt < 2; attempt++)
		{
			using var attributes = MediaFactory.MFCreateAttributes(3);
			attributes.Set(SourceReaderAttributeKeys.D3DManager, _manager);
			attributes.Set(EnableHardwareTransforms, 1u);
			if (attempt == 1) attributes.Set(SourceReaderAttributeKeys.EnableAdvancedVideoProcessing, 1u);
			var reader = MediaFactory.MFCreateSourceReaderFromURL(_path, attributes);
			try
			{
				reader.SetStreamSelection(AllStreams, false);
				reader.SetStreamSelection(FirstVideoStream, true);
				using var type = MediaFactory.MFCreateMediaType();
				type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
				type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
				try { reader.SetCurrentMediaType(FirstVideoStream, type); }
				catch (SharpGenException) { reader.Dispose(); continue; }
				if (attempt == 1) AppLogger.Log("Live wallpaper: Windows converts the decoded video to NV12");
				return reader;
			}
			catch { reader.Dispose(); throw; }
		}
		throw new NotSupportedException("Windows cannot decode this video's picture to NV12");
	}

	private void SeekToStart()
	{
		if (_startSeconds <= 0) return;
		try
		{
			if (_decoder != null) _decoder.Seek(_startSeconds);
			else WindowsReader.SetCurrentPosition((long)(_startSeconds * TimeSpan.TicksPerSecond));
		}
		catch (SharpGenException error)
		{
			AppLogger.Log($"Live wallpaper: could not seek to {_startSeconds:0.0} s ({error.ResultCode}), starting at the beginning");
		}
	}

	private IMFSourceReader WindowsReader => _windowsReader ?? throw new InvalidOperationException("No active wallpaper reader");

	private void FallBackToWindows(LiveWallpaperDecoder decoder, string reason)
	{
		AppLogger.Log($"Live wallpaper: {reason}. Using Windows' source reader");
		decoder.Dispose();
		_decoder = null;
		ResetVideoProcessor();
		_windowsReader = OpenWindowsReader();
	}

	private void DecodeLoop()
	{
		try
		{
			while (!_stopping)
			{
				if (_stallAfterSeconds is double delay && Stopwatch.GetElapsedTime(_startedAt).TotalSeconds >= delay)
				{
					_wake.WaitOne(100);
					continue;
				}
				if (TextureRingBuffer.GetWriteSlot() is not { } target)
				{
					FinishWarmup();
					_wake.WaitOne(100);
					continue;
				}
				using (var sample = ReadNextSample(out long timestamp))
				{
					if (sample == null) continue;
					if (!SubmitFrame(sample, target.Texture, target.Index, timestamp)) break;
				}
				PlaybackUpdated?.Invoke();
			}
		}
		catch (Exception error)
		{
			if (!_stopping) ReportFailure($"the video stopped decoding ({error.GetType().Name}: {error.Message})");
		}
		finally
		{
			lock (_wake)
			{
				if (_stopping) ReleaseResources();
			}
		}
	}

	private IMFSample? ReadNextSample(out long timestamp)
	{
		if (_decoder is not { } decoder) return ReadWindowsSample(out timestamp);
		timestamp = 0;
		IMFSample sample;
		try { sample = decoder.ReadFrame(out timestamp); }
		catch (Exception error) when (!_stopping && decoder.DecodedFrameCount == 0 &&
			error is SharpGenException or NotSupportedException or InvalidCastException)
		{
			FallBackToWindows(decoder, $"the hardware decoder rejected the first frame ({error.Message})");
			SeekToStart();
			return null;
		}
		if (decoder.OutputFormatChanged)
		{
			bool supported;
			try { supported = UpdateFormat(decoder); }
			catch { sample.Dispose(); throw; }
			if (!supported)
			{
				sample.Dispose();
				FallBackToWindows(decoder, "unsupported HDR frame format");
				SeekToStart();
				return null;
			}
		}
		MaxLoopSeekMilliseconds = decoder.MaxLoopSeekMilliseconds;
		Volatile.Write(ref _lastLoopAdjustment, decoder.LastLoopAdjustmentTicks);
		return sample;
	}

	private IMFSample? ReadWindowsSample(out long timestamp)
	{
		var sample = WindowsReader.ReadSample(FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out timestamp);
		if ((flags & SourceReaderFlag.EndOfStream) != 0)
		{
			sample?.Dispose();
			_rewindStarted = Stopwatch.GetTimestamp();
			ProcessMemoryReader.LogWallpaperDecodeMemory("the reader is about to go back to the start");
			WallpaperFrameProbe.WriteComment($"Windows' reader goes back to the start: {WallpaperFrameProbe.FrameCount} frames out so far");
			WindowsReader.SetCurrentPosition(0);
			ProcessMemoryReader.LogWallpaperDecodeMemory("the reader went back to the start");
			_decodedSinceSeek = 0;
			return null;
		}
		if (sample == null || (flags & SourceReaderFlag.StreamTick) != 0)
		{
			sample?.Dispose();
			return null;
		}
		if (_rewindStarted is long start)
		{
			MaxLoopSeekMilliseconds = Math.Max(MaxLoopSeekMilliseconds, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
			long adjustment = _lastTimestamp + _frameDuration - timestamp;
			_loopOffset += adjustment;
			Volatile.Write(ref _lastLoopAdjustment, adjustment);
			_rewindStarted = null;
		}
		_lastTimestamp = timestamp;
		timestamp += _loopOffset;
		return sample;
	}

	private bool SubmitFrame(IMFSample sample, ID3D11Texture2D destination, int index, long timestamp)
	{
		long duration = sample.SampleDuration;
		if (duration > 0) Volatile.Write(ref _frameDuration, duration);
		using var buffer = sample.GetBufferByIndex(0);
		using var dxgi = buffer.QueryInterfaceOrNull<IMFDXGIBuffer>();
		if (dxgi == null)
		{
			ReportFailure("this PC's graphics chip cannot decode its format (an H.264 MP4 plays on almost any PC)");
			return false;
		}
		using var frame = new ID3D11Texture2D(dxgi.GetResource(typeof(ID3D11Texture2D).GUID));
		if (ProcessMemoryReader.DebugEnabled && _decodedSinceSeek < 3)
			ProcessMemoryReader.LogWallpaperDecodeMemory($"frame {_decodedSinceSeek + 1} before scaling");
		ApplyRequestedColour();
		if (_hdrConverter != null)
			_processor.ProcessFrame(_hdrConverter.ConvertFrame(frame, dxgi.SubresourceIndex), 0, destination);
		else
			_processor.ProcessFrame(frame, dxgi.SubresourceIndex, destination, SourceRect);
		WallpaperFrameProbe.CaptureFrame(_device, destination, timestamp);
		TextureRingBuffer.PublishFrame(index, timestamp);
		int count = ++_decodedSinceSeek;
		if (ProcessMemoryReader.DebugEnabled && count <= 8) ProcessMemoryReader.LogWallpaperDecodeMemory($"frame {count} after the start");
		if (_decoder?.IsWarmingUp != true && count <= 32 && (count & (count - 1)) == 0) TrimDeviceMemory();
		return true;
	}

	private void ReportFailure(string message)
	{
		LastError = message;
		AppLogger.Log("Live wallpaper: " + message);
		PlaybackUpdated?.Invoke();
	}

	private void FinishWarmup()
	{
		if (_decoder is not { IsWarmingUp: true } decoder) return;
		decoder.FinishWarmup();
		if (ProcessMemoryReader.DebugEnabled)
			ProcessMemoryReader.LogWallpaperDecodeMemory($"warmup complete: {_decodedSinceSeek} frames, {_driverTrims} driver trims, {_workingSetTrims} working set trims");
	}

	private void TrimDeviceMemory()
	{
		if (_dxgiDevice == null) return;
		_device.ImmediateContext.Flush();
		_dxgiDevice.Trim();
		_driverTrims++;
	}

	private void TrimWarmupMemory()
	{
		if (!_memoryGate.ShouldFire(ProcessMemoryReader.GetPrivateWorkingSetBytes())) return;
		TrimDeviceMemory();
		if (_trimWorkingSet && WallpaperStartGuard.Needed)
		{
			Win32NativeApi.EmptyWorkingSet(Win32NativeApi.GetCurrentProcess());
			_workingSetTrims++;
		}
		_memoryGate.Reset(ProcessMemoryReader.GetPrivateWorkingSetBytes());
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
		lock (_wake)
		{
			_stopping = true;
			_wake.Set();
		}
		if (Thread.CurrentThread == _worker) return;
		if (_worker.IsAlive && !_worker.Join(2000))
		{
			AppLogger.Log("Live wallpaper: decoder still active, releasing resources when it stops");
			return;
		}
		ReleaseResources();
	}

	private void ReleaseResources()
	{
		if (Interlocked.Exchange(ref _resourcesReleased, 1) != 0) return;
		_hdrConverter?.Dispose();
		_processor?.Dispose();
		TextureRingBuffer?.Dispose();
		_decoder?.Dispose();
		_windowsReader?.Dispose();
		_dxgiDevice?.Dispose();
		_wake.Dispose();
	}
}
