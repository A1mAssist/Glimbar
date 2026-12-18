using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Windowing;

internal readonly record struct WidgetSurfaceChrome(bool ShowResizeGrip, bool GripActive, double Scale)
{
	public static WidgetSurfaceChrome Hidden => new(false, false, 1.0);
}

internal sealed class LayeredWidgetSurface : IDisposable
{
	private const int BytesPerPixel = 4;
	private const uint UseAlphaBlending = 2;
	private const byte SourceOver = 0;
	private const byte SourceAlpha = 1;

	[StructLayout(LayoutKind.Sequential)]
	private struct PixelSize
	{
		public int Width;
		public int Height;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct BlendFunction
	{
		public byte BlendOp;
		public byte BlendFlags;
		public byte SourceConstantAlpha;
		public byte AlphaFormat;
	}

	private nint _memoryDc;
	private nint _dibSection;
	private nint _previousBitmap;
	private nint _pixelBuffer;
	private PixelSize _size;
	private byte[]? _chromeBackup;
	private int _chromeBackupX;
	private int _chromeBackupY;
	private int _chromeBackupWidth;
	private int _chromeBackupHeight;
	private bool _chromeBackupValid;
	private WidgetSurfaceChrome _chrome = WidgetSurfaceChrome.Hidden;
	private bool _presentFailureLogged;
	private DispatcherOperation? _scheduledUpdate;
	private SKSurface? _gripSurface;
	private int _gripSurfaceWidth;
	private int _gripSurfaceHeight;

	// Keep the window procedure alive for as long as the surface owns the widget.
	public HwndSourceHook? WindowMessageHook { get; set; }

	public bool Update(nint hWnd, byte[] pixels, int width, int height, WidgetSurfaceChrome chrome = default)
	{
		if (hWnd == 0 || width <= 0 || height <= 0 || (long)width * height > pixels.Length / BytesPerPixel)
		{
			return false;
		}
		int length = width * height * BytesPerPixel;
		_chrome = chrome;
		return RenderPixels(hWnd, width, height, pixels, length);
	}

	public void UpdateWindow(nint hWnd)
	{
		if (_pixelBuffer != 0 && hWnd != 0)
			PresentLayeredWindow(hWnd);
	}

	public void SetChrome(nint hWnd, WidgetSurfaceChrome chrome)
	{
		if (_chrome == chrome)
			return;
		_chrome = chrome;
		if (hWnd != 0 && _pixelBuffer != 0 && _size.Width > 0)
			RenderPixels(hWnd, _size.Width, _size.Height, null, 0);
	}

	private bool RenderPixels(nint hWnd, int width, int height, byte[]? pixels, int length)
	{
		if (!EnsureSurface(width, height))
			return false;
		if (pixels != null)
		{
			Marshal.Copy(pixels, 0, _pixelBuffer, length);
			_chromeBackupValid = false;
		}
		else
		{
			RestoreChromeBackup(width);
		}
		if (_chrome.ShowResizeGrip && WidgetGripPainter.TryGetBounds(width, height, _chrome.Scale, out SKRect grip))
		{
			SaveChromeBackup(width, height, grip);
			if (_gripSurface is null || _gripSurfaceWidth != width || _gripSurfaceHeight != height)
			{
				_gripSurface?.Dispose();
				var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
				_gripSurface = SKSurface.Create(info, _pixelBuffer, width * BytesPerPixel);
				_gripSurfaceWidth = width;
				_gripSurfaceHeight = height;
			}
			if (_gripSurface != null)
				WidgetGripPainter.Draw(_gripSurface.Canvas, width, height, _chrome.Scale, _chrome.GripActive);
		}
		else
		{
			_chromeBackupValid = false;
		}
		return PresentLayeredWindow(hWnd);
	}

	private unsafe void SaveChromeBackup(int width, int height, SKRect grip)
	{
		int left = Math.Max(0, (int)MathF.Floor(grip.Left) - 2);
		int top = Math.Max(0, (int)MathF.Floor(grip.Top) - 2);
		int right = Math.Min(width, (int)MathF.Ceiling(grip.Right) + 2);
		int bottom = Math.Min(height, (int)MathF.Ceiling(grip.Bottom) + 2);
		int backupWidth = right - left;
		int backupHeight = bottom - top;
		if (backupWidth <= 0 || backupHeight <= 0)
		{
			_chromeBackupValid = false;
			return;
		}
		int rowBytes = backupWidth * BytesPerPixel;
		int length = rowBytes * backupHeight;
		if (_chromeBackup == null || _chromeBackup.Length < length)
			_chromeBackup = new byte[length];
		fixed (byte* backup = _chromeBackup)
		{
			for (int row = 0; row < backupHeight; row++)
			{
				byte* source = (byte*)_pixelBuffer + ((top + row) * width + left) * BytesPerPixel;
				Buffer.MemoryCopy(source, backup + row * rowBytes, rowBytes, rowBytes);
			}
		}
		_chromeBackupX = left;
		_chromeBackupY = top;
		_chromeBackupWidth = backupWidth;
		_chromeBackupHeight = backupHeight;
		_chromeBackupValid = true;
	}

