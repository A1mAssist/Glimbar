using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed class TaskbarThumbnailCache
{
	private readonly Action<Action> _postToMainThread;
	private readonly Action? _pictureCaptured;
	private readonly Queue<nint> _captureQueue = new();
	private readonly HashSet<nint> _pendingCaptureHandles = new();
	private readonly HashSet<nint> _foregroundOnlyCaptureHandles = new();
	private struct LastInputSample
	{
		public uint _size;

		public uint _time;
	}

	private const int MaxCachedWindows = 8;
	private const int CaptureMaxWidth = 480;
	private const int VisibleChannelLevel = 24;
	private const int MinimumVisiblePercent = 2;
	private const double ForegroundSettleSeconds = 0.7;
	private const double ForegroundRefreshIntervalSeconds = 15.0;
	private readonly Dictionary<nint, (uint Owner, SKImage Image)> _imagesByWindow = new();
	private readonly List<nint> _windowOrder = new();
	private readonly List<SKImage> _retiredImages = new();

	private nint _lastForegroundWindow;

	private double _lastCaptureSeconds = double.MinValue;
	private double _foregroundDue = double.PositiveInfinity;
	private double _nextForegroundCheckSeconds = double.NegativeInfinity;

	private uint _lastInputTick;

	private bool _captureInFlight;

	public TaskbarThumbnailCache(Action<Action> postToMainThread, Action? pictureCaptured = null)
	{
		_postToMainThread = postToMainThread;
		_pictureCaptured = pictureCaptured;
	}

	private bool _disposed;

	public SKImage? GetImage(nint hwnd)
	{
		if (!_imagesByWindow.TryGetValue(hwnd, out var cached))
			return null;
		if (Win32NativeApi.GetWindowThreadProcessId(hwnd, out var owner) != 0 && owner == cached.Owner)
			return cached.Image;
		// A reused HWND must not show another process's last frame.
		Evict(hwnd);
		return null;
	}

	public void Update(double nowSeconds, bool keepAlive, bool suppressForegroundCapture)
	{
		if (!keepAlive && _retiredImages.Count > 0)
		{
			DisposeRetiredImages();
		}
		if (suppressForegroundCapture)
		{
			_foregroundDue = double.PositiveInfinity;
			_lastForegroundWindow = 0;
			_nextForegroundCheckSeconds = nowSeconds + 0.2;
			return;
		}
		if (nowSeconds < _nextForegroundCheckSeconds)
		{
			return;
		}
		_nextForegroundCheckSeconds = nowSeconds + 0.2;
		nint foreground = Win32NativeApi.GetForegroundWindow();
		// Debounce passive snapshots before entering the queue, so hovering over a
		// group never waits for this delay once per window.
		if (foreground != _lastForegroundWindow || (nowSeconds - _lastCaptureSeconds >= ForegroundRefreshIntervalSeconds
			&& GetLastInputTick() != _lastInputTick))
		{
			_lastForegroundWindow = foreground;
			_lastCaptureSeconds = nowSeconds;
			_lastInputTick = GetLastInputTick();
			_foregroundDue = foreground != 0 && IsOtherProcessWindow(foreground)
				? nowSeconds + ForegroundSettleSeconds : double.PositiveInfinity;
		}
		if (nowSeconds >= _foregroundDue)
		{
			_foregroundDue = double.PositiveInfinity;
			QueueCapture(foreground, foregroundOnly: true);
		}
	}

	public void RequestCapture(nint hwnd)
	{
		if (_disposed || hwnd == 0 || GetImage(hwnd) != null
			|| Win32NativeApi.IsIconic(hwnd) || !Win32NativeApi.IsWindowVisible(hwnd)
			|| Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId) == 0
			|| processId == (uint)Environment.ProcessId)
		{
			return;
		}
		QueueCapture(hwnd, foregroundOnly: false);
	}

	private void QueueCapture(nint hwnd, bool foregroundOnly)
	{
		if (_pendingCaptureHandles.Contains(hwnd))
		{
			if (!foregroundOnly)
				_foregroundOnlyCaptureHandles.Remove(hwnd);
			return;
		}
		if (_pendingCaptureHandles.Count >= MaxCachedWindows)
			return;
		_pendingCaptureHandles.Add(hwnd);
		if (foregroundOnly)
			_foregroundOnlyCaptureHandles.Add(hwnd);
		_captureQueue.Enqueue(hwnd);
		StartNextCapture();
	}

	private void StartNextCapture()
	{
		if (_disposed || _captureInFlight)
			return;
		while (_captureQueue.Count > 0)
		{
			nint hwnd = _captureQueue.Dequeue();
			if (!_pendingCaptureHandles.Contains(hwnd))
				continue;
			bool foregroundOnly = _foregroundOnlyCaptureHandles.Remove(hwnd);
			if (!ShellWin32Interop.IsWindow(hwnd) || Win32NativeApi.IsIconic(hwnd) || !Win32NativeApi.IsWindowVisible(hwnd)
				|| foregroundOnly && !IsOtherProcessWindow(hwnd))
			{
				_pendingCaptureHandles.Remove(hwnd);
				continue;
			}
			_captureInFlight = true;
			_ = Task.Run(() => CaptureWindow(hwnd, foregroundOnly));
			return;
		}
	}

	private void CaptureWindow(nint hwnd, bool foregroundOnly)
	{
		SKImage? picture = null;
		uint owner = 0;
		try
		{
			if ((!foregroundOnly || Win32NativeApi.GetForegroundWindow() == hwnd)
				&& Win32NativeApi.GetWindowThreadProcessId(hwnd, out owner) != 0 && owner != (uint)Environment.ProcessId
				&& !Win32NativeApi.IsIconic(hwnd) && Win32NativeApi.IsWindowVisible(hwnd))
			{
				picture = AltTabRingController.CaptureWindowImage(hwnd, CaptureMaxWidth, DwmThumbnailSession.FrameBorderInset);
				if (picture != null && (AltTabRingController.IsNearlyUniformImage(picture) || IsMostlyBlankImage(picture)))
				{
					picture.Dispose();
					picture = null;
				}
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar previews: a window's picture: " + exception.Message);
		}
		_postToMainThread(() =>
		{
			_captureInFlight = false;
			_pendingCaptureHandles.Remove(hwnd);
			if (picture == null)
			{
				StartNextCapture();
				return;
			}
			if (_disposed || Win32NativeApi.GetWindowThreadProcessId(hwnd, out var current) == 0 || current != owner)
			{
				picture.Dispose();
				StartNextCapture();
				return;
			}
			Store(hwnd, owner, picture);
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Taskbar previews: kept a picture of 0x{hwnd:X} ({picture.Width}x{picture.Height})");
			}
			StartNextCapture();
			_pictureCaptured?.Invoke();
		});
	}

	public void Dispose()
	{
		_disposed = true;
		_captureQueue.Clear();
		_pendingCaptureHandles.Clear();
		_foregroundOnlyCaptureHandles.Clear();
		foreach (var cached in _imagesByWindow.Values)
			_retiredImages.Add(cached.Image);
		_imagesByWindow.Clear();
		_windowOrder.Clear();
		DisposeRetiredImages();
	}

	private void Store(nint hwnd, uint owner, SKImage image)
	{
		Evict(hwnd);
		_imagesByWindow[hwnd] = (owner, image);
		_windowOrder.Add(hwnd);
		foreach (nint closedWindow in _windowOrder.Where(window => !ShellWin32Interop.IsWindow(window)).ToArray())
		{
			Evict(closedWindow);
		}
		while (_windowOrder.Count > MaxCachedWindows)
		{
			Evict(_windowOrder[0]);
		}
	}

	private void Evict(nint hwnd)
	{
		if (_imagesByWindow.Remove(hwnd, out var value))
		{
			_retiredImages.Add(value.Image);
		}
		_windowOrder.Remove(hwnd);
	}

	// The preview releases its previous pictures after rebinding all visible cards, even during a long hover.
	internal void DisposeRetiredImages()
	{
		foreach (SKImage item in _retiredImages)
		{
			item.Dispose();
		}
		_retiredImages.Clear();
	}

	private static bool IsOtherProcessWindow(nint hwnd)
	{
		return ((ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20) & 0x200000UL) != 0
			&& Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId) != 0
			&& processId != (uint)Environment.ProcessId;
	}

	// PrintWindow on a DirectComposition window that has not painted yet can return a black client
	// area with only the rounded frame highlights drawn. Sparse grid sampling misses those corners,
	// so scan until the exact threshold is reached, not just a sample of pixels.
	internal static bool IsMostlyBlankImage(SKImage image)
	{
		using SKPixmap pixels = image.PeekPixels();
		if (pixels == null)
			return false;
		long remaining = ((long)pixels.Width * pixels.Height * MinimumVisiblePercent + 99) / 100;
		for (int y = 0; y < pixels.Height; y++)
		{
			for (int x = 0; x < pixels.Width; x++)
			{
				SKColor color = pixels.GetPixelColor(x, y);
				if (Math.Max(color.Red, Math.Max(color.Green, color.Blue)) >= VisibleChannelLevel && --remaining == 0)
					return false;
			}
		}
		return true;
	}

	private static uint GetLastInputTick()
	{
		var sample = new LastInputSample
		{
			_size = (uint)Marshal.SizeOf<LastInputSample>()
		};
		return GetLastInputInfo(ref sample) ? sample._time : 0u;
	}

	[DllImport("user32.dll", EntryPoint = "GetLastInputInfo")]
	private static extern bool GetLastInputInfo(ref LastInputSample info);
}
