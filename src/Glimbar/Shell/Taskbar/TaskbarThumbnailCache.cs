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
	private const int CardMaxWidth = 480;
	internal const int CaptureMaxPixels = 2_500_000;
	private const int MaxCachedPeekPixels = 10_000_000;
	private const int VisibleChannelLevel = 24;
	private const int MinimumVisiblePercent = 2;
	private const double ForegroundSettleSeconds = 0.7;
	private const double ForegroundRefreshIntervalSeconds = 15.0;
	private readonly Dictionary<nint, (uint Owner, SKImage Card, SKImage? Peek)> _imagesByWindow = new();
	private readonly List<nint> _windowOrder = new();
	private readonly List<SKImage> _retiredImages = new();
	private int _cachedPeekPixels;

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

	public SKImage? GetImage(nint hwnd, bool forPeek = false)
	{
		if (!_imagesByWindow.TryGetValue(hwnd, out var cached))
			return null;
		if (Win32NativeApi.GetWindowThreadProcessId(hwnd, out var owner) != 0 && owner == cached.Owner)
			return forPeek ? cached.Peek ?? cached.Card : cached.Card;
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
		SKImage? card = null, peek = null;
		uint owner = 0;
		try
		{
			if ((!foregroundOnly || Win32NativeApi.GetForegroundWindow() == hwnd)
				&& Win32NativeApi.GetWindowThreadProcessId(hwnd, out owner) != 0 && owner != (uint)Environment.ProcessId
				&& !Win32NativeApi.IsIconic(hwnd) && Win32NativeApi.IsWindowVisible(hwnd)
				&& TaskbarWindowPeek.CanShowPicture(hwnd))
			{
				// Derive both sizes from the same PrintWindow call, while the window is still visible.
				peek = AltTabRingController.CaptureWindowImage(hwnd, int.MaxValue, DwmThumbnailSession.FrameBorderInset,
					maxPixels: CaptureMaxPixels);
				if (peek != null)
					card = peek.Width <= CardMaxWidth ? peek : AltTabRingController.ResizeWindowPicture(peek,
						SKRectI.Create(peek.Width, peek.Height), CardMaxWidth);
				if (card != null && (AltTabRingController.IsNearlyUniformImage(card) || IsMostlyBlankImage(card)))
				{
					if (card != peek) card.Dispose();
					card = null;
				}
			}
		}
		catch (Exception exception)
		{
			if (card != peek)
				card?.Dispose();
			card = null;
			AppLogger.Log("Taskbar previews: a window's picture: " + exception.Message);
		}
		if (card == null) peek?.Dispose();
		if (card == null || card == peek) peek = null;
		_postToMainThread(() =>
		{
			_captureInFlight = false;
			_pendingCaptureHandles.Remove(hwnd);
			if (card == null)
			{
				StartNextCapture();
				return;
			}
			if (_disposed || Win32NativeApi.GetWindowThreadProcessId(hwnd, out var current) == 0 || current != owner)
			{
				card.Dispose();
				peek?.Dispose();
				StartNextCapture();
				return;
			}
			Store(hwnd, owner, card, peek);
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Taskbar previews: kept a picture of 0x{hwnd:X} ({card.Width}x{card.Height}, peek={peek?.Width ?? card.Width}x{peek?.Height ?? card.Height})");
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
		{
			cached.Card.Dispose();
			cached.Peek?.Dispose();
		}
		_imagesByWindow.Clear();
		_windowOrder.Clear();
		_cachedPeekPixels = 0;
		DisposeRetiredImages();
	}

	private void Store(nint hwnd, uint owner, SKImage card, SKImage? peek)
	{
		Evict(hwnd);
		_imagesByWindow[hwnd] = (owner, card, peek);
		_windowOrder.Add(hwnd);
		if (peek != null)
			_cachedPeekPixels += peek.Width * peek.Height;
		foreach (nint closedWindow in _windowOrder.Where(window => !ShellWin32Interop.IsWindow(window)).ToArray())
		{
			Evict(closedWindow);
		}
		while (_windowOrder.Count > MaxCachedWindows)
		{
			Evict(_windowOrder[0]);
		}
		foreach (nint window in _windowOrder)
		{
			if (_cachedPeekPixels <= MaxCachedPeekPixels)
				break;
			var cached = _imagesByWindow[window];
			if (cached.Peek == null)
				continue;
			ReleasePeek(cached.Peek);
			_imagesByWindow[window] = (cached.Owner, cached.Card, null);
		}
	}

	private void Evict(nint hwnd)
	{
		if (_imagesByWindow.Remove(hwnd, out var value))
		{
			_retiredImages.Add(value.Card);
			if (value.Peek != null)
				ReleasePeek(value.Peek);
		}
		_windowOrder.Remove(hwnd);
	}

	// The layered Peek copies pixels synchronously; only cards borrow the cached image across frames.
	private void ReleasePeek(SKImage peek)
	{
		_cachedPeekPixels -= peek.Width * peek.Height;
		peek.Dispose();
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
		int width = pixels.Width, height = pixels.Height, stride = pixels.RowBytes;
		long remaining = ((long)width * height * MinimumVisiblePercent + 99) / 100;
		// Captured thumbnails are 32-bit raster images. Only translucent premultiplied
		// pixels need Skia to recover the original channel levels.
		bool packed = pixels.ColorType is SKColorType.Bgra8888 or SKColorType.Rgba8888;
		bool premul = pixels.AlphaType == SKAlphaType.Premul;
		ReadOnlySpan<byte> data = packed ? pixels.GetPixelSpan() : default;
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				int offset = y * stride + x * 4;
				if (packed && (!premul || data[offset + 3] == 255))
				{
					if (data[offset] < VisibleChannelLevel && data[offset + 1] < VisibleChannelLevel
						&& data[offset + 2] < VisibleChannelLevel) continue;
				}
				else
				{
					SKColor color = pixels.GetPixelColor(x, y);
					if (Math.Max(color.Red, Math.Max(color.Green, color.Blue)) < VisibleChannelLevel) continue;
				}
				if (--remaining == 0) return false;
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