	private unsafe void RestoreChromeBackup(int width)
	{
		if (!_chromeBackupValid || _chromeBackup == null)
		{
			_chromeBackupValid = false;
			return;
		}
		int rowBytes = _chromeBackupWidth * BytesPerPixel;
		fixed (byte* backup = _chromeBackup)
		{
			for (int row = 0; row < _chromeBackupHeight; row++)
			{
				byte* destination = (byte*)_pixelBuffer + ((_chromeBackupY + row) * width + _chromeBackupX) * BytesPerPixel;
				Buffer.MemoryCopy(backup + row * rowBytes, destination, rowBytes, rowBytes);
			}
		}
		_chromeBackupValid = false;
	}

	public void ScheduleUpdate(Dispatcher dispatcher, nint hWnd)
	{
		if (_scheduledUpdate?.Status == DispatcherOperationStatus.Pending)
		{
			return;
		}
		_scheduledUpdate = dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action<nint>(UpdateWindow), hWnd);
	}

	private bool PresentLayeredWindow(nint hWnd)
	{
		PixelPoint origin = default;
		var blend = new BlendFunction
		{
			BlendOp = SourceOver,
			SourceConstantAlpha = byte.MaxValue,
			AlphaFormat = SourceAlpha
		};
		if (UpdateLayeredWindow(hWnd, 0, 0, ref _size, _memoryDc, ref origin, 0, ref blend, UseAlphaBlending))
		{
			StartupProfiler.RecordMilestoneOnce("the first widget's picture is up");
			return true;
		}
		if (!_presentFailureLogged)
		{
			int error = Marshal.GetLastWin32Error();
			AppLogger.Log($"Widgets: UpdateLayeredWindow failed ({error}); said once per widget");
			_presentFailureLogged = true;
		}
		return false;
	}

	private bool EnsureSurface(int width, int height)
	{
		if (_dibSection != 0 && _size.Width == width && _size.Height == height)
		{
			return true;
		}

		ReleaseSurface();
		_memoryDc = CreateCompatibleDC(0);
		if (_memoryDc == 0)
		{
			return false;
		}

		// A negative DIB height preserves the top-down order of the premultiplied BGRA rows.
		var header = new Win32NativeApi.BitmapInfoHeader
		{
			Size = (uint)Marshal.SizeOf<Win32NativeApi.BitmapInfoHeader>(),
			Width = width,
			Height = -height,
			Planes = 1,
			BitCount = BytesPerPixel * 8
		};
		_dibSection = Win32NativeApi.CreateDIBSection(_memoryDc, ref header, 0, out _pixelBuffer, 0, 0);
		if (_dibSection == 0 || _pixelBuffer == 0)
		{
			ReleaseSurface();
			return false;
		}

		nint previousBitmap = SelectObject(_memoryDc, _dibSection);
		if (previousBitmap == 0 || previousBitmap == -1)
		{
			ReleaseSurface();
			return false;
		}
		_previousBitmap = previousBitmap;
		_size = new PixelSize { Width = width, Height = height };
		_chromeBackupValid = false;
		return true;
	}

	private void ReleaseSurface()
	{
		_gripSurface?.Dispose();
		_gripSurface = null;
		_gripSurfaceWidth = 0;
		_gripSurfaceHeight = 0;
		if (_previousBitmap != 0)
		{
			SelectObject(_memoryDc, _previousBitmap);
			_previousBitmap = 0;
		}
		if (_dibSection != 0)
		{
			Win32NativeApi.DeleteObject(_dibSection);
			_dibSection = 0;
		}
		if (_memoryDc != 0)
		{
			DeleteDC(_memoryDc);
			_memoryDc = 0;
		}
		_pixelBuffer = 0;
		_size = default;
	}

	public void Dispose()
	{
		_scheduledUpdate?.Abort();
		_scheduledUpdate = null;
		ReleaseSurface();
	}

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UpdateLayeredWindow(nint hWnd, nint dstDc, nint dstPoint, ref PixelSize size,
		nint srcDc, ref PixelPoint srcPoint, uint colorKey, ref BlendFunction blend, uint flags);

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern nint SelectObject(nint hdc, nint gdiObject);
}
