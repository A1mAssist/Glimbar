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
	private byte[]? _basePixels;
	private WidgetSurfaceChrome _chrome = WidgetSurfaceChrome.Hidden;
	private bool _presentFailureLogged;
	private DispatcherOperation? _scheduledUpdate;

	// Keep the window procedure alive for as long as the surface owns the widget.
	public HwndSourceHook? WindowMessageHook { get; set; }

	public bool Update(nint hWnd, byte[] pixels, int width, int height, WidgetSurfaceChrome chrome = default)
	{
		if (hWnd == 0 || width <= 0 || height <= 0 || (long)width * height > pixels.Length / BytesPerPixel)
		{
			return false;
		}
		int length = width * height * BytesPerPixel;
		if (_basePixels == null || _basePixels.Length != length)
		{
			_basePixels = new byte[length];
		}
		Buffer.BlockCopy(pixels, 0, _basePixels, 0, length);
		_chrome = chrome;
		return PresentPixels(hWnd, width, height);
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
		if (hWnd != 0 && _pixelBuffer != 0 && _basePixels != null)
			PresentPixels(hWnd, _size.Width, _size.Height);
	}

	private bool PresentPixels(nint hWnd, int width, int height)
	{
		if (_basePixels == null || !EnsureSurface(width, height))
			return false;
		int length = width * height * BytesPerPixel;
		Marshal.Copy(_basePixels, 0, _pixelBuffer, length);
		if (_chrome.ShowResizeGrip)
		{
			var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var surface = SKSurface.Create(info, _pixelBuffer, width * BytesPerPixel);
			if (surface != null)
				WidgetGripPainter.Draw(surface.Canvas, width, height, _chrome.Scale, _chrome.GripActive);
		}
		return PresentLayeredWindow(hWnd);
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
		return true;
	}

	private void ReleaseSurface()
	{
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
