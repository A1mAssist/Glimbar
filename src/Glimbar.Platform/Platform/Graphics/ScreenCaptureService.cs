using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using Glimbar.Platform.Interop;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Mathematics;
using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Graphics;

internal sealed class ScreenCaptureService : IDisposable
{
	public const float DefaultBlurSigma = 2.2f;

	private readonly Thread _captureThread;

	private volatile bool _running = true;

	private volatile GlassBackdrop? _currentBackdrop;

	private readonly Dictionary<GlassBackdrop, int> _frameReferenceCounts = new Dictionary<GlassBackdrop, int>(ReferenceEqualityComparer.Instance);

	private readonly AutoResetEvent _captureSignal = new AutoResetEvent(initialState: false);

	private (int X, int Y, int W, int H) _captureBounds;

	private (int X, int Y, int W, int H)? _cropBounds;

	private volatile bool _cropChanged;

	private const double DuplicationRetryDelaySeconds = 30.0;

	private const double PausedDuplicationReleaseDelaySeconds = 10.0;

	public double IdleFps { get; set; } = 12.0;

	private const double ActiveCaptureTimeBudgetFraction = 0.12;

	private const double IdleCaptureTimeBudgetFraction = 0.04;

	private const double UnchangedFrameRateLimit = 4.0;

	private const double MinimumAdaptiveFrameRate = 2.0;

	private const double UnchangedFrameThresholdSeconds = 3.0;

	private const double WallpaperVisibilityCheckIntervalSeconds = 1.0;

	public static double QualityScale { get; set; } = 1.0;

	public float BlurSigma { get; set; } = 2.2f;

	public float BlurScale { get; set; } = 1f;

	public bool UseVolumeBasedBlur { get; set; }

	private readonly object _gate = new object();

	public event Action? BackdropChanged;

	public double TargetFps { get; set; } = 30.0;

	private volatile bool _paused;

	private static volatile bool _pausedForScreenshot;

	private static volatile bool _pausedForCardRecorder;

	public static volatile int WallpaperFrameIntervalMs = 83;

	private static int _capturesInProgress;

	public int Padding { get; set; }

	private readonly Func<(int X, int Y, int W, int H)>? _regionSource;

	private nint _waitableTimer;

	private nint[]? _waitHandles;

	private static int _duplicationRetryLogCount;

	public bool FreezeBackdrop { get; set; }

	private static int _blackBlockFallbackLogCount;

	private readonly BlackFrameHold _blackFrameHold = new();

	private const string GlassLogTag = "glass";

	private const double ResumeTraceDurationSeconds = 1.5;

	private const long SlowResumeThresholdMs = 250L;

	private static int _resumeLogCount;

	public GlassBackdrop? CurrentBackdrop => _currentBackdrop;

	public CapturedFrame AcquireFrame()
	{
		lock (_gate)
		{
			GlassBackdrop? backdrop = _currentBackdrop;
			if (backdrop is null)
			{
				return default;
			}
			_frameReferenceCounts[backdrop] = _frameReferenceCounts.GetValueOrDefault(backdrop) + 1;
			return new CapturedFrame(this, backdrop);
		}
	}

	internal void ReleaseFrame(GlassBackdrop? backdrop)
	{
		if (backdrop is null)
		{
			return;
		}
		lock (_gate)
		{
			if (!_frameReferenceCounts.TryGetValue(backdrop, out var references))
			{
				return;
			}
			if (references > 1)
			{
				_frameReferenceCounts[backdrop] = references - 1;
				return;
			}
			_frameReferenceCounts.Remove(backdrop);
			if ((object)backdrop != _currentBackdrop)
			{
				backdrop.Image.Dispose();
			}
		}
	}

	public bool IsPaused()
	{
		return _paused;
	}

	public void SetPaused(bool paused)
	{
		bool wasPaused = _paused;
		_paused = paused;
		if (wasPaused && !paused && _running)
		{
			_captureSignal.Set();
		}
	}

