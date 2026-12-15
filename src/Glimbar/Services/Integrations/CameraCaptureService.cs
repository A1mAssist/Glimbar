using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using WinRT;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Glimbar.Services.Integrations;

internal sealed class CameraCaptureService : IDisposable
{
	private readonly object _syncRoot = new object();

	private MediaCapture? _capture;

	private MediaFrameReader? _reader;

	private CameraFrame? _latestFrame;

	private long _frameVersion;

	private bool _startInProgress;

	private bool _disposed;

	public CameraState State { get; private set; }

	private readonly byte[]?[] _frameBuffers = new byte[4][];

	private int _nextBuffer;

	public event Action? Changed;

	private int _generation;

	public CameraFrame? CameraFrame => Volatile.Read(in _latestFrame);

	public void StartCapture()
	{
		int generation;
		lock (_syncRoot)
		{
			if (_disposed || State != CameraState.Off)
			{
				return;
			}
			State = CameraState.Starting;
			if (_startInProgress)
			{
				return;
			}
			_startInProgress = true;
			generation = _generation;
		}
		_ = StartAsync(generation);
	}

	private async Task StartAsync(int generation)
	{
		try
		{
			DeviceInformationCollection cameras = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
			if (cameras.Count == 0)
			{
				ReportStartFailure(generation, CameraState.NoCamera, "no camera on this machine");
				return;
			}
			MediaCapture mediaCapture = new MediaCapture();
			await mediaCapture.InitializeAsync(new MediaCaptureInitializationSettings
			{
				VideoDeviceId = cameras[0].Id,
				StreamingCaptureMode = StreamingCaptureMode.Video,
				MemoryPreference = MediaCaptureMemoryPreference.Cpu,
				SharingMode = MediaCaptureSharingMode.ExclusiveControl
			});
			MediaFrameSource? videoSource = mediaCapture.FrameSources.Values.FirstOrDefault(source => source.Info.MediaStreamType == MediaStreamType.VideoPreview)
				?? mediaCapture.FrameSources.Values.FirstOrDefault(source => source.Info.MediaStreamType == MediaStreamType.VideoRecord);
			if (videoSource is null)
			{
				mediaCapture.Dispose();
				ReportStartFailure(generation, CameraState.Failed, "camera has no preview stream");
				return;
			}
			MediaFrameReader reader = await mediaCapture.CreateFrameReaderAsync(videoSource, MediaEncodingSubtypes.Bgra8);
			reader.FrameArrived += OnFrameArrived;
			MediaFrameReaderStartStatus startStatus = await reader.StartAsync();
			if (startStatus != MediaFrameReaderStartStatus.Success)
			{
				reader.FrameArrived -= OnFrameArrived;
				reader.Dispose();
				mediaCapture.Dispose();
				ReportStartFailure(generation, CameraState.Failed, $"frame reader would not start ({startStatus})");
				return;
			}
			bool restartRequested;
			int currentGeneration;
			lock (_syncRoot)
			{
				if (!_disposed && generation == _generation)
				{
					_capture = mediaCapture;
					_reader = reader;
					_startInProgress = false;
					State = CameraState.Running;
					return;
				}
				restartRequested = !_disposed && State == CameraState.Starting;
				_startInProgress = restartRequested;
				currentGeneration = _generation;
			}
			reader.FrameArrived -= OnFrameArrived;
			try
			{
				await reader.StopAsync();
			}
			finally
			{
				reader.Dispose();
				mediaCapture.Dispose();
			}
			if (restartRequested)
			{
				await StartAsync(currentGeneration);
			}
		}
		catch (UnauthorizedAccessException)
		{
			ReportStartFailure(generation, CameraState.Denied, "camera access is blocked in Windows privacy settings");
		}
		catch (Exception startError)
		{
			ReportStartFailure(generation, CameraState.Failed, startError.Message);
		}
	}

	private void ReportStartFailure(int generation, CameraState state, string reason)
	{
		bool restartRequested;
		int currentGeneration;
		lock (_syncRoot)
		{
			if (generation != _generation && !_disposed)
			{
				restartRequested = State == CameraState.Starting;
				_startInProgress = restartRequested;
			}
			else
			{
				_startInProgress = false;
				State = state;
				restartRequested = false;
			}
			currentGeneration = _generation;
		}
		AppLogger.Log("Camera mirror unavailable: " + reason);
		if (restartRequested)
		{
			_ = StartAsync(currentGeneration);
		}
		else
		{
			Changed?.Invoke();
		}
	}

