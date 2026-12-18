using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

// A top-down, 32-bit DIB. Only the drawing operation selects the bitmap into its memory DC.
internal sealed class GdiCaptureBuffer : IDisposable
{
	[StructLayout(LayoutKind.Sequential)]
	private struct BitmapInfoHeader
	{
		public uint Size;
		public int Width;
		public int Height;
		public ushort Planes;
		public ushort BitCount;
		public uint Compression;
		public uint SizeImage;
		public int XPelsPerMeter;
		public int YPelsPerMeter;
		public uint ColorsUsed;
		public uint ColorsImportant;
	}

	private nint _memoryDc;
	private nint _bitmap;
	internal BgraFrame Frame { get; private set; }

	private GdiCaptureBuffer() { }

	internal static GdiCaptureBuffer? Create(int width, int height, nint compatibleDc = 0)
	{
		if (width <= 0 || height <= 0)
		{
			return null;
		}
		var buffer = new GdiCaptureBuffer { _memoryDc = CreateCompatibleDC(compatibleDc) };
		if (buffer._memoryDc == 0)
		{
			return null;
		}
		try
		{
			var header = new BitmapInfoHeader
			{
				Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
				Width = width,
				Height = -height,
				Planes = 1,
				BitCount = 32
			};
			buffer._bitmap = CreateDIBSection(buffer._memoryDc, ref header, 0, out var pixels, 0, 0);
			if (buffer._bitmap == 0 || pixels == 0)
			{
				return null;
			}
			buffer.Frame = new BgraFrame(pixels, width * 4, width, height);
			return buffer;
		}
		finally
		{
			if (buffer.Frame.Pixels == 0)
			{
				buffer.Dispose();
			}
		}
	}

	internal bool TryDraw(Func<nint, bool> draw)
	{
		nint previous = SelectObject(_memoryDc, _bitmap);
		if (previous == 0 || previous == -1)
		{
			return false;
		}
		try
		{
			return draw(_memoryDc);
		}
		finally
		{
			SelectObject(_memoryDc, previous);
		}
	}

	public void Dispose()
	{
		if (_bitmap != 0)
		{
			Win32NativeApi.DeleteObject(_bitmap);
			_bitmap = 0;
		}
		if (_memoryDc != 0)
		{
			DeleteDC(_memoryDc);
			_memoryDc = 0;
		}
		Frame = default;
	}

	[DllImport("gdi32.dll")]
	private static extern nint CreateCompatibleDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteDC(nint hdc);

	[DllImport("gdi32.dll")]
	private static extern nint SelectObject(nint hdc, nint gdiObject);

	[DllImport("gdi32.dll")]
	private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader bitmapInfo, uint usage, out nint bits, nint section, uint offset);
}