	public static bool IsPausedForScreenshot()
	{
		return _pausedForScreenshot;
	}

	public static void SetPausedForScreenshot(bool paused)
	{
		_pausedForScreenshot = paused;
	}

	public static bool IsPausedForCardRecorder()
	{
		return _pausedForCardRecorder;
	}

	public static void SetPausedForCardRecorder(bool paused)
	{
		_pausedForCardRecorder = paused;
	}

	private static bool IsCaptureSuppressed()
	{
		if (!_pausedForScreenshot)
		{
			return _pausedForCardRecorder;
		}
		return true;
	}

	public static async Task<bool> WaitForCapturesToFinishAsync(TimeSpan timeout)
	{
		long deadline = GetTimestamp() + SecondsToStopwatchTicks(timeout.TotalSeconds);
		while (Volatile.Read(in _capturesInProgress) > 0)
		{
			if (GetTimestamp() >= deadline)
			{
				return false;
			}
			await Task.Delay(4).ConfigureAwait(continueOnCapturedContext: false);
		}
		return true;
	}

	public ScreenCaptureService(Func<(int X, int Y, int W, int H)> regionSource)
		: this(0, 0, 0, 0)
	{
		_regionSource = regionSource;
	}

	public ScreenCaptureService(int x, int y, int width, int height)
	{
		_captureBounds = (X: x, Y: y, W: width, H: height);
		_captureThread = new Thread(RunCaptureLoop)
		{
			IsBackground = true,
			Name = "Glimbar glass backdrop",
			Priority = ThreadPriority.BelowNormal
		};
		_captureThread.Start();
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		lock (_gate)
		{
			_captureBounds = (X: x, Y: y, W: width, H: height);
		}
	}

	public void SetCrop((int X, int Y, int W, int H)? shown)
	{
		lock (_gate)
		{
			if (shown == _cropBounds)
			{
				return;
			}
			_cropBounds = shown;
		}
		_cropChanged = true;
		_captureSignal.Set();
	}

	internal static long GetTimestamp()
	{
		return Stopwatch.GetTimestamp();
	}

	internal static long SecondsToStopwatchTicks(double seconds)
	{
		return (long)(seconds * (double)Stopwatch.Frequency);
	}

	private void WaitForCaptureSignalOrTimeoutMilliseconds(int timeoutMs)
	{
		_captureSignal.WaitOne(timeoutMs);
	}

	private void WaitForCaptureSignalOrTimeoutTicks(long timeoutTicks)
	{
		int timeoutMs = (int)Math.Ceiling((double)timeoutTicks * 1000.0 / (double)Stopwatch.Frequency);
		if (_waitableTimer == 0)
		{
			_waitableTimer = Win32NativeApi.CreateWaitableTimerEx((nint)0, (nint)0, 2u, 2031619u);
			if (_waitableTimer != 0)
			{
				_waitHandles = [_captureSignal.SafeWaitHandle.DangerousGetHandle(), _waitableTimer];
			}
		}
		long relativeDueTime = -(long)((double)timeoutTicks * 10000000.0 / (double)Stopwatch.Frequency);
		if (_waitableTimer == 0 || relativeDueTime >= 0 || !Win32NativeApi.SetWaitableTimer(_waitableTimer, ref relativeDueTime, 0, 0, 0, false))
		{
			WaitForCaptureSignalOrTimeoutMilliseconds(timeoutMs);
			return;
		}
		WaitForMultipleObjects(2u, _waitHandles!, false, (uint)(timeoutMs + 50));
	}

	[DllImport("kernel32.dll", EntryPoint = "WaitForMultipleObjects")]
	private static extern uint WaitForMultipleObjects(uint count, nint[] handles, [MarshalAs(UnmanagedType.Bool)] bool waitAll, uint timeoutMs);

