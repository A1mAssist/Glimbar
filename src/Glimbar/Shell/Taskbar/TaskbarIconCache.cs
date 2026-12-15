using System;
using System.IO;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal static class TaskbarIconCache
{
	private static readonly string _cacheDirectory = Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "icon-cache");

	private static readonly TimeSpan _maxCacheAge = TimeSpan.FromDays(90);

	private static bool _cleanupDone;

	public static SKImage? LoadIcon(string cacheKey, int size)
	{
		string cachePath = GetCachePath(cacheKey, size);
		try
		{
			if (!File.Exists(cachePath))
			{
				return null;
			}
			using SKBitmap bitmap = SKBitmap.Decode(cachePath);
			if (bitmap == null || bitmap.Width <= 0)
			{
				return null;
			}
			return SKImage.FromPixelCopy(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: a kept icon could not be read: " + exception.Message);
			return null;
		}
	}

	public static bool SaveIcon(string cacheKey, int size, SKImage image)
	{
		string cachePath = GetCachePath(cacheKey, size);
		try
		{
			using SKData encodedIcon = image.Encode(SKEncodedImageFormat.Png, 100);
			if (encodedIcon == null)
			{
				return false;
			}
			byte[] pngBytes = encodedIcon.ToArray();
			if (File.Exists(cachePath) && File.ReadAllBytes(cachePath).AsSpan().SequenceEqual(pngBytes))
			{
				File.SetLastWriteTimeUtc(cachePath, DateTime.UtcNow);
				return false;
			}
			Directory.CreateDirectory(_cacheDirectory);
			string temporaryPath = cachePath + ".tmp";
			File.WriteAllBytes(temporaryPath, pngBytes);
			File.Move(temporaryPath, cachePath, overwrite: true);
			return true;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: an icon could not be kept: " + exception.Message);
			return false;
		}
	}

	public static void CleanupStaleIcons()
	{
		if (_cleanupDone)
		{
			return;
		}
		_cleanupDone = true;
		try
		{
			if (!Directory.Exists(_cacheDirectory))
			{
				return;
			}
			DateTime expirationCutoff = DateTime.UtcNow - _maxCacheAge;
			foreach (string cachePath in Directory.EnumerateFiles(_cacheDirectory))
			{
				if (File.GetLastWriteTimeUtc(cachePath) < expirationCutoff || cachePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
				{
					File.Delete(cachePath);
				}
			}
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: old kept icons could not be removed: " + exception.Message);
		}
	}

	private static string GetCachePath(string cacheKey, int size)
	{
		return Path.Combine(_cacheDirectory, WallpaperImageCache.CreateCacheKey(cacheKey, size));
	}
}
