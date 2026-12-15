using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class WallpaperFrameService
{
	public static volatile int FrameIntervalMs = 83;

	private const int RequestTimeoutMs = 1000;
	private const int WindowRefreshIntervalMs = 2000;
	private const int RetryDelayMs = 500;
	private const long NoTimestamp = long.MinValue / 2;

	private static readonly object _gate = new object();

	// A stopped request must lose its fingerprint even if the same regions return before the worker sleeps.
	internal sealed class RegionRequest(IReadOnlyDictionary<string, NativeRect> regions)
	{
		internal IReadOnlyDictionary<string, NativeRect> Regions { get; } = regions;
		internal ulong Fingerprint;

		internal bool Matches(IReadOnlyDictionary<string, NativeRect> next)
		{
			if (ReferenceEquals(Regions, next)) return true;
			if (Regions.Count != next.Count) return false;
			foreach (var (key, rect) in next)
				if (!Regions.TryGetValue(key, out var old) || rect.Left != old.Left || rect.Top != old.Top ||
					rect.Right != old.Right || rect.Bottom != old.Bottom) return false;
			return true;
		}
	}

	private static RegionRequest? _request;

	private static long _lastPublishTicks = NoTimestamp;

	private static Thread? _captureThread;

	private static Dictionary<string, GlassBackdrop>? _pendingFrames;

	private static readonly bool _followDisabled = Environment.GetEnvironmentVariable("GLIMBAR_NO_WIDGET_FOLLOW") == "1";

	public static Action? OnFramesReady { get; set; }

	public static bool IsCaptureRunning()
	{
		lock (_gate)
		{
			return _captureThread != null;
		}
	}

	public static void RequestFrames(IReadOnlyDictionary<string, NativeRect> regions)
	{
		if (_followDisabled)
		{
			return;
		}
		if (regions.Count == 0)
		{
			StopRequestingFrames();
			return;
		}
		lock (_gate)
		{
			if (_request == null || !_request.Matches(regions))
			{
				_request = new RegionRequest(regions);
				DisposeFrames(TakePendingFrames());
			}
			_lastPublishTicks = Environment.TickCount64;
			if (_captureThread == null)
			{
				_captureThread = new Thread(CaptureLoop)
				{
					IsBackground = true,
					Name = "Live wallpaper glass",
					Priority = ThreadPriority.BelowNormal
				};
				_captureThread.Start();
			}
		}
	}

	public static void StopRequestingFrames()
	{
		lock (_gate)
		{
			_request = null;
			DisposeFrames(TakePendingFrames());
		}
	}

	public static Dictionary<string, GlassBackdrop>? TakePendingFrames()
	{
		return Interlocked.Exchange(ref _pendingFrames, null);
	}

	private static void CaptureLoop()
	{
		using var capture = new WindowBackdropCapture();
		IReadOnlyList<(nint Hwnd, NativeRect Rect)> windows = Array.Empty<(nint, NativeRect)>();
		long lastWindowRefresh = NoTimestamp;
		try
		{
			while (true)
			{
				long started = Environment.TickCount64;
				RegionRequest request;
				lock (_gate)
				{
					if (_request == null || started - _lastPublishTicks > RequestTimeoutMs)
					{
						_request = null;
						_captureThread = null;
						return;
					}
					request = _request;
				}
				var regions = request.Regions;
				var player = WallpaperHostWindows.Current;
				bool usePlayer = player != null;
				if (!usePlayer)
				{
					if (started - lastWindowRefresh >= WindowRefreshIntervalMs)
					{
						windows = WindowBackdropCapture.FindWallpaperWindows(excludeCurrentProcess: true);
						lastWindowRefresh = started;
					}
					if (windows.Count == 0)
					{
						capture.ReleaseBuffers();
						request.Fingerprint = 0;
						Thread.Sleep(RetryDelayMs);
						continue;
					}
				}
				try
				{
					var still = WallpaperGlassService.StillBackdrop;
					var look = WallpaperGlassService.BlurLook;
					PublishFrames(request, player is not null
						? capture.CapturePlayerRegions(player, still, regions, look.Sigma, look.Scale, ref request.Fingerprint)
						: capture.CaptureWindowRegions(windows, still, regions, look.Sigma, look.Scale, ref request.Fingerprint));
				}
				catch (Exception exception)
				{
					AppLogger.Log((usePlayer ? "Live wallpaper glass (own): " : "Live wallpaper glass: ") + exception.Message);
					if (!usePlayer)
					{
						lastWindowRefresh = NoTimestamp;
						Thread.Sleep(RetryDelayMs);
					}
				}
				int elapsedMs = (int)(Environment.TickCount64 - started);
				Thread.Sleep(Math.Max(10, FrameIntervalMs - elapsedMs));
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Live wallpaper glass stopped: " + exception.Message);
			lock (_gate)
			{
				_captureThread = null;
			}
		}
	}

	private static void PublishFrames(RegionRequest request, Dictionary<string, GlassBackdrop>? pictures)
	{
		if (pictures == null || pictures.Count == 0)
		{
			return;
		}
		lock (_gate)
		{
			if (_request != request)
			{
				DisposeFrames(pictures);
				return;
			}
			DisposeFrames(Interlocked.Exchange(ref _pendingFrames, pictures));
		}
		OnFramesReady?.Invoke();
	}

	private static void DisposeFrames(Dictionary<string, GlassBackdrop>? frames)
	{
		if (frames == null) return;
		foreach (var frame in frames.Values) frame.Image.Dispose();
	}
}
