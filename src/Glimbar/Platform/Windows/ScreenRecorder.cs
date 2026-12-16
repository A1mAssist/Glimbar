using System;
using System.Collections.Concurrent;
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
using Windows.Foundation;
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

	private const int StopFlushTimeoutMilliseconds = 8000;

	private const int SampleWorkerExitTimeoutMilliseconds = 2000;

	private readonly Func<double> _getElapsedSeconds;

	private readonly object _gate = new object();

	private readonly object _frameGate = new object();

	private readonly AutoResetEvent _frameAvailable = new AutoResetEvent(initialState: false);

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

	private CancellationTokenSource? _transcodeCancellation;

	private int _stopCancellationScheduled;

	private ConcurrentQueue<PendingSample>? _videoSamples;

	private ConcurrentQueue<PendingSample>? _audioSamples;

	private SemaphoreSlim? _videoSampleSignal;

	private SemaphoreSlim? _audioSampleSignal;

	private Thread? _videoSampleThread;

	private Thread? _audioSampleThread;

	private volatile bool _sampleWorkersStopping;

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

	private readonly record struct PendingSample(MediaStreamSourceSampleRequest Request, MediaStreamSourceSampleRequestDeferral Deferral);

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
		CancellationTokenSource? transcodeCancellation = null;
		if (!Monitor.TryEnter(_gate))
		{
			errorMessage = "The previous recording is still finishing.";
			return false;
		}
		try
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
			Volatile.Write(ref _stopCancellationScheduled, 0);
			transcodeCancellation = new CancellationTokenSource();
			_transcodeCancellation = transcodeCancellation;
			try
			{
				StartSampleWorkers();
			}
			catch (Exception exception)
			{
				_transcodeCancellation = null;
				transcodeCancellation.Dispose();
				ReleaseSampleWorkers();
				errorMessage = exception.Message;
				return false;
			}
			_recording = true;
			StartTimeSeconds = _getElapsedSeconds();
		}
		finally
		{
			Monitor.Exit(_gate);
		}
		_recordingTask = Task.Run(() => RecordAsync(transcodeCancellation));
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
		if (!_stopRequested.IsSet)
		{
			Volatile.Write(ref _stopTicks, RecordingSourceSet.GetMonotonicTime().Ticks);
			_stopRequested.Set();
		}
		if (Interlocked.Exchange(ref _stopCancellationScheduled, 1) == 0
			&& Volatile.Read(ref _transcodeCancellation) is { } cancellation)
		{
			try
			{
				cancellation.CancelAfter(StopFlushTimeoutMilliseconds);
			}
			catch (ObjectDisposedException)
			{
			}
		}
	}

	private void StartSampleWorkers()
	{
		_sampleWorkersStopping = false;
		ConcurrentQueue<PendingSample> videoSamples = _videoSamples = new ConcurrentQueue<PendingSample>();
		ConcurrentQueue<PendingSample> audioSamples = _audioSamples = new ConcurrentQueue<PendingSample>();
		SemaphoreSlim videoSignal = _videoSampleSignal = new SemaphoreSlim(0);
		SemaphoreSlim audioSignal = _audioSampleSignal = new SemaphoreSlim(0);
		_videoSampleThread = new Thread(() => RunSampleWorker(videoSamples, videoSignal, isAudio: false))
		{
			IsBackground = true,
			Name = "Glimbar recording video samples"
		};
		_audioSampleThread = new Thread(() => RunSampleWorker(audioSamples, audioSignal, isAudio: true))
		{
			IsBackground = true,
			Name = "Glimbar recording audio samples"
		};
		_videoSampleThread.Start();
		try
		{
			_audioSampleThread.Start();
		}
		catch
		{
			_sampleWorkersStopping = true;
			_videoSampleSignal.Release();
			ReleaseSampleWorkers();
			throw;
		}
	}

	private void StopSampleWorkers()
	{
		_sampleWorkersStopping = true;
		try { _videoSampleSignal?.Release(); } catch (Exception exception) when (exception is SemaphoreFullException or ObjectDisposedException) { }
		try { _audioSampleSignal?.Release(); } catch (Exception exception) when (exception is SemaphoreFullException or ObjectDisposedException) { }
		Thread? videoThread = _videoSampleThread;
		Thread? audioThread = _audioSampleThread;
		if (videoThread != null && !videoThread.Join(SampleWorkerExitTimeoutMilliseconds))
		{
			AppLogger.Log("Screen recording: the video sample worker did not stop in time");
		}
		if (audioThread != null && !audioThread.Join(SampleWorkerExitTimeoutMilliseconds))
		{
			AppLogger.Log("Screen recording: the audio sample worker did not stop in time");
		}
		CompleteRemainingSamples(_videoSamples);
		CompleteRemainingSamples(_audioSamples);
	}

	private void ReleaseSampleWorkers()
	{
		_videoSampleThread = null;
		_audioSampleThread = null;
		_videoSamples = null;
		_audioSamples = null;
		_videoSampleSignal?.Dispose();
		_audioSampleSignal?.Dispose();
		_videoSampleSignal = null;
		_audioSampleSignal = null;
	}

	private void RunSampleWorker(ConcurrentQueue<PendingSample> queue, SemaphoreSlim signal, bool isAudio)
	{
		try
		{
			while (true)
			{
				if (queue.TryDequeue(out PendingSample work))
				{
					DeliverSample(work, isAudio);
					continue;
				}
				if (_sampleWorkersStopping)
				{
					return;
				}
				try
				{
					signal.Wait(50);
				}
				catch (ObjectDisposedException)
				{
					return;
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: sample worker failed: " + exception);
			CompleteRemainingSamples(queue);
		}
	}

	private void DeliverSample(PendingSample work, bool isAudio)
	{
		MediaStreamSample? sample = null;
		try
		{
			sample = isAudio ? ReadAudioSample() : ReadVideoSample();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: sample failed: " + exception);
		}
		try
		{
			work.Request.Sample = sample;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: sample delivery failed: " + exception.Message);
		}
		finally
		{
			try
			{
				work.Deferral.Complete();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: sample deferral failed: " + exception.Message);
			}
		}
	}

	private static void CompleteRemainingSamples(ConcurrentQueue<PendingSample>? queue)
	{
		if (queue == null)
		{
			return;
		}
		while (queue.TryDequeue(out PendingSample work))
		{
			try
			{
				work.Request.Sample = null;
			}
			catch (Exception)
			{
			}
			try
			{
				work.Deferral.Complete();
			}
			catch (Exception)
			{
			}
		}
	}

	private async Task RecordAsync(CancellationTokenSource? cancellation)
	{
		string? error = null;
		try
		{
			if (_stopRequested.IsSet)
			{
				return;
			}
			GraphicsCaptureItem captureItem = CreateCaptureItem();
			SizeInt32 size = captureItem.Size;
			CreateGraphicsDevice();
			_framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(_graphicsDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
			_framePool.FrameArrived += OnFrameArrived;
			_captureSession = _framePool.CreateCaptureSession(captureItem);
			_captureSession.StartCapture();
			if (_stopRequested.IsSet)
			{
				error = "Screen recording stopped before it could start.";
				return;
			}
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
			if (_stopRequested.IsSet)
			{
				error = "Screen recording stopped before it could start.";
				return;
			}
			StorageFile storageFile = await (await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(OutputPath))).CreateFileAsync(Path.GetFileName(OutputPath), CreationCollisionOption.GenerateUniqueName);
			OutputPath = storageFile.Path;
			using IRandomAccessStream destination = await storageFile.OpenAsync(FileAccessMode.ReadWrite);
			if (_stopRequested.IsSet)
			{
				error = "Screen recording stopped before it could start.";
				return;
			}
			PrepareTranscodeResult transcode = await new MediaTranscoder
			{
				HardwareAccelerationEnabled = true
			}.PrepareMediaStreamSourceTranscodeAsync(_mediaSource, destination, profile);
			if (!transcode.CanTranscode)
			{
				throw new InvalidOperationException("The encoder refused this format: " + transcode.FailureReason);
			}
			AppLogger.Log($"Screen recording: {width}x{height} to {OutputPath}");
			IAsyncActionWithProgress<double> transcodeOperation = transcode.TranscodeAsync();
			if (cancellation == null)
			{
				await transcodeOperation;
			}
			else
			{
				await transcodeOperation.AsTask(cancellation.Token);
			}
			AppLogger.Log("Screen recording: closed " + OutputPath);
		}
		catch (OperationCanceledException)
		{
			AppLogger.Log("Screen recording: stop timed out; the encoder was cancelled");
			error = "Screen recording could not finish in time.";
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording failed: " + exception);
			error = exception.Message;
		}
		finally
		{
			RequestStop();
			StopSampleWorkers();
			lock (_gate)
			{
				try
				{
					ReleaseRecordingResources();
				}
				catch (Exception exception)
				{
					AppLogger.Log("Screen recording: cleanup failed: " + exception);
				}
				ReleaseSampleWorkers();
				if (ReferenceEquals(Interlocked.CompareExchange(ref _transcodeCancellation, null, cancellation), cancellation))
				{
					cancellation?.Dispose();
				}
				if (OutputPath.Length > 0)
				{
					try
					{
						FileInfo outputFile = new FileInfo(OutputPath);
						if (!outputFile.Exists || outputFile.Length == 0)
						{
							if (outputFile.Exists)
							{
								outputFile.Delete();
							}
							error ??= "Screen recording did not produce a video.";
						}
					}
					catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
					{
						AppLogger.Log("Screen recording: incomplete file cleanup failed: " + cleanupError.Message);
					}
				}
				_recording = false;
			}
			try
			{
				RecordingStateChanged?.Invoke();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: state handler failed: " + exception);
			}
			try
			{
				RecordingCompleted?.Invoke(OutputPath, error);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Screen recording: completion handler failed: " + exception);
			}
		}
	}

	private void OnSourceStarting(MediaStreamSource sender, MediaStreamSourceStartingEventArgs args)
	{
		TimeSpan timeSpan;
		lock (_frameGate)
		{
			timeSpan = WaitForFrame()?.SystemRelativeTime ?? RecordingSourceSet.GetMonotonicTime();
		}
		Volatile.Write(ref _startTicks, timeSpan.Ticks);
		args.Request.SetActualStartPosition(TimeSpan.Zero);
	}

	private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
	{
		MediaStreamSourceSampleRequest request = args.Request;
		bool isAudio = request.StreamDescriptor is AudioStreamDescriptor;
		if (_stopRequested.IsSet)
		{
			request.Sample = null;
			return;
		}
		ConcurrentQueue<PendingSample>? queue = isAudio ? _audioSamples : _videoSamples;
		SemaphoreSlim? signal = isAudio ? _audioSampleSignal : _videoSampleSignal;
		if (queue == null || signal == null || _sampleWorkersStopping)
		{
			request.Sample = null;
			return;
		}
		MediaStreamSourceSampleRequestDeferral deferral = request.GetDeferral();
		queue.Enqueue(new PendingSample(request, deferral));
		try
		{
			signal.Release();
		}
		catch (ObjectDisposedException)
		{
			try
			{
				request.Sample = null;
			}
			finally
			{
				deferral.Complete();
			}
		}
	}

	private MediaStreamSample? ReadVideoSample()
	{
		lock (_frameGate)
		{
			if (_stopRequested.IsSet || WaitForFrame() is not { } frame)
				return null;
			TimeSpan timestamp = frame.SystemRelativeTime - TimeSpan.FromTicks(Volatile.Read(ref _startTicks));
			MediaStreamSample sample = MediaStreamSample.CreateFromDirect3D11Surface(frame.Surface, timestamp > TimeSpan.Zero ? timestamp : TimeSpan.Zero);
			sample.Duration = TimeSpan.FromSeconds(1.0 / FrameRate);
			return sample;
		}
	}

	private Direct3D11CaptureFrame? WaitForFrame()
	{
		while (!_stopRequested.IsSet && _framePool is { } pool)
		{
			if (pool.TryGetNextFrame() is { } frame)
			{
				_currentFrame?.Dispose();
				_currentFrame = frame;
				return frame;
			}
			WaitHandle.WaitAny([_frameAvailable, _stopRequested.WaitHandle], 50);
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
		_audioSources?.Dispose();
		_audioSources = null;
		if (_mediaSource is { } mediaSource)
		{
			mediaSource.Starting -= OnSourceStarting;
			mediaSource.SampleRequested -= OnSampleRequested;
		}
		_mediaSource = null;
		lock (_frameGate)
		{
			_currentFrame?.Dispose();
			_currentFrame = null;
		}
		try
		{
			if (_graphicsDevice is IDisposable disposableGraphicsDevice)
			{
				disposableGraphicsDevice.Dispose();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: closing graphics device failed: " + exception.Message);
		}
		_graphicsDevice = null;
		try
		{
			_d3dDevice?.Dispose();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Screen recording: closing Direct3D device failed: " + exception.Message);
		}
		_d3dDevice = null;
	}

	public void Dispose()
	{
		RequestStop();
		try
		{
			_recordingTask?.Wait(TimeSpan.FromSeconds(2L));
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