	private void OnFrameArrived(MediaFrameReader reader, MediaFrameArrivedEventArgs e)
	{
		try
		{
			using MediaFrameReference mediaFrameReference = reader.TryAcquireLatestFrame();
			SoftwareBitmap? softwareBitmap = mediaFrameReference?.VideoMediaFrame?.SoftwareBitmap;
			if (softwareBitmap is null)
			{
				return;
			}
			using SoftwareBitmap? converted = softwareBitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8
				? null
				: SoftwareBitmap.Convert(softwareBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
			PublishFrame(converted ?? softwareBitmap);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Camera frame dropped: " + exception.Message);
		}
	}

	private unsafe void PublishFrame(SoftwareBitmap bitmap)
	{
		using BitmapBuffer bitmapBuffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
		using IMemoryBufferReference bufferReference = bitmapBuffer.CreateReference();
		bufferReference.As<IMemoryBufferByteAccess>().GetBuffer(out var pixels, out var capacityBytes);
		BitmapPlaneDescription planeDescription = bitmapBuffer.GetPlaneDescription(0);
		int frameBytes = planeDescription.Height * planeDescription.Stride;
		int bufferIndex = _nextBuffer;
		_nextBuffer = (bufferIndex + 1) % _frameBuffers.Length;
		byte[]? existingBuffer = _frameBuffers[bufferIndex];
		byte[] frameBuffer = ((existingBuffer != null && existingBuffer.Length == frameBytes) ? existingBuffer : (_frameBuffers[bufferIndex] = new byte[frameBytes]));
		Marshal.Copy((nint)(pixels + planeDescription.StartIndex), frameBuffer, 0, Math.Min(frameBuffer.Length, (int)capacityBytes - planeDescription.StartIndex));
		long version = Interlocked.Increment(ref _frameVersion);
		Volatile.Write(ref _latestFrame, new CameraFrame(frameBuffer, planeDescription.Width, planeDescription.Height, planeDescription.Stride, version));
		if (version == 1)
		{
			AppLogger.Log($"Camera mirror: {planeDescription.Width}x{planeDescription.Height} stride {planeDescription.Stride}, mean luminance {EstimateLuminance(frameBuffer):0}");
		}
		Changed?.Invoke();
	}

	private static double EstimateLuminance(byte[] bgraPixels)
	{
		long sum = 0L;
		int sampleCount = 0;
		for (int index = 0; index + 2 < bgraPixels.Length; index += 256)
		{
			sum += (bgraPixels[index] + bgraPixels[index + 1] + bgraPixels[index + 2]) / 3;
			sampleCount++;
		}
		if (sampleCount != 0)
		{
			return (double)sum / (double)sampleCount;
		}
		return 0.0;
	}

	public void StopCapture()
	{
		MediaFrameReader? reader;
		MediaCapture? capture;
		lock (_syncRoot)
		{
			if (State is not (CameraState.Starting or CameraState.Running) && _reader is null && _capture is null && _latestFrame is null)
			{
				return;
			}
			reader = _reader;
			capture = _capture;
			_reader = null;
			_capture = null;
			_generation++;
			if (State is CameraState.Starting or CameraState.Running)
			{
				State = CameraState.Off;
			}
		}
		if (reader is not null)
		{
			reader.FrameArrived -= OnFrameArrived;
		}
		Volatile.Write(ref _latestFrame, null);
		Array.Clear(_frameBuffers);
		if (reader is not null || capture is not null)
			ReleaseCapture(reader, capture);
	}

	private static void ReleaseCapture(MediaFrameReader? reader, MediaCapture? capture)
	{
		Task.Run(async () =>
		{
			try
			{
				using (capture)
				using (reader)
				{
					if (reader is not null)
						await reader.StopAsync();
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Camera stop failed: " + exception.Message);
			}
		});
	}

	public void ResetErrorState()
	{
		lock (_syncRoot)
		{
			if (State is CameraState.NoCamera or CameraState.Denied or CameraState.Failed)
			{
				State = CameraState.Off;
			}
		}
	}

	public void Dispose()
	{
		_disposed = true;
		StopCapture();
	}
}
