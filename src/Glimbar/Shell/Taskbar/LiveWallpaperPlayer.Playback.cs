using System;
using System.Diagnostics;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Common;
using SharpGen.Runtime;
using Vortice.DXGI;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class LiveWallpaperPlayer
{
	public void ResumePresentation()
	{
		_presentationEnabled.Set();
	}

	public void PausePresentation()
	{
		_presentationEnabled.Reset();
	}

	public void SetWallpaperColour(WallpaperColour colour)
	{
		_colour = colour;
		_reader?.SetWallpaperColour(colour);
	}

	public bool IsSuspended()
	{
		return _suspended;
	}

	public bool ConsumeResumeSignal()
	{
		return Interlocked.Exchange(ref _resumeSignal, 0) == 1;
	}

	private void SamplePresentationMode(IDXGISwapChain1 swapChain)
	{
		if (++_framesSinceModeCheck < 30)
		{
			return;
		}
		_framesSinceModeCheck = 0;
		try
		{
			_swapChainMedia ??= swapChain.QueryInterfaceOrNull<IDXGISwapChainMedia>();
			if (_swapChainMedia is not null)
			{
				FramePresentationMode compositionMode = _swapChainMedia.FrameStatisticsMedia.CompositionMode;
				if (compositionMode != _presentationMode)
				{
					_presentationMode = compositionMode;
					AppLogger.Log(string.Concat(str1: compositionMode switch
					{
						FramePresentationMode.Composed => "by the compositor, blended with what is above it",
						FramePresentationMode.Overlay => "on an overlay plane of the graphics card, not blended by the compositor",
						FramePresentationMode.CompositionFailure => "nowhere: the compositor failed to show it",
						_ => "in no way Windows will say",
					}, str0: "Live wallpaper: shown "));
				}
			}
		}
		catch (SharpGenException)
		{
			_presentationMode = null;
		}
	}

	private LiveWallpaperReader CreateReader(ID3D11Device device, IMFDXGIDeviceManager manager, double position, bool useNv12,
		Func<int, int, (int Width, int Height)> outputFor, bool trimWorkingSet = false)
	{
		LiveWallpaperReader reader = new LiveWallpaperReader(_videoPath, manager, device, outputFor, position, useNv12, trimWorkingSet);
		reader.SetWallpaperColour(_colour);
		reader.PlaybackUpdated += () =>
		{
			lock (_captureLock)
			{
				if (_disposed || reader != _reader) return;
				_frameAvailable.Set();
			}
			if (reader.LastError is not null) _requestRefresh();
		};
		return reader;
	}

	public void SuspendDecoder()
	{
		if (_suspended || _reader == null || !HasPresentedFrame || LastError != null || _device is not { } device)
		{
			return;
		}
		_resumeSeconds = GetPlaybackSeconds();
		_suspended = true;
		_presentationEnabled.Set();
		_frameAvailable.Set();
		Thread? presenter = _presenter;
		if (presenter != null && presenter.IsAlive && !presenter.Join(2000))
		{
			LastError = "the wallpaper's presenter did not stop in time";
			AppLogger.Log("Live wallpaper: " + LastError);
			_requestRefresh();
			return;
		}
		_presenter = null;
		_presentationEnabled.Reset();
		LiveWallpaperReader reader;
		lock (_captureLock)
		{
			ReleaseCaptureTextures();
			reader = _reader;
			_reader = null;
		}
		reader?.Dispose();
		lock (_captureLock)
		{
			ID3D11DeviceContext immediateContext = device.ImmediateContext;
			immediateContext.ClearState();
			immediateContext.Flush();
			try
			{
				using IDXGIDevice3? dxgiDevice = device.QueryInterfaceOrNull<IDXGIDevice3>();
				dxgiDevice?.Trim();
			}
			catch (Exception exception) when (exception is SharpGenException or InvalidCastException)
			{
				DiagnosticSink?.Invoke($"Live wallpaper: could not trim graphics memory ({exception.Message})");
			}
		}
		AppLogger.Log($"Live wallpaper: resting at {_resumeSeconds:0.0} s; the decoder is let go, its last picture stays on screen");
	}

	public bool TryResumeDecoder()
	{
		if (LastError is not null || _stopping) return false;
		if (!_suspended) return true;
		long timestamp = Stopwatch.GetTimestamp();
		try
		{
			if (_device is null || _deviceManager is null || _swapChain is null)
			{
				throw new InvalidOperationException("The wallpaper's graphics resources are unavailable");
			}
			var outputSize = _outputSize;
			LiveWallpaperReader reader = CreateReader(_device, _deviceManager, _resumeSeconds, _useNv12, (_, _) => outputSize);
			lock (_captureLock)
			{
				_reader = reader;
			}
			_lastPresentedAt = 0L;
			Volatile.Write(ref _minimumTimestamp, (long)(_resumeSeconds * TimeSpan.TicksPerSecond));
			Volatile.Write(ref _lastFrameTimestamp, (long)(_resumeSeconds * TimeSpan.TicksPerSecond));
			Volatile.Write(ref _warmupDeadline, Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2);
			Volatile.Write(ref _resumeStarted, timestamp);
			_suspended = false;
			_presenter = CreatePresenter(reader, _device, _swapChain);
			reader.Start();
			_presenter.Start();
			AppLogger.Log($"Live wallpaper: woke at {_resumeSeconds:0.0} s in {Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds:0} ms");
			return true;
		}
		catch (Exception exception)
		{
			LastError = $"could not open the video again ({exception.GetType().Name}: {exception.Message})";
			AppLogger.Log("Live wallpaper: " + LastError);
			return false;
		}
	}

	public void CheckReaderError()
	{
		LastError ??= _reader?.LastError;
	}
}
