using System;
using System.Diagnostics;
using System.Threading;
using Glimbar.App;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class LiveWallpaperPlayer
{
	private Thread CreatePresenter(LiveWallpaperReader reader, ID3D11Device device, IDXGISwapChain1 swapChain)
	{
		return new Thread(() => PresentFrames(reader, device, swapChain))
		{
			IsBackground = true,
			Name = "Wallpaper present"
		};
	}

	private void PresentFrames(LiveWallpaperReader reader, ID3D11Device device, IDXGISwapChain1 swapChain)
	{
		TextureRingBuffer frames = reader.TextureRingBuffer;
		long originClock = 0L;
		long originMedia = 0L;
		bool clockStarted = false;
		int runFrames = 0;
		try
		{
			while (!_stopping && !_suspended)
			{
				if (!_presentationEnabled.IsSet && HasPresentedFrame)
				{
					clockStarted = false;
					_presentationEnabled.Wait(250);
					continue;
				}
				if (!frames.TryPeekTimestamp(out var frameTime))
				{
					_frameAvailable.WaitOne(50);
					continue;
				}
				long minimumTime = Volatile.Read(in _minimumTimestamp);
				if (IsPrerollFrame(frameTime, minimumTime))
				{
					frames.SkipFrame();
					reader.NotifyFrameConsumed();
					continue;
				}
				if (minimumTime != 0L)
				{
					Volatile.Write(ref _minimumTimestamp, 0L);
				}
				if (!clockStarted)
				{
					long warmupDeadline = Volatile.Read(in _warmupDeadline);
					if (warmupDeadline != 0L)
					{
						if (frames.GetCount() < frames.GetCapacity() && Stopwatch.GetTimestamp() < warmupDeadline)
						{
							_frameAvailable.WaitOne(20);
							continue;
						}
						Volatile.Write(ref _warmupDeadline, 0L);
					}
					originClock = Stopwatch.GetTimestamp();
					originMedia = frameTime;
					clockStarted = true;
				}
				long dueAt = originClock + ToStopwatchTicks(frameTime - originMedia);
				Volatile.Write(ref _nextDueAt, dueAt);
				long lateness = Stopwatch.GetTimestamp() - dueAt;
				long frameDuration = ToStopwatchTicks(reader.FrameDurationTicks);
				if (ShouldDropFrame(lateness, frameDuration, frames.GetCount()))
				{
					frames.SkipFrame();
					Interlocked.Increment(ref _droppedFrames);
					reader.NotifyFrameConsumed();
					continue;
				}
				if (lateness < 0)
				{
					WaitForFrame(-lateness);
				}
				if (_stopping || _suspended)
				{
					break;
				}
				if (frames.DequeueFrame() is not { } frame)
				{
					continue;
				}
				reader.NotifyFrameConsumed();
				using (ID3D11Texture2D backBuffer = swapChain.GetBuffer<ID3D11Texture2D>(0u))
				{
					device.ImmediateContext.CopyResource(backBuffer, frame.Texture);
				}
				swapChain.Present(1u, PresentFlags.None);
				SamplePresentationMode(swapChain);
				long presentedAt = Stopwatch.GetTimestamp();
				if (_presentationEnabled.IsSet && _lastPresentedAt != 0L && Interlocked.Read(in _renderedFrames) > 10)
				{
					double gapMs = (double)(presentedAt - _lastPresentedAt) * 1000.0 / (double)Stopwatch.Frequency;
					if (gapMs > Volatile.Read(in _peakJitterMs))
					{
						Volatile.Write(ref _peakJitterMs, gapMs);
					}
					if (gapMs > 40.0)
					{
						Action<string>? report = DiagnosticSink;
						if (report != null)
						{
							report($"gap {gapMs:0} ms between presents, {runFrames} frames into this run, {frames.GetCount()} in hand, frame at {(double)frame.Time / TimeSpan.TicksPerSecond:0.00} s");
						}
					}
				}
				_lastPresentedAt = (_presentationEnabled.IsSet ? presentedAt : 0);
				if (_failureDelaySeconds is double failureDelay)
				{
					if (_firstPresentation == 0L)
					{
						_firstPresentation = presentedAt;
					}
					if (Stopwatch.GetElapsedTime(_firstPresentation, presentedAt).TotalSeconds >= failureDelay)
					{
						throw new InvalidOperationException("a test, GLIMBAR_TEST_WALLPAPER");
					}
				}
				Volatile.Write(ref _lastFrameTimestamp, frame.Time);
				Interlocked.Increment(ref _renderedFrames);
				if (runFrames++ == 0)
				{
					long resumeStarted = Interlocked.Exchange(ref _resumeStarted, 0L);
					if (resumeStarted != 0L)
					{
						AppLogger.Log($"Live wallpaper: moving again {Stopwatch.GetElapsedTime(resumeStarted).TotalMilliseconds:0} ms after waking");
						Interlocked.Exchange(ref _resumeSignal, 1);
						_requestRefresh();
					}
				}
				if (!HasPresentedFrame)
				{
					HasPresentedFrame = true;
					_requestRefresh();
				}
				if (!_presentationEnabled.IsSet)
				{
					clockStarted = false;
				}
			}
		}
		catch (Exception exception)
		{
			if (_stopping || _suspended) return;
			LastError = $"the video stopped showing ({exception.GetType().Name}: {exception.Message})";
			AppLogger.Log("Live wallpaper: " + LastError);
			_requestRefresh();
		}
	}

	// Media Foundation uses 100 ns ticks. Widen before multiplication for long-running loops.
	internal static long ToStopwatchTicks(long mediaTicks) =>
		(long)((Int128)mediaTicks * Stopwatch.Frequency / TimeSpan.TicksPerSecond);

	internal static bool IsPrerollFrame(long timestamp, long minimum) =>
		timestamp < minimum && (Int128)minimum - timestamp <= 5 * TimeSpan.TicksPerSecond;

	internal static bool ShouldDropFrame(long lateness, long duration, int queuedFrames) =>
		queuedFrames > 1 && lateness > 2 * duration;

	private void WaitForFrame(long clockTicks)
	{
		long delayTicks = (long)((Int128)clockTicks * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
		if (delayTicks <= 0) return;
		if (_frameTimer != 0)
		{
			long relativeDelay = -delayTicks;
			if (SetWaitableTimer(_frameTimer, ref relativeDelay, 0, 0, 0, false))
			{
				WaitForSingleObject(_frameTimer, 1000u);
				return;
			}
		}
		Thread.Sleep(TimeSpan.FromTicks(delayTicks));
	}
}
