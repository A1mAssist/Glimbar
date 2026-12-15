using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using WinRT;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using Windows.Storage.Streams;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal sealed class ScreenRecorder : IDisposable
{
	[ComImport]
	[Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IScreenCaptureItemInterop
	{
		nint CreateForWindow(nint windowHandle, ref Guid interfaceId);

		nint CreateForMonitor(nint monitorHandle, ref Guid interfaceId);
	}

	private const uint MinBitrate = 4000000u;

	private const uint MaxBitrate = 40000000u;

	private const uint FrameRate = 30u;

	private readonly Func<double> _getElapsedSeconds;

	private readonly object _gate = new object();

	private readonly ManualResetEventSlim _frameAvailable = new ManualResetEventSlim(initialState: false);

	private readonly ManualResetEventSlim _stopRequested = new ManualResetEventSlim(initialState: false);

	private ID3D11Device? _d3dDevice;

	private IDirect3DDevice? _graphicsDevice;

	private Direct3D11CaptureFramePool? _framePool;

	private GraphicsCaptureSession? _captureSession;

	private Direct3D11CaptureFrame? _currentFrame;

	private MediaStreamSource? _mediaSource;

	private Task? _recordingTask;

	private volatile bool _recording;

	private RecordingSourceSet? _audioSources;

	private long _startTicks;

	private long _stopTicks;

	public double StartTimeSeconds { get; private set; }

	public string OutputPath { get; private set; } = "";

	public event Action<string, string?>? RecordingCompleted;

	public event Action? RecordingStateChanged;

	public event Action<string>? AudioWarning;

	public bool RecordMicrophone { get; set; } = true;

	public bool RecordPcSound { get; set; } = true;

	private static bool? _captureSupported;

	private static long _retrySupportCheckAt;

	public ScreenRecorder(Func<double> getElapsedSeconds)
	{
		_getElapsedSeconds = getElapsedSeconds;
	}

	public bool IsRecording()
	{
		return _recording;
	}

	public static bool IsCaptureSupported()
	{
		bool? supported = _captureSupported;
		if (supported.HasValue)
		{
			return supported == true;
		}
		if (Environment.TickCount64 < _retrySupportCheckAt)
		{
			return false;
		}
		try
		{
			supported = (_captureSupported = GraphicsCaptureSession.IsSupported());
			return supported.Value;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen capture check: " + exception.Message);
			_retrySupportCheckAt = Environment.TickCount64 + 30000;
			return false;
		}
	}

	public bool TryStartRecording(string outputFolder, out string errorMessage)
	{
		errorMessage = "";
		lock (_gate)
		{
			if (_recording)
			{
				errorMessage = "Already recording.";
				return false;
			}
			if (!IsCaptureSupported())
			{
				errorMessage = "Screen capture needs Windows 10 version 1903 or later.";
				return false;
			}
			try
			{
				Directory.CreateDirectory(outputFolder);
			}
			catch (Exception exception)
			{
				errorMessage = exception.Message;
				return false;
			}
			OutputPath = Path.Combine(outputFolder, $"Screen {DateTime.Now:yyyy-MM-dd HH-mm-ss}.mp4");
			_stopRequested.Reset();
			_frameAvailable.Reset();
			_recording = true;
			StartTimeSeconds = _getElapsedSeconds();
		}
		_recordingTask = Task.Run(RecordAsync);
		RecordingStateChanged?.Invoke();
		return true;
	}

	public void StopRecording()
	{
		if (_recording)
		{
			RequestStop();
		}
	}

	private void RequestStop()
	{
		Volatile.Write(ref _stopTicks, RecordingSourceSet.GetMonotonicTime().Ticks);
		_stopRequested.Set();
	}

	private async Task RecordAsync()
	{
		string? error = null;
		try
		{
			GraphicsCaptureItem captureItem = CreateCaptureItem();
			SizeInt32 size = captureItem.Size;
			CreateGraphicsDevice();
			_framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(_graphicsDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
			_framePool.FrameArrived += OnFrameArrived;
			_captureSession = _framePool.CreateCaptureSession(captureItem);
			_captureSession.StartCapture();
			uint width = (uint)size.Width;
			uint height = (uint)size.Height;
			uint encodedWidth = width & 0xFFFFFFFEu;
			uint encodedHeight = height & 0xFFFFFFFEu;
			MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
			profile.Video.Width = encodedWidth;
			profile.Video.Height = encodedHeight;
			profile.Video.Bitrate = Math.Clamp(encodedWidth * encodedHeight * 4, MinBitrate, MaxBitrate);
			profile.Video.FrameRate.Numerator = FrameRate;
			profile.Video.FrameRate.Denominator = 1u;
			VideoStreamDescriptor descriptor = new VideoStreamDescriptor(VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, width, height));
			if (StartAudioSources())
			{
				AudioEncodingProperties encodingProperties = AudioEncodingProperties.CreatePcm(48000u, 2u, 16u);
				profile.Audio = AudioEncodingProperties.CreateAac(48000u, 2u, 192000u);
				_mediaSource = new MediaStreamSource(descriptor, new AudioStreamDescriptor(encodingProperties))
				{
					BufferTime = TimeSpan.Zero
				};
			}
			else
			{
				profile.Audio = null;
				_mediaSource = new MediaStreamSource(descriptor)
				{
					BufferTime = TimeSpan.Zero
				};
			}
			_mediaSource.Starting += OnSourceStarting;
			_mediaSource.SampleRequested += OnSampleRequested;
			StorageFile storageFile = await (await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(OutputPath))).CreateFileAsync(Path.GetFileName(OutputPath), CreationCollisionOption.GenerateUniqueName);
			OutputPath = storageFile.Path;
			using IRandomAccessStream destination = await storageFile.OpenAsync(FileAccessMode.ReadWrite);
			PrepareTranscodeResult transcode = await new MediaTranscoder
			{
				HardwareAccelerationEnabled = true
			}.PrepareMediaStreamSourceTranscodeAsync(_mediaSource, destination, profile);
			if (!transcode.CanTranscode)
			{
				throw new InvalidOperationException("The encoder refused this format: " + transcode.FailureReason);
			}
			AppLogger.Log($"Screen recording: {width}x{height} to {OutputPath}");
			await transcode.TranscodeAsync();
			AppLogger.Log("Screen recording: closed " + OutputPath);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording failed: " + exception.Message);
			error = exception.Message;
		}
		finally
		{
			RequestStop();
			lock (_gate)
			{
				ReleaseRecordingResources();
				_recording = false;
			}
			RecordingStateChanged?.Invoke();
			RecordingCompleted?.Invoke(OutputPath, error);
		}
	}

	private void OnSourceStarting(MediaStreamSource sender, MediaStreamSourceStartingEventArgs args)
	{
		TimeSpan timeSpan = WaitForFrame()?.SystemRelativeTime ?? RecordingSourceSet.GetMonotonicTime();
		Volatile.Write(ref _startTicks, timeSpan.Ticks);
		args.Request.SetActualStartPosition(TimeSpan.Zero);
	}

	private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
	{
		MediaStreamSourceSampleRequest request = args.Request;
		MediaStreamSourceSampleRequestDeferral deferral = request.GetDeferral();
		bool isAudio = request.StreamDescriptor is AudioStreamDescriptor;
		Task.Run(() =>
		{
			try
			{
				request.Sample = (isAudio ? ReadAudioSample() : ReadVideoSample());
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: sample failed: " + exception.Message);
				request.Sample = null;
			}
			finally
			{
				deferral.Complete();
			}
		});
	}

	private MediaStreamSample? ReadVideoSample()
	{
		if (_stopRequested.IsSet || WaitForFrame() is not { } frame)
			return null;
		TimeSpan timestamp = frame.SystemRelativeTime - TimeSpan.FromTicks(Volatile.Read(ref _startTicks));
		return MediaStreamSample.CreateFromDirect3D11Surface(frame.Surface, timestamp > TimeSpan.Zero ? timestamp : TimeSpan.Zero);
	}

	private Direct3D11CaptureFrame? WaitForFrame()
	{
		while (_framePool is { } pool && !_stopRequested.IsSet)
		{
			_currentFrame?.Dispose();
			_currentFrame = null;
			_frameAvailable.Reset();
			if (pool.TryGetNextFrame() is { } frame)
			{
				_currentFrame = frame;
				return frame;
			}
			WaitHandle.WaitAny([_frameAvailable.WaitHandle, _stopRequested.WaitHandle]);
		}
		return null;
	}

	private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
	{
		_frameAvailable.Set();
	}

	private bool StartAudioSources()
	{
		if (!RecordMicrophone && !RecordPcSound)
		{
			return false;
		}
		_audioSources = new RecordingSourceSet();
		foreach (string warning in _audioSources.StartSources(RecordPcSound, RecordMicrophone))
			AudioWarning?.Invoke(warning);
		return _audioSources.HasActiveSources();
	}

	private MediaStreamSample? ReadAudioSample()
	{
		if (_audioSources is not { } sources)
			return null;
		var start = TimeSpan.FromTicks(Volatile.Read(ref _startTicks));
		if (sources.ReadNextPcmSample(start, GetStopTime) is not { } audio)
			return null;

		var (timestamp, samples) = audio;
		var sample = MediaStreamSample.CreateFromBuffer(samples.AsBuffer(), timestamp - start);
		sample.Duration = RecordingSourceSet.SampleDuration;
		return sample;
	}

	private TimeSpan? GetStopTime()
	{
		if (!_stopRequested.IsSet)
		{
			return null;
		}
		return TimeSpan.FromTicks(Volatile.Read(in _stopTicks));
	}

	private void CreateGraphicsDevice()
	{
		D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, new FeatureLevel[2]
		{
			FeatureLevel.Level_11_1,
			FeatureLevel.Level_11_0
		}, out ID3D11Device? device).CheckError();
		_d3dDevice = device ?? throw new InvalidOperationException("No Direct3D 11 device.");
		using IDXGIDevice dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
		Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var devicePointer));
		try
		{
			_graphicsDevice = MarshalInterface<IDirect3DDevice>.FromAbi(devicePointer);
		}
		finally
		{
			Marshal.Release(devicePointer);
		}
	}

	private static GraphicsCaptureItem CreateCaptureItem()
	{
		nint monitorHandle = MonitorFromPoint(new PixelPoint
		{
			X = 0,
			Y = 0
		}, 1u);
		IScreenCaptureItemInterop captureInterop = GraphicsCaptureItem.As<IScreenCaptureItemInterop>();
		Guid interfaceId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
		nint captureItemPointer = captureInterop.CreateForMonitor(monitorHandle, ref interfaceId);
		try
		{
			return MarshalInterface<GraphicsCaptureItem>.FromAbi(captureItemPointer);
		}
		finally
		{
			Marshal.Release(captureItemPointer);
		}
	}

	private void ReleaseRecordingResources()
	{
		_audioSources?.Dispose();
		_audioSources = null;
		try
		{
			_captureSession?.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: closing capture session failed: " + exception.Message);
		}
		_captureSession = null;
		if (_framePool is { } pool)
		{
			try
			{
				pool.FrameArrived -= OnFrameArrived;
				pool.Dispose();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: closing frame pool failed: " + exception.Message);
			}
		}
		_framePool = null;
		_currentFrame?.Dispose();
		_currentFrame = null;
		if (_mediaSource is { } mediaSource)
		{
			mediaSource.Starting -= OnSourceStarting;
			mediaSource.SampleRequested -= OnSampleRequested;
		}
		_mediaSource = null;
		_graphicsDevice = null;
		_d3dDevice?.Dispose();
		_d3dDevice = null;
	}

	public void Dispose()
	{
		RequestStop();
		try
		{
			_recordingTask?.Wait(TimeSpan.FromSeconds(5L));
		}
		catch (AggregateException exception)
		{
			AppLogger.Log("Screen recording: shutdown failed: " + exception.GetBaseException().Message);
		}
	}

	[DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice", ExactSpelling = true)]
	private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

	[DllImport("user32.dll", EntryPoint = "MonitorFromPoint")]
	private static extern nint MonitorFromPoint(PixelPoint point, uint flags);
}
