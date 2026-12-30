using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal sealed class WindowCaptureRegion : IDisposable
{
	public sealed record AimedRect
	{
		public int X { get; set; }

		public int Y { get; set; }

		public int Width { get; set; }

		public int Height { get; set; }

		public AimedRect(int x, int y, int width, int height)
		{
			X = x;
			Y = y;
			Width = width;
			Height = height;
		}

		public void Deconstruct(out int x, out int y, out int width, out int height)
		{
			x = X;
			y = Y;
			width = Width;
			height = Height;
		}
	}

	private const double MinimumBoostedFrameRate = 60.0;
	private const int CaptureExpansion = 160;
	private const long MonitorRefreshIntervalMs = 1000L;

	private static readonly object MonitorBoundsLock = new();
	private static PixelRect[] _monitorBounds = [];
	private static long _monitorBoundsCheckedAt;

	private readonly object _lifecycleGate = new();
	private readonly int _padding;
	private readonly double _idleFrameRate;
	private readonly float? _blurSigma;
	private readonly bool _useWindowCapture;
	private readonly float _blurScale;

	private volatile ScreenCaptureService? _capture;
	private nint _targetHwnd;
	private bool _excluded;
	private volatile bool _boostFrameRate;
	private volatile AimedRect? _aimedRect;

	public static volatile bool FreezeGlass;

	public bool BoostFrameRate
	{
		get => _boostFrameRate;
		set => _boostFrameRate = value;
	}

	public GlassBackdrop? CurrentBackdrop => _capture?.CurrentBackdrop;

	public WindowCaptureRegion(
		int padding = 64,
		double idleFrameRate = 12.0,
		float? blurSigma = null,
		bool useWindowCapture = false,
		float blurScale = 1f)
	{
		_padding = padding;
		_idleFrameRate = idleFrameRate;
		_blurSigma = blurSigma;
		_useWindowCapture = useWindowCapture;
		_blurScale = blurScale;
	}

	public CapturedFrame AcquireFrame()
	{
		ScreenCaptureService? capture = _capture;
		return capture?.AcquireFrame() ?? default;
	}

	public void SetCapturePaused(bool paused)
	{
		lock (_lifecycleGate)
			_capture?.SetPaused(paused);
	}

	public SKPointI GetWindowScreenOrigin()
	{
		nint targetHwnd;
		lock (_lifecycleGate)
		{
			targetHwnd = _targetHwnd;
		}

		if (targetHwnd == 0 || !Win32NativeApi.GetWindowRect(targetHwnd, out NativeRect bounds))
		{
			return default;
		}

		return new SKPointI(bounds.Left, bounds.Top);
	}

	public void PrepareCaptureTarget(nint targetHwnd)
	{
		lock (_lifecycleGate)
		{
			if (targetHwnd == 0 || _targetHwnd != 0 || FreezeGlass)
			{
				return;
			}

			_targetHwnd = targetHwnd;
			_excluded = true;
			CaptureExclusionState.SetWindowExclusion(targetHwnd, true);
		}
	}

	public void UpdateCapture(nint targetHwnd, bool enabled, double targetFps, Action onBackdropChanged)
	{
		lock (_lifecycleGate)
		{
			if (!enabled || targetHwnd == 0)
			{
				ResetCore();
				return;
			}

			var activeCapture = _capture;
			if (activeCapture is null || _targetHwnd != targetHwnd)
			{
				if (_targetHwnd != targetHwnd)
				{
					ResetCore();
				}

				_targetHwnd = targetHwnd;
				activeCapture = new ScreenCaptureService(() =>
					_useWindowCapture ? GetCaptureBounds(targetHwnd) : GetWindowBounds(targetHwnd))
				{
					Padding = _padding,
					IdleFps = _idleFrameRate,
					BlurSigma = _blurSigma ?? 2.2f,
					BlurScale = _blurScale,
					UseVolumeBasedBlur = !_blurSigma.HasValue
				};
				activeCapture.BackdropChanged += onBackdropChanged;
				_capture = activeCapture;
			}

			activeCapture.TargetFps = BoostFrameRate
				? Math.Max(targetFps, MinimumBoostedFrameRate)
				: targetFps;
			activeCapture.SetPaused(FreezeGlass && activeCapture.CurrentBackdrop != null);

			bool shouldExclude = !activeCapture.IsPaused();
			if (shouldExclude != _excluded)
			{
				CaptureExclusionState.SetWindowExclusion(targetHwnd, shouldExclude);
				_excluded = shouldExclude;
			}
			activeCapture.EnsureStarted();
		}
	}

	public void SetTargetBounds((int X, int Y, int Width, int Height)? rectangle)
	{
		_aimedRect = rectangle is { } bounds
			? new AimedRect(bounds.X, bounds.Y, bounds.Width, bounds.Height)
			: null;
	}

	public void StopCapture()
	{
		lock (_lifecycleGate)
		{
			_capture?.Dispose();
			_capture = null;
		}
	}

	private (int X, int Y, int Width, int Height) GetWindowBounds(nint hwnd)
	{
		AimedRect? aimedRect = _aimedRect;
		if (aimedRect != null)
		{
			return (aimedRect.X, aimedRect.Y, aimedRect.Width, aimedRect.Height);
		}

		if (!Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds))
		{
			return default;
		}

		return (bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
	}

	private (int X, int Y, int Width, int Height) GetCaptureBounds(nint hwnd)
	{
		var windowBounds = GetWindowBounds(hwnd);
		if (windowBounds.Width <= 0 || windowBounds.Height <= 0)
		{
			return default;
		}

		var captureBounds = FitCaptureToMonitors(windowBounds, GetMonitorBounds());
		return WindowCaptureService.IsWindowCaptureEnabled()
			? ExpandCaptureBounds(captureBounds, windowBounds)
			: captureBounds;
	}

	private static PixelRect[] GetMonitorBounds()
	{
		long now = Environment.TickCount64;
		long checkedAt = Volatile.Read(ref _monitorBoundsCheckedAt);
		PixelRect[] cached = Volatile.Read(ref _monitorBounds);
		if (cached.Length > 0 && now - checkedAt < MonitorRefreshIntervalMs)
		{
			return cached;
		}
		lock (MonitorBoundsLock)
		{
			now = Environment.TickCount64;
			cached = _monitorBounds;
			if (cached.Length > 0 && now - _monitorBoundsCheckedAt < MonitorRefreshIntervalMs)
			{
				return cached;
			}
			var monitors = Win32NativeApi.EnumerateMonitors();
			var bounds = new PixelRect[monitors.Count];
			for (int i = 0; i < monitors.Count; i++)
			{
				NativeRect monitorRect = monitors[i].Bounds;
				bounds[i] = new PixelRect(monitorRect.Left, monitorRect.Top,
					monitorRect.Right - monitorRect.Left, monitorRect.Bottom - monitorRect.Top);
			}
			Volatile.Write(ref _monitorBounds, bounds);
			Volatile.Write(ref _monitorBoundsCheckedAt, now);
			return bounds;
		}
	}

	internal static void InvalidateMonitorBounds()
	{
		Volatile.Write(ref _monitorBoundsCheckedAt, 0L);
	}

	internal static (int X, int Y, int Width, int Height) FitCaptureToMonitors(
		(int X, int Y, int Width, int Height) bounds,
		IReadOnlyList<PixelRect> monitorBounds)
	{
		if (bounds.Width <= 0 || bounds.Height <= 0)
		{
			return default;
		}

		PixelRect fittedBounds = PixelRectMath.GetOverlappingOrNearestBounds(
			new PixelRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
			monitorBounds);
		return (fittedBounds.Left, fittedBounds.Top, fittedBounds.Width, fittedBounds.Height);
	}

	internal static (int X, int Y, int Width, int Height) ExpandCaptureBounds(
		(int X, int Y, int Width, int Height) captureBounds,
		(int X, int Y, int Width, int Height) windowBounds)
	{
		if (windowBounds.Width <= 0 || windowBounds.Height <= 0 ||
			captureBounds.Width <= 0 || captureBounds.Height <= 0)
		{
			return captureBounds;
		}

		long left = Math.Max((long)captureBounds.X, (long)windowBounds.X - CaptureExpansion);
		long top = Math.Max((long)captureBounds.Y, (long)windowBounds.Y - CaptureExpansion);
		long right = Math.Min((long)captureBounds.X + captureBounds.Width,
			(long)windowBounds.X + windowBounds.Width + CaptureExpansion);
		long bottom = Math.Min((long)captureBounds.Y + captureBounds.Height,
			(long)windowBounds.Y + windowBounds.Height + CaptureExpansion);

		if (right <= left || bottom <= top)
		{
			return captureBounds;
		}

		return ((int)left, (int)top, (int)(right - left), (int)(bottom - top));
	}

	private void ResetCore()
	{
		_capture?.Dispose();
		_capture = null;

		if (_targetHwnd != 0 && _excluded)
		{
			CaptureExclusionState.SetWindowExclusion(_targetHwnd, false);
		}

		_targetHwnd = 0;
		_excluded = false;
	}

	public void Dispose()
	{
		lock (_lifecycleGate)
		{
			ResetCore();
		}
	}
}
