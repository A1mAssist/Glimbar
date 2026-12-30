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

	private Thread? _captureThread;

	private volatile bool _running = true;

	private volatile GlassBackdrop? _currentBackdrop;

	private (int X, int Y, int W, int H) _backdropRegion;

	private readonly Dictionary<GlassBackdrop, int> _frameReferenceCounts = new Dictionary<GlassBackdrop, int>(ReferenceEqualityComparer.Instance);

	private readonly AutoResetEvent _captureSignal = new AutoResetEvent(initialState: false);

	private static readonly HashSet<AutoResetEvent> CaptureSignals = [];

	private (int X, int Y, int W, int H) _captureBounds;

	private (int X, int Y, int W, int H)? _cropBounds;

	private volatile bool _cropChanged;

	private (int X, int Y) _motionPadding;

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

	private volatile bool _freezeBackdrop;

	public bool FreezeBackdrop
	{
		get => _freezeBackdrop;
		set
		{
			if (_freezeBackdrop == value) return;
			_freezeBackdrop = value;
			if (_running) _captureSignal.Set();
		}
	}

	private static int _blackBlockFallbackLogCount;

	private readonly BlackFrameHold _blackFrameHold = new();

	private const string GlassLogTag = "glass";

	private const double ResumeTraceDurationSeconds = 1.5;

	private const long SlowResumeThresholdMs = 250L;

	private static int _resumeLogCount;

	public GlassBackdrop? CurrentBackdrop
	{
		get { lock (_gate) return GetCurrentBackdrop(); }
	}

	private GlassBackdrop? GetCurrentBackdrop() =>
		_currentBackdrop != null && CoversCurrentRegion(_backdropRegion) ? _currentBackdrop : null;

	public CapturedFrame AcquireFrame()
	{
		lock (_gate)
		{
			GlassBackdrop? backdrop = GetCurrentBackdrop();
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
		if (_paused == paused) return;
		_paused = paused;
		if (_running) _captureSignal.Set();
	}

	public static bool IsPausedForScreenshot()
	{
		return _pausedForScreenshot;
	}

	public static void SetPausedForScreenshot(bool paused)
	{
		lock (CaptureSignals)
		{
			if (_pausedForScreenshot == paused) return;
			_pausedForScreenshot = paused;
			if (!_pausedForCardRecorder) WakeCaptureLoops();
		}
	}

	public static bool IsPausedForCardRecorder()
	{
		return _pausedForCardRecorder;
	}

	public static void SetPausedForCardRecorder(bool paused)
	{
		lock (CaptureSignals)
		{
			if (_pausedForCardRecorder == paused) return;
			_pausedForCardRecorder = paused;
			if (!_pausedForScreenshot) WakeCaptureLoops();
		}
	}

	private static void WakeCaptureLoops()
	{
		foreach (var signal in CaptureSignals) signal.Set();
	}

	private static bool IsCaptureSuppressed() => _pausedForScreenshot || _pausedForCardRecorder;

	private bool CanCapture() => _running && !_paused && !IsCaptureSuppressed() &&
		(!FreezeBackdrop || _currentBackdrop == null);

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
		: this(default, regionSource)
	{
	}

	public ScreenCaptureService(int x, int y, int width, int height)
		: this((x, y, width, height), null)
	{
	}

	private ScreenCaptureService((int X, int Y, int W, int H) bounds, Func<(int X, int Y, int W, int H)>? regionSource)
	{
		_captureBounds = bounds;
		_regionSource = regionSource;
	}

	// Start on the owning thread, after the initial crop, blur and frame callback are ready.
	public void EnsureStarted()
	{
		if (_captureThread != null || !_running) return;
		var thread = new Thread(RunCaptureLoop)
		{
			IsBackground = true,
			Name = "Glimbar glass backdrop",
			Priority = ThreadPriority.BelowNormal
		};
		thread.Start();
		_captureThread = thread;
	}

	public void SetBounds(int x, int y, int width, int height)
	{
		lock (_gate)
		{
			if (_captureBounds == (x, y, width, height)) return;
			MarkGeometryChanged(_cropBounds == null ? _captureBounds : null, (x, y, width, height));
			_captureBounds = (X: x, Y: y, W: width, H: height);
			_cropBounds = null;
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
			MarkGeometryChanged(_cropBounds, shown);
			_cropBounds = shown;
		}
	}

	private void MarkGeometryChanged((int X, int Y, int W, int H)? from, (int X, int Y, int W, int H)? to)
	{
		if (!CanCapture()) return;
		if (_cropChanged)
		{
			_motionPadding = from is { } previous && to is { } next
				? GetMotionPadding(_motionPadding, previous, next) : default;
			return;
		}
		_cropChanged = true;
		_captureSignal.Set();
	}

	// Use the travel of both edges only for coalesced moves. At most 1.4² times the area, less than two reads.
	internal static (int X, int Y) GetMotionPadding((int X, int Y) padding,
		(int X, int Y, int W, int H) previous, (int X, int Y, int W, int H) next)
	{
		int dx = next.X - previous.X;
		int dy = next.Y - previous.Y;
		return (Math.Min(next.W / 5, padding.X + Math.Abs(dx) + Math.Abs(dx + next.W - previous.W)),
			Math.Min(next.H / 5, padding.Y + Math.Abs(dy) + Math.Abs(dy + next.H - previous.H)));
	}

	private bool CoversCurrentRegion((int X, int Y, int W, int H) captured) =>
		_regionSource != null || Covers(captured, GetCaptureRegion(_captureBounds, _cropBounds));

	internal static bool Covers((int X, int Y, int W, int H) captured, (int X, int Y, int W, int H) required) =>
		required.W >= 2 && required.H >= 2 && captured.X <= required.X && captured.Y <= required.Y &&
		captured.X + captured.W >= required.X + required.W && captured.Y + captured.H >= required.Y + required.H;

	internal static (int X, int Y, int W, int H) GetCaptureRegion((int X, int Y, int W, int H) bounds,
		(int X, int Y, int W, int H)? crop, (int X, int Y) padding = default)
	{
		if (crop is not { } area)
			return (bounds.X - padding.X, bounds.Y - padding.Y, bounds.W + 2 * padding.X, bounds.H + 2 * padding.Y);
		var clipped = RectClip.ExpandAndClip((area.X, area.Y, area.X + area.W, area.Y + area.H), bounds, padding.X, padding.Y);
		return clipped.W >= 2 && clipped.H >= 2 ? clipped : bounds;
	}

	internal static long GetTimestamp()
	{
		return Stopwatch.GetTimestamp();
	}

	internal static long SecondsToStopwatchTicks(double seconds)
	{
		return (long)(seconds * (double)Stopwatch.Frequency);
	}

	internal static long GetCaptureDelayTicks(long now, long lastCapture, long lastChange, int unchangedFrames,
		double targetFps, double idleFps, double averageSeconds, bool overWallpaper, bool geometryChanged)
	{
		if (lastCapture == 0) return 0;
		// Motion leaves idle pacing, but never moves the deadline away from the last completed read.
		bool idle = !geometryChanged && unchangedFrames > targetFps;
		double frameRate = idle ? Math.Min(idleFps, targetFps) : targetFps;
		if (!geometryChanged && now - lastChange > SecondsToStopwatchTicks(UnchangedFrameThresholdSeconds))
			frameRate = Math.Min(frameRate, UnchangedFrameRateLimit);
		if (overWallpaper)
			frameRate = Math.Min(frameRate, 1000.0 / Math.Max(1, WallpaperFrameIntervalMs));
		if (averageSeconds > 0.0)
		{
			frameRate = Math.Min(frameRate, Math.Max(MinimumAdaptiveFrameRate,
				(idle ? IdleCaptureTimeBudgetFraction : ActiveCaptureTimeBudgetFraction) * QualityScale / averageSeconds));
		}
		return lastCapture + (long)(Stopwatch.Frequency / Math.Max(1.0, frameRate)) - now;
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
		(int, int, int, int) previousRegion = default;
		lock (CaptureSignals) CaptureSignals.Add(_captureSignal);
		while (_running)
		{
			try
			{
				if (IsPaused())
				{
					if (!pauseStartedAt.HasValue)
					{
						_blackFrameHold.CancelDeadline();
						previousSource = null;
						lastCapture = 0;
						pauseStartedAt = GetTimestamp();
						screenCopy?.DisposeNativeResources();
						windowCapture?.ReleaseBuffers();
						wallpaperCapture?.ReleaseBuffers();
					}
					if (duplication != null)
					{
						long remaining = pauseStartedAt.Value + SecondsToStopwatchTicks(PausedDuplicationReleaseDelaySeconds) - GetTimestamp();
						if (remaining > 0)
						{
							WaitForCaptureSignalOrTimeoutTicks(remaining);
							continue;
						}
						duplication.Dispose();
						duplication = null;
					}
					_captureSignal.WaitOne();
					continue;
				}
				if (IsCaptureSuppressed() || (FreezeBackdrop && _currentBackdrop != null))
				{
					_blackFrameHold.CancelDeadline();
					previousSource = null;
					lastCapture = 0;
					_captureSignal.WaitOne();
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
				long remainingTicks = GetCaptureDelayTicks(GetTimestamp(), lastCapture, lastChangeTime, unchangedFrames,
					TargetFps, IdleFps, averageSeconds, overWallpaper, _cropChanged);
				if (remainingTicks > 0)
				{
					WaitForCaptureSignalOrTimeoutTicks(remainingTicks);
					continue;
				}

				// Sample geometry only after the wait, including window-backed regions that have no change signal.
				(int X, int Y) padding = default;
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
						if (lastCapture != 0) padding = _motionPadding;
						_motionPadding = default;
						_cropChanged = false;
					}
				}
				(int X, int Y, int W, int H) visibleBounds = bounds;
				var coverage = GetCaptureRegion(visibleBounds, region, padding);
				bounds = PadAndClipToVirtualScreen(region == null ? coverage : visibleBounds, Padding);
				if (visibleBounds.W < 2 || visibleBounds.H < 2 || bounds.Item3 < 2 || bounds.Item4 < 2)
				{
					previousSource = null;
					lastCapture = 0;
					WaitForCaptureSignalOrTimeoutMilliseconds(_regionSource == null && (visibleBounds.W < 2 || visibleBounds.H < 2)
						? Timeout.Infinite : 100);
					continue;
				}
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
				var playerSource = WallpaperHostWindows.Current;
				if (!ReferenceEquals(previousPlayer, playerSource))
				{
					nextWallpaperCheck = 0;
					overWallpaper = false;
					overlayDetected = null;
				}
				if (playerSource is not null && GetTimestamp() >= nextWallpaperCheck)
				{
					overWallpaper = OverlayWindowLocator.IsPointUncovered(centerX, centerY);
					overlayDetected = null;
					nextWallpaperCheck = GetTimestamp() + SecondsToStopwatchTicks(WallpaperVisibilityCheckIntervalSeconds);
				}
				var captureRegion = region == null ? bounds : GetCaptureRegion(bounds, coverage);
				GlassBlurLook glassBlurLook = DisplayColorFilter.BlurLook;
				(float Sigma, float Scale) requestedBlur = UseVolumeBasedBlur
					? (glassBlurLook.Sigma, glassBlurLook.Scale)
					: (BlurSigma, BlurScale);
				object? source = (object?)windowCapture ?? (object?)screenCopy ?? duplication;
				bool changed = requestedBlur != blur || !ReferenceEquals(previousSource, source) ||
					!ReferenceEquals(previousPlayer, playerSource) || previousBounds != bounds || previousRegion != captureRegion;
				if (changed)
				{
					_blackFrameHold.CancelDeadline();
					previousSource = source;
					previousPlayer = playerSource;
					previousBounds = bounds;
					previousRegion = captureRegion;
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
					if (!CanCapture()) continue;
					if (windowCapture is not null)
					{
						backdrop = windowCapture.CaptureGlassBackdrop(captureRegion, blur.Sigma, blur.Scale);
						captureSeconds = windowCapture.CaptureDurationSeconds;
					}
					else if (screenCopy is not null)
					{
						backdrop = screenCopy.CaptureGlassBackdrop(captureRegion, blur.Sigma, blur.Scale);
						captureSeconds = screenCopy.LastCaptureSeconds;
					}
					else if (duplication is not null)
					{
						backdrop = duplication.CaptureGlassBackdrop(captureRegion, bounds, blur.Sigma, blur.Scale);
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
				// WGC setup time is not a frame cost. Give its first textures a bounded head start.
				if (windowCapture?.WaitingForFirstFrame == true)
				{
					lastCapture = 0;
					WaitForCaptureSignalOrTimeoutTicks(SecondsToStopwatchTicks(0.008));
					continue;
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
						PlatformLog.Log($"glass: {(double)readCount / 3.0:0.0} looks/s, {(double)newFrameCount / 3.0:0.0} new/s, {((readCount == 0L) ? 0.0 : ((double)readTicks * 1000.0 / (double)Stopwatch.Frequency / (double)readCount)):0.00} ms a look, region {captureRegion.Item3}x{captureRegion.Item4}, {((screenCopy != null) ? "screen copy" : "duplication")}");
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
						replacement = CapturePlayerFallback(wallpaperCapture, player, captureRegion, blur);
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
				if (!PublishBackdrop(backdrop, coverage))
				{
					previousSource = null;
					_blackFrameHold.CancelDeadline();
					continue;
				}
				if (resumeTime != 0L)
				{
					LogFirstFrameAfterResume(lastCapture - resumeTime, resumeAttempts, blackFrames, replacedFrames);
					resumeTime = 0L;
				}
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
		lock (CaptureSignals) CaptureSignals.Remove(_captureSignal);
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

	private bool PublishBackdrop(GlassBackdrop nextBackdrop, (int X, int Y, int W, int H) coverage)
	{
		lock (_gate)
		{
			if (!CanCapture() || !CoversCurrentRegion(coverage))
			{
				nextBackdrop.Image.Dispose();
				return false;
			}
			if (_blackFrameHold.ShouldHold(GetCurrentBackdrop()?.Luminance ?? 0f, nextBackdrop.Luminance, Environment.TickCount64))
			{
				nextBackdrop.Image.Dispose();
				return true;
			}
			GlassBackdrop? previous = _currentBackdrop;
			_backdropRegion = coverage;
			_currentBackdrop = nextBackdrop;
			if (previous is not null && !_frameReferenceCounts.ContainsKey(previous))
			{
				previous.Image.Dispose();
			}
		}
		BackdropChanged?.Invoke();
		return true;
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
		if (_captureThread == null || _captureThread.Join(1500))
		{
			_captureSignal.Dispose();
		}
		ClearCurrentBackdrop();
	}
}
