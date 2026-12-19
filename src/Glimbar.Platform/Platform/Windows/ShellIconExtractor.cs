using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using SkiaSharp;
using Glimbar.Services.Integrations;

namespace Glimbar.Platform.Windows;

internal static class ShellIconExtractor
{
	[ComImport]
	[Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItemImageFactory
	{
		[PreserveSig]
		int GetImage(NativeSize size, int flags, out nint bitmapHandle);
	}

	public struct NativeSize
	{
		public int Width;

		public int Height;
	}

	private struct NativeBitmap
	{
		public int Type;

		public int Width;

		public int Height;

		public int WidthBytes;

		public ushort Planes;

		public ushort BitsPerPixel;

		public nint Bits;
	}

	private struct IconBitmapInfoHeader
	{
		public int Size;

		public int Width;

		public int Height;

		public ushort Planes;

		public ushort BitCount;

		public int Compression;

		public int ImageSize;

		public int XPixelsPerMeter;

		public int YPixelsPerMeter;

		public int ColorsUsed;

		public int ImportantColors;
	}

	private const int BiggerSizeAllowed = 1;

	private const int IconOnly = 4;

	private const int ThumbnailOnly = 8;

	private static readonly Guid ImageFactoryId = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");

	private static readonly object CacheLock = new object();

	private static readonly Dictionary<int, byte[]?> IconCache = new();

	private static readonly int[] IconScaleFactors = new int[3] { 4, 2, 1 };

	private const int MaxIconSize = 256;

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName", PreserveSig = false)]
	private static extern void SHCreateItemFromParsingName(string path, nint bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory shellItem);

	[DllImport("gdi32.dll", EntryPoint = "GetObject")]
	private static extern int GetObject(nint gdiObject, int size, out NativeBitmap value);

	[DllImport("gdi32.dll", EntryPoint = "GetDIBits")]
	private static extern int GetDIBits(nint hdc, nint bitmap, uint startScanLine, uint scanLineCount, byte[] bits, ref IconBitmapInfoHeader bitmapInfo, uint usage);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	private static extern bool DeleteObject(nint gdiObject);

	[DllImport("user32.dll", EntryPoint = "GetDC")]
	private static extern nint GetDC(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
	private static extern int ReleaseDC(nint hwnd, nint hdc);

	public static SKImage? GetSquareShellImage(string path, int size, bool thumbnailOnly = false)
	{
		return GetShellImage(path, size, size, thumbnailOnly);
	}

	public static SKImage? GetShellImage(string path, int maxWidth, int maxHeight, bool thumbnailOnly = false)
	{
		return LoadShellImage(path, maxWidth, maxHeight, BiggerSizeAllowed | (thumbnailOnly ? ThumbnailOnly : 0));
	}

	public static (SKImage? Image, Exception? Error, bool TimedOut) GetShellImageWithTimeout(string path, int maxWidth, int maxHeight, bool thumbnailOnly, int timeoutMilliseconds)
	{
		object gate = new object();
		bool abandoned = false;
		bool completed = false;
		SKImage? result = null;
		Exception? error = null;
		using ManualResetEventSlim finished = new ManualResetEventSlim(initialState: false);
		Thread thread = new Thread(() =>
		{
			SKImage? image = null;
			Exception? failure = null;
			try
			{
				image = GetShellImage(path, maxWidth, maxHeight, thumbnailOnly);
			}
			catch (Exception exception)
			{
				failure = exception;
			}
			lock (gate)
			{
				if (abandoned)
				{
					image?.Dispose();
				}
				else
				{
					result = image;
					error = failure;
					completed = true;
				}
			}
			finished.Set();
		})
		{
			IsBackground = true,
			Name = "Glimbar shell thumbnail",
			Priority = ThreadPriority.BelowNormal
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		bool replied = finished.Wait(timeoutMilliseconds);
		lock (gate)
		{
			if (completed)
			{
				return (result, error, false);
			}
			abandoned = true;
			return (null, null, !replied);
		}
	}

	public static SKImage? GetShellIcon(string path, int outputSize)
	{
		SKImage? icon = null;
		(byte, byte, byte)? square = null;
		int requestedSize = 0;
		for (int index = 0; index < IconScaleFactors.Length; index++)
		{
			requestedSize = Math.Min(MaxIconSize, outputSize * IconScaleFactors[index]);
			bool lastAttempt = index == IconScaleFactors.Length - 1;
			icon = ExtractShellImage(path, outputSize, outputSize, IconOnly, requestedSize, true, out square, out bool hasTransparentBorder, !lastAttempt);
			if (!hasTransparentBorder | lastAttempt)
			{
				break;
			}
		}
		if (icon != null && square is { } borderColor)
		{
			if (AppIconResolver.IsPackagedAppEntry(path))
			{
				SKImage? packageLogo = AppIconResolver.LoadPackageLogo(path, outputSize, requestedSize, borderColor);
				if (packageLogo == null)
				{
					return icon;
				}
				icon.Dispose();
				return packageLogo;
			}
		}
		return icon;
	}

	public static bool IsBlankShortcutIcon(string path, SKImage icon)
	{
		if ((!path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) || icon.Width != icon.Height)
		{
			return false;
		}
		byte[]? blankPixels = GetBlankIconPixels(icon.Width);
		if (blankPixels == null)
		{
			return false;
		}
		byte[]? iconPixels = ReadIconPixels(icon);
		if (iconPixels != null)
		{
			return FrameImageComparer.AreFramesSimilar(iconPixels, blankPixels, icon.Width, icon.Height);
		}
		return false;
	}

	internal static SKImage? ConvertIconBitmap(nint bitmapHandle, int maxWidth, int maxHeight)
	{
		return ConvertBitmap(bitmapHandle, maxWidth, maxHeight, isIcon: true, out _, out _);
	}

	private static byte[]? GetBlankIconPixels(int size)
	{
		lock (CacheLock)
		{
			if (IconCache.TryGetValue(size, out byte[]? value))
			{
				return value;
			}
			byte[]? pixels = null;
			try
			{
				string blankFile = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "blank.glimbar-unknown");
				if (!File.Exists(blankFile))
				{
					File.WriteAllBytes(blankFile, default(ReadOnlySpan<byte>));
				}
				using SKImage? blankIcon = GetShellIcon(blankFile, size);
				if (blankIcon != null && blankIcon.Width == size)
				{
					pixels = ReadIconPixels(blankIcon);
				}
			}
			catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
			{
				PlatformLog.Log("Taskbar: Windows' blank file icon could not be read: " + exception.Message);
			}
			IconCache[size] = pixels;
			return pixels;
		}
	}

	private static byte[]? ReadIconPixels(SKImage icon)
	{
		SKImageInfo dstInfo = new SKImageInfo(icon.Width, icon.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		byte[] pixels = new byte[dstInfo.BytesSize];
		GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			return icon.ReadPixels(dstInfo, pinnedPixels.AddrOfPinnedObject(), dstInfo.RowBytes, 0, 0) ? pixels : null;
		}
		finally
		{
			pinnedPixels.Free();
		}
	}

	public static bool CanCreateImageFactory(string path)
	{
		try
		{
			SHCreateItemFromParsingName(path, 0, ImageFactoryId, out IShellItemImageFactory imageFactory);
			Marshal.ReleaseComObject(imageFactory);
			return true;
		}
		catch (Exception exception) when (exception is COMException || exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException || exception is InvalidCastException)
		{
			return false;
		}
	}

	private static SKImage? LoadShellImage(string path, int maxWidth, int maxHeight, int flags)
	{
		return ExtractShellImage(path, maxWidth, maxHeight, flags, Math.Max(maxWidth, maxHeight), false, out _, out _);
	}

	private static SKImage? ExtractShellImage(string path, int maxWidth, int maxHeight, int flags, int requestedSize, bool isIcon, out (byte R, byte G, byte B)? square, out bool hasTransparentBorder, bool skipPaddedIcon = false)
	{
		nint bitmapHandle = 0;
		square = null;
		hasTransparentBorder = false;
		try
		{
			SHCreateItemFromParsingName(path, 0, ImageFactoryId, out IShellItemImageFactory imageFactory);
			try
			{
				if (imageFactory.GetImage(new NativeSize
				{
					Width = requestedSize,
					Height = requestedSize
				}, flags, out bitmapHandle) != 0 || bitmapHandle == 0)
				{
					return null;
				}
			}
			finally
			{
				Marshal.ReleaseComObject(imageFactory);
			}
			return ConvertBitmap(bitmapHandle, maxWidth, maxHeight, isIcon, out square, out hasTransparentBorder, skipPaddedIcon);
		}
		catch (Exception exception) when (exception is COMException || exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException || exception is InvalidCastException)
		{
			PlatformLog.Log("Thumbnail: " + Path.GetFileName(path) + ": " + exception.Message);
			return null;
		}
		finally
		{
			if (bitmapHandle != 0)
			{
				DeleteObject(bitmapHandle);
			}
		}
	}

	private static SKImage? ConvertBitmap(nint bitmapHandle, int maxWidth, int maxHeight, bool isIcon, out (byte R, byte G, byte B)? square, out bool hasTransparentBorder, bool skipPaddedIcon = false)
	{
		square = null;
		hasTransparentBorder = false;
		if (GetObject(bitmapHandle, Marshal.SizeOf<NativeBitmap>(), out var bitmap) == 0 || bitmap.Width <= 0 || bitmap.Height == 0)
		{
			return null;
		}
		int width = bitmap.Width;
		int height = Math.Abs(bitmap.Height);
		IconBitmapInfoHeader header = new IconBitmapInfoHeader
		{
			Size = Marshal.SizeOf<IconBitmapInfoHeader>(),
			Width = width,
			Height = -height,
			Planes = 1,
			BitCount = 32
		};
		byte[] pixels = new byte[width * height * 4];
		nint screenDc = GetDC(0);
		try
		{
			if (GetDIBits(screenDc, bitmapHandle, 0u, (uint)height, pixels, ref header, 0u) == 0)
			{
				return null;
			}
		}
		finally
		{
			ReleaseDC(0, screenDc);
		}
		if (bitmap.BitsPerPixel < 32 || HasEmptyAlphaChannel(pixels))
		{
			for (int index = 3; index < pixels.Length; index += 4)
			{
				pixels[index] = byte.MaxValue;
			}
		}
		if (isIcon && WallpaperCropDetector.HasTransparentBorder(pixels, width, height))
		{
			hasTransparentBorder = true;
			if (skipPaddedIcon)
			{
				return null;
			}
			var (left, top, side) = WallpaperCropDetector.DetectCrop(pixels, width, height);
			byte[] croppedPixels = new byte[side * side * 4];
			for (int index = 0; index < side; index++)
			{
				Array.Copy(pixels, ((top + index) * width + left) * 4, croppedPixels, index * side * 4, side * 4);
			}
			height = side;
			width = side;
			pixels = croppedPixels;
		}
		if (isIcon && TaskbarIconSpecReader.HasOpaqueBorder(pixels, width, height))
		{
			square = TaskbarIconSpecReader.GetAverageBorderColor(pixels, width, height);
		}
		SKAlphaType alphaType = (HasUnpremultipliedColor(pixels) ? SKAlphaType.Unpremul : SKAlphaType.Premul);
		SKImageInfo info = new SKImageInfo(width, height, SKColorType.Bgra8888, alphaType);
		SKSizeI targetSize = ImageScaler.FitWithinBounds(width, height, maxWidth, maxHeight);
		if (targetSize.Width >= width && targetSize.Height >= height)
		{
			targetSize = new SKSizeI(width, height);
		}
		SKSamplingOptions sampling = (isIcon ? new SKSamplingOptions(SKCubicResampler.Mitchell) : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			using SKPixmap source = new SKPixmap(info, pinnedPixels.AddrOfPinnedObject(), width * 4);
			if (isIcon)
			{
				return DownsampleIcon(source, targetSize);
			}
			using SKBitmap scaledBitmap = new SKBitmap(new SKImageInfo(targetSize.Width, targetSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
			if (!source.ScalePixels(scaledBitmap.PeekPixels(), sampling))
			{
				return null;
			}
			return SKImage.FromBitmap(scaledBitmap);
		}
		finally
		{
			pinnedPixels.Free();
		}
	}

	private static SKImage? DownsampleIcon(SKPixmap source, SKSizeI targetSize)
	{
		SKBitmap current = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
		try
		{
			if (!source.ReadPixels(current.PeekPixels()))
			{
				return null;
			}
			while (current.Width / 2 >= targetSize.Width && current.Height / 2 >= targetSize.Height && current.Width > targetSize.Width)
			{
				SKBitmap halfSize = new SKBitmap(new SKImageInfo(current.Width / 2, current.Height / 2, SKColorType.Bgra8888, SKAlphaType.Premul));
				if (!current.PeekPixels().ScalePixels(halfSize.PeekPixels(), new SKSamplingOptions(SKFilterMode.Linear)))
				{
					halfSize.Dispose();
					return null;
				}
				current.Dispose();
				current = halfSize;
			}
			if (current.Width != targetSize.Width || current.Height != targetSize.Height)
			{
				SKBitmap finalBitmap = new SKBitmap(new SKImageInfo(targetSize.Width, targetSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
				if (!current.PeekPixels().ScalePixels(finalBitmap.PeekPixels(), new SKSamplingOptions(SKCubicResampler.Mitchell)))
				{
					finalBitmap.Dispose();
					return null;
				}
				current.Dispose();
				current = finalBitmap;
			}
			return SKImage.FromBitmap(current);
		}
		finally
		{
			current.Dispose();
		}
	}

	private static bool HasEmptyAlphaChannel(byte[] pixels)
	{
		for (int index = 3; index < pixels.Length; index += 4)
		{
			if (pixels[index] != 0)
			{
				return false;
			}
		}
		return true;
	}

	private static bool HasUnpremultipliedColor(byte[] pixels)
	{
		for (int index = 0; index < pixels.Length; index += 4)
		{
			if (Math.Max(pixels[index], Math.Max(pixels[index + 1], pixels[index + 2])) > pixels[index + 3])
			{
				return true;
			}
		}
		return false;
	}
}
