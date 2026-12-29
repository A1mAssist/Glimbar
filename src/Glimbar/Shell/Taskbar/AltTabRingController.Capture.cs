using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class AltTabRingController
{
	private const uint SourceCopy = 13369376u;

	internal static bool IsNearlyUniformImage(SKImage image)
	{
		using SKPixmap pixels = image.PeekPixels();
		if (pixels == null)
		{
			return false;
		}
		SKColor center = pixels.GetPixelColor(pixels.Width / 2, pixels.Height / 2);
		for (int row = 0; row < 16; row++)
		{
			for (int column = 0; column < 16; column++)
			{
				SKColor sample = pixels.GetPixelColor((int)((float)pixels.Width * ((float)column + 0.5f) / 16f), (int)((float)pixels.Height * ((float)row + 0.5f) / 16f));
				if (Math.Abs(sample.Red - center.Red) > 3 || Math.Abs(sample.Green - center.Green) > 3 || Math.Abs(sample.Blue - center.Blue) > 3)
				{
					return false;
				}
			}
		}
		return true;
	}

	private static SKImage? CaptureScreenRegion(SKRectI region)
	{
		nint screenDc = GetDC(0);
		nint memoryDc = CreateCompatibleDC(screenDc);
		BitmapInfoHeader header = new BitmapInfoHeader
		{
			Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
			Width = region.Width,
			Height = -region.Height,
			Planes = 1,
			BitCount = 32
		};
		nint bitmap = CreateDIBSection(memoryDc, ref header, 0u, out var pixels, 0, 0u);
		nint previous = SelectObject(memoryDc, bitmap);
		try
		{
			if (bitmap == 0 || !BitBlt(memoryDc, 0, 0, region.Width, region.Height, screenDc, region.Left, region.Top, SourceCopy))
			{
				return null;
			}
			using SKImage image = SKImage.FromPixels(new SKImageInfo(region.Width, region.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), pixels, region.Width * 4);
			if (image == null || IsBlackFrame(pixels, region.Width, region.Height))
			{
				return null;
			}
			float scale = MathF.Min(1f, PictureMaxWidth / (float)region.Width);
			int width = Math.Max(1, (int)((float)region.Width * scale));
			int height = Math.Max(1, (int)((float)region.Height * scale));
			using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
			if (surface == null)
			{
				return null;
			}
			surface.Canvas.DrawImage(image, SKRect.Create(region.Width, region.Height), SKRect.Create(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
			return surface.Snapshot();
		}
		finally
		{
			SelectObject(memoryDc, previous);
			if (bitmap != 0)
			{
				DeleteObject(bitmap);
			}
			DeleteDC(memoryDc);
			ReleaseDC(0, screenDc);
		}
	}

	[DllImport("gdi32.dll", EntryPoint = "BitBlt")]
	private static extern bool BitBlt(nint destinationDc, int x, int y, int width, int height, nint sourceDc, int sourceX, int sourceY, uint rasterOperation);

	internal static SKImage? CaptureWindowImage(nint windowHandle, int maxWidth = 720, int frameInset = 0,
		int maxPixels = int.MaxValue)
	{
		if (!Win32NativeApi.GetWindowRect(windowHandle, out NativeRect bounds) || bounds.Width < 8 || bounds.Height < 8)
		{
			return null;
		}
		int width = bounds.Width;
		int height = bounds.Height;
		nint screenDc = GetDC(0);
		nint memoryDc = CreateCompatibleDC(screenDc);
		BitmapInfoHeader header = new BitmapInfoHeader
		{
			Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
			Width = width,
			Height = -height,
			Planes = 1,
			BitCount = 32
		};
		nint bitmap = CreateDIBSection(memoryDc, ref header, 0u, out var pixels, 0, 0u);
		nint previous = SelectObject(memoryDc, bitmap);
		try
		{
			if (bitmap == 0 || !PrintWindow(windowHandle, memoryDc, 2u))
			{
				return null;
			}
			using SKImage image = SKImage.FromPixels(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), pixels, width * 4);
			if (image == null || IsBlackFrame(pixels, width, height))
			{
				return null;
			}
			SKRectI crop = SKRectI.Create(width, height);
			if (DwmGetWindowAttribute(windowHandle, ExtendedFrameBounds, out var frame, Marshal.SizeOf<NativeRect>()) == 0 && frame.Width > 0)
			{
				crop = SKRectI.Intersect(crop, SKRectI.Create(frame.Left - bounds.Left, frame.Top - bounds.Top, frame.Width, frame.Height));
			}
			if (frameInset > 0)
			{
				int insetX = Math.Min(frameInset, Math.Max(0, (crop.Width - 2) / 2));
				int insetY = Math.Min(frameInset, Math.Max(0, (crop.Height - 2) / 2));
				crop = SKRectI.Create(crop.Left + insetX, crop.Top + insetY, crop.Width - 2 * insetX, crop.Height - 2 * insetY);
			}
			return ResizeWindowPicture(image, crop, maxWidth, maxPixels);
		}
		finally
		{
			SelectObject(memoryDc, previous);
			if (bitmap != 0)
			{
				DeleteObject(bitmap);
			}
			DeleteDC(memoryDc);
			ReleaseDC(0, screenDc);
		}
	}

	internal static SKImage? ResizeWindowPicture(SKImage image, SKRectI crop, int maxWidth, int maxPixels = int.MaxValue)
	{
		if (crop.Width <= 0 || crop.Height <= 0)
			return null;
		double scale = Math.Min(1d, Math.Min((double)maxWidth / crop.Width,
			Math.Sqrt(maxPixels / ((double)crop.Width * crop.Height))));
		int width = Math.Max(1, (int)(crop.Width * scale));
		int height = Math.Max(1, (int)(crop.Height * scale));
		using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
			return null;
		var sampling = scale == 1d ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.Mitchell);
		surface.Canvas.DrawImage(image, crop, SKRect.Create(width, height), sampling);
		return surface.Snapshot();
	}

	private unsafe static bool IsBlackFrame(nint pixels, int width, int height)
	{
		for (int row = 1; row < 8; row++)
		{
			for (int column = 1; column < 8; column++)
			{
				if ((*(uint*)(pixels + (nint)(((long)(height * row / 8) * (long)width + width * column / 8) * 4)) & 0xFFFFFF) != 0)
				{
					return false;
				}
			}
		}
		return true;
	}

	private struct BitmapInfoHeader
	{
		public uint Size;
		public int Width;
		public int Height;
		public ushort Planes;
		public ushort BitCount;
		public uint Compression;
		public uint ImageSize;
		public int XPelsPerMeter;
		public int YPelsPerMeter;
		public uint ColorsUsed;
		public uint ColorsImportant;
	}

	[DllImport("user32.dll", EntryPoint = "PrintWindow")]
	private static extern bool PrintWindow(nint window, nint destinationDc, uint flags);

	[DllImport("user32.dll", EntryPoint = "GetDC")]
	private static extern nint GetDC(nint window);

	[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
	private static extern int ReleaseDC(nint window, nint dc);

	[DllImport("gdi32.dll", EntryPoint = "CreateCompatibleDC")]
	private static extern nint CreateCompatibleDC(nint sourceDc);

	[DllImport("gdi32.dll", EntryPoint = "CreateDIBSection")]
	private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader header, uint usage, out nint pixels, nint section, uint offset);

	[DllImport("gdi32.dll", EntryPoint = "SelectObject")]
	private static extern nint SelectObject(nint dc, nint gdiObject);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	private static extern bool DeleteObject(nint gdiObject);

	[DllImport("gdi32.dll", EntryPoint = "DeleteDC")]
	private static extern bool DeleteDC(nint dc);
}