	private void RunCaptureLoop()
	{
		DesktopDuplicationCoordinator? duplication = null;
		GdiScreenCapture? screenCopy = null;
		SeeThroughWindowCapture? windowCapture = null;
		long retryAtTicks = 0L;
		string lastMonitorDevice = "";
		int duplicationFailures = 0;
		long? pauseStartedAt = null;
		long lastCapture = 0L;
		int failures = 0;
		int unchangedFrames = 0;
		bool traceEnabled = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		double averageSeconds = 0.0;
		long lastChangeTime = GetTimestamp();
		(float Sigma, float Scale) blur = (BlurSigma, BlurScale);
		long readCount = 0L;
		long newFrameCount = 0L;
		long readTicks = 0L;
		long nextTraceTime = GetTimestamp() + SecondsToStopwatchTicks(3.0);
		bool overWallpaper = false;
		bool? overlayDetected = null;
		long nextWallpaperCheck = 0L;
		WindowBackdropCapture? wallpaperCapture = null;
		long resumeTime = 0L;
		int resumeAttempts = 0;
		int blackFrames = 0;
		int replacedFrames = 0;
		long resumeTraceStart = 0L;
		object? previousSource = null;
		WallpaperHostWindows? previousPlayer = null;
		(int, int, int, int) previousBounds = default;
		(int, int, int, int)? previousCrop = null;
		bool wasFrozen = false;
		while (_running)
		{
			try
			{
				if (IsCaptureSuppressed())
				{
					_blackFrameHold.CancelDeadline();
					previousSource = null;
					WaitForCaptureSignalOrTimeoutMilliseconds(40);
					continue;
				}
				if (IsPaused())
				{
					if (!pauseStartedAt.HasValue)
					{
						_blackFrameHold.CancelDeadline();
						previousSource = null;
						pauseStartedAt = GetTimestamp();
						screenCopy?.DisposeNativeResources();
						windowCapture?.ReleaseBuffers();
						wallpaperCapture?.ReleaseBuffers();
					}
					else if (duplication != null && GetTimestamp() - pauseStartedAt > SecondsToStopwatchTicks(PausedDuplicationReleaseDelaySeconds))
					{
						duplication.Dispose();
						duplication = null;
					}
					WaitForCaptureSignalOrTimeoutMilliseconds(250);
					continue;
				}
				if (pauseStartedAt.HasValue)
				{
					unchangedFrames = 0;
					lastChangeTime = GetTimestamp();
					nextWallpaperCheck = 0L;
					_blackFrameHold.Resume();
					resumeTime = (resumeTraceStart = GetTimestamp());
					resumeAttempts = (blackFrames = (replacedFrames = 0));
				}
				pauseStartedAt = null;
				(int, int, int, int)? region = null;
				(int, int, int, int) bounds;
				if (_regionSource != null)
				{
					bounds = _regionSource();
				}
				else
				{
					lock (_gate)
					{
						bounds = _captureBounds;
						region = _cropBounds;
					}
				}
				if (bounds.Item3 < 2 || bounds.Item4 < 2)
				{
					previousSource = null;
					WaitForCaptureSignalOrTimeoutMilliseconds(100);
					continue;
				}
				(int X, int Y, int W, int H) visibleBounds = bounds;
				bounds = PadAndClipToVirtualScreen(bounds, Padding);
				int centerX = bounds.Item1 + bounds.Item3 / 2;
				int centerY = bounds.Item2 + bounds.Item4 / 2;
				if (WindowCaptureService.IsWindowCaptureEnabled())
				{
					if (windowCapture == null)
					{
						windowCapture = new SeeThroughWindowCapture();
						duplication?.Dispose();
						duplication = null;
						screenCopy?.DisposeNativeResources();
						screenCopy = null;
					}
				}
				else if (windowCapture != null)
				{
					windowCapture.Dispose();
					windowCapture = null;
				}
				if (duplication != null && !duplication.ContainsPoint(centerX, centerY))
				{
					duplication.Dispose();
					duplication = null;
				}
				if (windowCapture == null && duplication == null)
				{
					string monitorDevice = Win32NativeApi.GetMonitorAtPoint(centerX, centerY)?.Device ?? "";
					if (monitorDevice != lastMonitorDevice)
					{
						lastMonitorDevice = monitorDevice;
						retryAtTicks = 0L;
					}
					if (screenCopy == null || (GetTimestamp() >= retryAtTicks && !DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice)))
					{
						DesktopDuplicationCoordinator? candidate = TryAcquireDesktopDuplication(centerX, centerY, monitorDevice, ref retryAtTicks);
						if (candidate != null)
						{
							screenCopy?.Dispose();
							screenCopy = null;
							duplication = candidate;
							averageSeconds = 0.0;
						}
						else if (screenCopy == null)
						{
							screenCopy = new GdiScreenCapture();
						}
					}
				}
				bool idle = (double)unchangedFrames > TargetFps;
				double frameRate = (idle ? Math.Min(IdleFps, TargetFps) : TargetFps);
				if ((double)(GetTimestamp() - lastChangeTime) / (double)Stopwatch.Frequency > 3.0)
				{
					frameRate = Math.Min(frameRate, UnchangedFrameRateLimit);
				}
				var playerSource = WallpaperHostWindows.Current;
				if (!ReferenceEquals(previousPlayer, playerSource))
				{
					nextWallpaperCheck = 0;
					overWallpaper = false;
					overlayDetected = null;
				}
				if (playerSource is not null)
				{
					if (GetTimestamp() >= nextWallpaperCheck)
					{
						overWallpaper = OverlayWindowLocator.IsPointUncovered(centerX, centerY);
						overlayDetected = null;
						nextWallpaperCheck = GetTimestamp() + SecondsToStopwatchTicks(1.0);
					}
					if (overWallpaper)
					{
						frameRate = Math.Min(frameRate, 1000.0 / (double)Math.Max(1, WallpaperFrameIntervalMs));
					}
				}
				if (averageSeconds > 0.0)
				{
					frameRate = Math.Min(frameRate, Math.Max(MinimumAdaptiveFrameRate,
						(idle ? IdleCaptureTimeBudgetFraction : ActiveCaptureTimeBudgetFraction) * QualityScale / averageSeconds));
				}
				long frameIntervalTicks = (long)((double)Stopwatch.Frequency / Math.Max(1.0, frameRate));
				long remainingTicks = lastCapture + frameIntervalTicks - GetTimestamp();
				while (remainingTicks > 0 && _running && !_cropChanged)
				{
					WaitForCaptureSignalOrTimeoutTicks(remainingTicks);
					remainingTicks = lastCapture + frameIntervalTicks - GetTimestamp();
				}
				if (!_running)
				{
					break;
				}
				if (_cropChanged)
				{
					_cropChanged = false;
					lock (_gate)
					{
						region = _cropBounds;
					}
				}
				GlassBlurLook glassBlurLook = DisplayColorFilter.BlurLook;
				(float Sigma, float Scale) requestedBlur = UseVolumeBasedBlur
					? (glassBlurLook.Sigma, glassBlurLook.Scale)
					: (BlurSigma, BlurScale);
				object? source = (object?)windowCapture ?? (object?)screenCopy ?? duplication;
				bool frozen = FreezeBackdrop;
				bool changed = requestedBlur != blur || !ReferenceEquals(previousSource, source) ||
					!ReferenceEquals(previousPlayer, playerSource) || previousBounds != bounds || previousCrop != region || wasFrozen != frozen;
				if (changed)
				{
					_blackFrameHold.CancelDeadline();
					previousSource = source;
					previousPlayer = playerSource;
					previousBounds = bounds;
					previousCrop = region;
					wasFrozen = frozen;
					blur = requestedBlur;
				}
				// The backend remembered a frame we withheld. Read it once more even on a static desktop.
				if (changed || _blackFrameHold.NeedsRead(Environment.TickCount64))
				{
					screenCopy?.InvalidateFrameFingerprint();
					duplication?.ResetFrameFingerprint();
					windowCapture?.ResetFrameFingerprint();
				}
				long readStart = GetTimestamp();
				Interlocked.Increment(ref _capturesInProgress);
				GlassBackdrop? backdrop;
				double captureSeconds;
				try
				{
					if (IsCaptureSuppressed() || IsPaused()) continue;
					if (windowCapture is not null)
					{
						backdrop = windowCapture.CaptureGlassBackdrop(bounds, blur.Sigma, blur.Scale);
						captureSeconds = windowCapture.CaptureDurationSeconds;
					}
					else if (screenCopy is not null)
					{
						backdrop = screenCopy.CaptureGlassBackdrop(bounds, blur.Sigma, blur.Scale);
						captureSeconds = screenCopy.LastCaptureSeconds;
					}
					else if (duplication is not null)
					{
						backdrop = duplication.CaptureGlassBackdrop(region ?? bounds, bounds, blur.Sigma, blur.Scale);
						captureSeconds = duplication.LastCaptureSeconds;
					}
					else
					{
						throw new InvalidOperationException("No screen capture source is available.");
					}
				}
				finally
				{
					Interlocked.Decrement(ref _capturesInProgress);
				}
				if (screenCopy is null) duplicationFailures = 0;
				lastCapture = GetTimestamp();
				if (captureSeconds > 0.0)
				{
					averageSeconds = ((averageSeconds == 0.0) ? captureSeconds : (averageSeconds * 0.85 + Math.Min(captureSeconds, 0.25) * 0.15));
				}
				if (traceEnabled)
				{
					readCount++;
					readTicks += lastCapture - readStart;
					if (backdrop is not null)
					{
						newFrameCount++;
					}
					if (lastCapture >= nextTraceTime)
					{
						PlatformLog.Log($"glass: {(double)readCount / 3.0:0.0} looks/s, {(double)newFrameCount / 3.0:0.0} new/s, {((readCount == 0L) ? 0.0 : ((double)readTicks * 1000.0 / (double)Stopwatch.Frequency / (double)readCount)):0.00} ms a look, region {(region ?? bounds).Item3}x{(region ?? bounds).Item4}, {((screenCopy != null) ? "screen copy" : "duplication")}");
						readCount = (newFrameCount = (readTicks = 0L));
						nextTraceTime = lastCapture + Stopwatch.Frequency * 3;
					}
				}
				if (resumeTime != 0L)
				{
					resumeAttempts++;
				}
				bool traceResume = traceEnabled && resumeTraceStart != 0L && lastCapture - resumeTraceStart < SecondsToStopwatchTicks(ResumeTraceDurationSeconds);
				if (traceResume)
				{
					string tracePrefix = $"glass: {(lastCapture - resumeTraceStart) * 1000 / Stopwatch.Frequency} ms after a pause: ";
					string frameDescription;
					if (backdrop is not null)
					{
						frameDescription = $"brightness {backdrop.Luminance:0.000}, {backdrop.BlackShare:P0} pure black";
					}
					else
					{
						frameDescription = "no change";
					}
					PlatformLog.Log(tracePrefix + frameDescription + (overWallpaper ? ", over the own wallpaper" : ""));
				}
				if (backdrop is null)
				{
					unchangedFrames++;
					continue;
				}
				unchangedFrames = 0;
				lastChangeTime = lastCapture;
				var reason = BlackFrameDetector.ClassifyFrame(backdrop.Luminance, backdrop.BlackShare, overWallpaper,
					() => overlayDetected ??= OverlayWindowLocator.IsRectUncovered(visibleBounds.X, visibleBounds.Y, visibleBounds.W, visibleBounds.H));
				if (reason is BlackFrameDetector.Reason.Black or BlackFrameDetector.Reason.Holed)
				{
					GlassBackdrop? replacement = null;
					if (overWallpaper && WallpaperHostWindows.Current is { } player)
					{
						wallpaperCapture ??= new WindowBackdropCapture();
						replacement = CapturePlayerFallback(wallpaperCapture, player, bounds, blur);
					}
					if (replacement is not null)
					{
						if (reason == BlackFrameDetector.Reason.Holed) LogBlackBlockFallback(backdrop.BlackShare);
						backdrop.Image.Dispose();
						backdrop = replacement;
						replacedFrames++;
						if (traceResume) PlatformLog.Log($"glass: the own wallpaper's player stood in, brightness {replacement.Luminance:0.000}");
					}
					else if (reason == BlackFrameDetector.Reason.Black)
					{
						blackFrames++;
					}
				}
				if (IsPaused() || IsCaptureSuppressed())
				{
					previousSource = null;
					_blackFrameHold.CancelDeadline();
					backdrop.Image.Dispose();
					continue;
				}
				if (resumeTime != 0L)
				{
					LogFirstFrameAfterResume(lastCapture - resumeTime, resumeAttempts, blackFrames, replacedFrames);
					resumeTime = 0L;
				}
				PublishBackdrop(backdrop);
				failures = 0;
			}
			catch (Exception exception)
			{
				if (++failures <= 3)
				{
					PlatformLog.Log("Glass backdrop: " + exception.Message);
				}
				if (duplication != null && !DesktopDuplicationCoordinator.IsTransientDuplicationError(exception.HResult) && ++duplicationFailures >= 3)
				{
					DesktopDuplicationCoordinator.MarkOutputUnavailable(lastMonitorDevice, exception.HResult);
					duplicationFailures = 0;
				}
				duplication?.Dispose();
				duplication = null;
				WaitForCaptureSignalOrTimeoutMilliseconds(Math.Min(5000, 500 * failures));
				continue;
			}
		}
		duplication?.Dispose();
		screenCopy?.Dispose();
		windowCapture?.Dispose();
		wallpaperCapture?.Dispose();
		if (_waitableTimer != 0)
		{
			Win32NativeApi.CloseHandle(_waitableTimer);
			_waitableTimer = 0;
			_waitHandles = null;
		}
	}

	private static DesktopDuplicationCoordinator? TryAcquireDesktopDuplication(int screenX, int screenY, string monitorDevice, ref long retryAtTicks)
	{
		if (DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice))
		{
			return null;
		}
		try
		{
			DesktopDuplicationCoordinator? coordinator = DesktopDuplicationCoordinator.AcquireForMonitor(screenX, screenY, monitorDevice);
			if (coordinator == null)
			{
				retryAtTicks = GetTimestamp() + SecondsToStopwatchTicks(30.0);
			}
			return coordinator;
		}
		catch (Exception exception)
		{
			retryAtTicks = GetTimestamp() + SecondsToStopwatchTicks(30.0);
			if (DesktopDuplicationCoordinator.IsDuplicationDisabledForOutput(monitorDevice))
			{
				PlatformLog.Log($"Glass backdrop: no desktop duplication for {monitorDevice} (0x{exception.HResult:X8}); copying that screen instead");
			}
			else if (++_duplicationRetryLogCount <= 3)
			{
				PlatformLog.Log($"Glass backdrop: desktop duplication not available now (0x{exception.HResult:X8}); copying the screen, asking again in {30.0:0} s");
			}
			return null;
		}
	}

	public static void ResetCaptureBackends()
	{
		DesktopDuplicationCoordinator.ResetUnavailableOutputs();
		WindowCaptureRegion.InvalidateMonitorBounds();
		WindowCaptureService.ResetDeviceIfAdapterChanged();
	}

	private static (int X, int Y, int W, int H) PadAndClipToVirtualScreen((int X, int Y, int W, int H) rect, int padding)
	{
		int left = Math.Max(rect.X - padding, GetVirtualScreenLeft());
		int top = Math.Max(rect.Y - padding, GetVirtualScreenTop());
		int right = Math.Min(rect.X + rect.W + padding, GetVirtualScreenLeft() + GetVirtualScreenWidth());
		int bottom = Math.Min(rect.Y + rect.H + padding, GetVirtualScreenTop() + GetVirtualScreenHeight());
		return (X: left, Y: top, W: Math.Max(0, right - left), H: Math.Max(0, bottom - top));
	}

	[DllImport("user32.dll", EntryPoint = "GetSystemMetrics")]
	private static extern int GetSystemMetrics(int index);

	private static int GetVirtualScreenLeft()
	{
		return GetSystemMetrics(76);
	}

	private static int GetVirtualScreenTop()
	{
		return GetSystemMetrics(77);
	}

	private static int GetVirtualScreenWidth()
	{
		return GetSystemMetrics(78);
	}

	private static int GetVirtualScreenHeight()
	{
		return GetSystemMetrics(79);
	}

	private static GlassBackdrop? CapturePlayerFallback(WindowBackdropCapture capture, WallpaperHostWindows player,
		(int X, int Y, int W, int H) region, (float Blur, float Scale) look)
	{
		var bounds = new NativeRect
		{
			Left = region.X,
			Top = region.Y,
			Right = region.X + region.W,
			Bottom = region.Y + region.H
		};
		return capture.CapturePlayerRegion(player, WallpaperGlassService.StillBackdrop, bounds, look.Blur, look.Scale);
	}

	private static void LogBlackBlockFallback(float blackShare)
	{
		if (Interlocked.Increment(ref _blackBlockFallbackLogCount) <= 3)
		{
			PlatformLog.Log($"Glass backdrop: the screen read came back {blackShare:P0} pure black over Glimbar's own wallpaper alone (black blocks, " + "likely the video on an overlay plane); its player's frame stands in");
		}
	}

	private static void LogFirstFrameAfterResume(long elapsedTicks, int attempts, int blackFrames, int replacedFrames)
	{
		long elapsedMs = elapsedTicks * 1000 / Stopwatch.Frequency;
		if ((elapsedMs > SlowResumeThresholdMs || blackFrames != 0 || replacedFrames != 0) && Interlocked.Increment(ref _resumeLogCount) <= 5)
		{
			PlatformLog.Log($"Glass backdrop: the first new picture after a pause came {elapsedMs} ms after it ended ({attempts} reads, {blackFrames} black, {replacedFrames} from the own wallpaper's player)");
		}
	}

	private void PublishBackdrop(GlassBackdrop nextBackdrop)
	{
		lock (_gate)
		{
			if (!_running)
			{
				nextBackdrop.Image.Dispose();
				return;
			}
			if (ShouldKeepCurrentBackdrop(nextBackdrop))
			{
				nextBackdrop.Image.Dispose();
				return;
			}
			GlassBackdrop? previous = _currentBackdrop;
			_currentBackdrop = nextBackdrop;
			if (previous is not null && !_frameReferenceCounts.ContainsKey(previous))
			{
				previous.Image.Dispose();
			}
		}
		BackdropChanged?.Invoke();
	}

	private bool ShouldKeepCurrentBackdrop(GlassBackdrop nextBackdrop)
	{
		if (_currentBackdrop != null && FreezeBackdrop) return true;
		return _blackFrameHold.ShouldHold(_currentBackdrop?.Luminance ?? 0f, nextBackdrop.Luminance, Environment.TickCount64);
	}

	private void ClearCurrentBackdrop()
	{
		lock (_gate)
		{
			GlassBackdrop? previous = _currentBackdrop;
			_currentBackdrop = null;
			if (previous is not null && !_frameReferenceCounts.ContainsKey(previous))
			{
				previous.Image.Dispose();
			}
		}
	}

	public void Dispose()
	{
		_running = false;
		_captureSignal.Set();
		if (_captureThread.Join(1500))
		{
			_captureSignal.Dispose();
		}
		ClearCurrentBackdrop();
	}
}
