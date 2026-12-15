using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using SkiaSharp;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal sealed class NotificationIconResolver : IDisposable
{
	private const int IconSize = 96;

	private const long MaxFileBytes = 4194304L;

	private const int AlphaThreshold = 8;

	private const float GlyphScale = 0.6f;

	private static readonly SKColor TileBackground = new SKColor(0, 103, 192);

	private const int MaxSenders = 64;
	private readonly Dictionary<string, SenderIcon> _icons = new(StringComparer.OrdinalIgnoreCase);
	private readonly Queue<string> _senders = new();
	private bool _disposed;

	private sealed class SenderIcon(Func<Task<SKImage?>> load)
	{
		public readonly Lazy<Task<SKImage?>> Image = new(load);
		public int Readers;
		public bool Retired;
	}

	public Task<SKImage?> GetIconCopyAsync(UserNotification notification, string appId, string appName)
	{
		string key = ((appId.Length > 0) ? appId : ("name:" + appName));
		return CopySenderIconAsync(key, () => ResolveIconAsync(notification, appId, appName));
	}

	internal async Task<SKImage?> CopySenderIconAsync(string key, Func<Task<SKImage?>> load)
	{
		SenderIcon entry;
		lock (_icons)
		{
			if (_disposed) return null;
			if (!_icons.TryGetValue(key, out entry!))
			{
				if (_senders.Count == MaxSenders) RetireOldest();
				_icons[key] = entry = new SenderIcon(load);
				_senders.Enqueue(key);
			}
			entry.Readers++;
		}
		SKImage? icon = null;
		try
		{
			icon = await entry.Image.Value.ConfigureAwait(false);
			return icon is null ? null : CopyIcon(icon);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notifications: icon for " + key + " failed: " + exception.Message);
			return null;
		}
		finally
		{
			lock (_icons)
			{
				if (--entry.Readers == 0 && entry.Retired) icon?.Dispose();
			}
		}
	}

	// A load or copy already in progress still owns the original until its last reader exits.
	private void RetireOldest()
	{
		if (!_icons.Remove(_senders.Dequeue(), out var entry)) return;
		entry.Retired = true;
		if (entry.Readers == 0 && entry.Image.IsValueCreated && entry.Image.Value.IsCompletedSuccessfully)
			entry.Image.Value.Result?.Dispose();
	}

	public void Dispose()
	{
		lock (_icons)
		{
			_disposed = true;
			while (_senders.Count > 0) RetireOldest();
		}
	}

	private static async Task<SKImage?> ResolveIconAsync(UserNotification notification, string appId, string appName)
	{
		List<string> attempts = new List<string>(3);
		SKImage? icon = await ReadAppLogoAsync(notification, attempts);
		string iconSource = "";
		if (icon == null && appId.Length > 0)
		{
			icon = await RunOnStaThreadAsync(() => LoadShellIcon("shell:AppsFolder\\" + appId, "Start", attempts));
			iconSource = "its Start menu entry";
		}
		if (icon == null && appId.Length > 0)
		{
			string? registeredPath = AppUserModelRegistry.GetRegisteredIconPath(appId);
			if (registeredPath != null)
			{
				icon = LoadIconFile(registeredPath, "registered", attempts);
				iconSource = "the picture registered for its notices";
			}
		}
		if (icon == null)
		{
			string? executable = ResolveExecutable(appId) ?? AppUserModelRegistry.GetNotifyIconExecutablePath(appId);
			if (executable != null)
			{
				icon = await RunOnStaThreadAsync(() => LoadShellIcon(executable, "exe", attempts));
				iconSource = "its exe";
			}
		}
		if (icon == null)
		{
			byte[]? traySnapshot = AppUserModelRegistry.ReadNotifyIconSnapshot(appId);
			if (traySnapshot != null)
			{
				icon = DecodeIcon(traySnapshot, "tray", attempts);
				iconSource = "its tray icon";
			}
		}
		if (icon == null && AumidParser.IsToastActivatorId(appId))
		{
			string? settingsLogoPath = AppUserModelRegistry.GetSettingsLogoPath();
			if (settingsLogoPath != null)
			{
				icon = LoadIconFile(settingsLogoPath, "Windows", attempts);
				iconSource = "Windows' Settings";
			}
		}
		if (icon == null)
		{
			AppLogger.Log($"Notifications: no icon for {appName} ({appId}): {string.Join("; ", attempts)}. Its notices show its initial.");
		}
		else if (iconSource.Length > 0)
		{
			AppLogger.Log($"Notifications: {appName}'s icon comes from {iconSource}.");
		}
		return icon;
	}

	private static async Task<SKImage?> ReadAppLogoAsync(UserNotification notification, List<string> attempts)
	{
		try
		{
			using IRandomAccessStreamWithContentType logoStream = await notification.AppInfo.DisplayInfo.GetLogo(new Size(IconSize, IconSize)).OpenReadAsync();
			using Stream stream = logoStream.AsStreamForRead();
			using MemoryStream encodedLogo = new MemoryStream();
			await stream.CopyToAsync(encodedLogo);
			if (encodedLogo.Length == 0L)
			{
				attempts.Add("logo: empty");
				return null;
			}
			using SKData data = SKData.CreateCopy(encodedLogo.ToArray());
			using SKBitmap logo = SKBitmap.Decode(data);
			if (logo == null)
			{
				attempts.Add("logo: not a picture");
				return null;
			}
			if (IsBlank(logo))
			{
				attempts.Add("logo: blank");
				return null;
			}
			return SKImage.FromBitmap(logo);
		}
		catch (Exception exception)
		{
			attempts.Add("logo: " + exception.Message);
			return null;
		}
	}

	private static SKImage? LoadIconFile(string path, string source, List<string> attempts)
	{
		try
		{
			if (new FileInfo(path).Length > MaxFileBytes)
			{
				attempts.Add(source + ": too large");
				return null;
			}
			return DecodeIcon(File.ReadAllBytes(path), source, attempts);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			attempts.Add(source + ": " + exception.Message);
			return null;
		}
	}

	private static SKImage? DecodeIcon(byte[] encodedIcon, string source, List<string> attempts)
	{
		using SKData data = SKData.CreateCopy(encodedIcon);
		using SKBitmap bitmap = SKBitmap.Decode(data);
		if (bitmap == null)
		{
			attempts.Add(source + ": not a picture");
			return null;
		}
		if (IsBlank(bitmap))
		{
			attempts.Add(source + ": blank");
			return null;
		}
		using SKBitmap rgbaBitmap = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
		using SKPixmap pixmap = bitmap.PeekPixels();
		if (pixmap == null || !pixmap.ReadPixels(rgbaBitmap.Info, rgbaBitmap.GetPixels(), rgbaBitmap.RowBytes))
		{
			return SKImage.FromBitmap(bitmap);
		}
		return LockKeyDetector.IsLockKeyOverlay(rgbaBitmap.GetPixelSpan()) ? DrawMonochromeTile(bitmap) : SKImage.FromBitmap(bitmap);
	}

	private static SKImage DrawMonochromeTile(SKBitmap bitmap)
	{
		using SKSurface surface = SKSurface.Create(new SKImageInfo(IconSize, IconSize, SKColorType.Rgba8888, SKAlphaType.Premul));
		surface.Canvas.Clear(TileBackground);
		SKRect source = FindOpaqueBounds(bitmap);
		float scale = IconSize * GlyphScale / Math.Max(source.Width, source.Height);
		SKRect dest = SKRect.Create((IconSize - source.Width * scale) / 2f, (IconSize - source.Height * scale) / 2f, source.Width * scale, source.Height * scale);
		using SKImage image = SKImage.FromBitmap(bitmap);
		using SKColorFilter colorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn);
		using SKPaint paint = new SKPaint
		{
			ColorFilter = colorFilter,
			IsAntialias = true
		};
		surface.Canvas.DrawImage(image, source, dest, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
		return surface.Snapshot();
	}

	private static SKRect FindOpaqueBounds(SKBitmap bitmap)
	{
		int left = bitmap.Width;
		int top = bitmap.Height;
		int right = 0;
		int bottom = 0;
		for (int y = 0; y < bitmap.Height; y++)
		{
			for (int x = 0; x < bitmap.Width; x++)
			{
				if (bitmap.GetPixel(x, y).Alpha > AlphaThreshold)
				{
					left = Math.Min(left, x);
					right = Math.Max(right, x + 1);
					top = Math.Min(top, y);
					bottom = Math.Max(bottom, y + 1);
				}
			}
		}
		if (right <= left)
		{
			return new SKRect(0f, 0f, bitmap.Width, bitmap.Height);
		}
		return new SKRect(left, top, right, bottom);
	}

	private static SKImage? LoadShellIcon(string path, string source, List<string> attempts)
	{
		try
		{
			SKImage? icon = ShellIconExtractor.GetSquareShellImage(path, IconSize, false) ?? (InstalledAppCatalog.IsAppsFolderPath(path) ? PinnedAppLauncher.LoadAppIcon(path) : null);
			if (icon == null)
			{
				attempts.Add(source + ": none");
			}
			return icon;
		}
		catch (Exception exception)
		{
			attempts.Add(source + ": " + exception.Message);
			return null;
		}
	}

	private static string? ResolveExecutable(string appId)
	{
		if (AumidParser.TryParseAppUserModelId(appId, out Guid folderId, out string relativePath))
		{
			string? folder = KnownFolderResolver.GetFolderPath(folderId);
			appId = folder != null ? Path.Combine(folder, relativePath) : "";
		}
		if (!AumidParser.IsExecutablePath(appId) || !File.Exists(appId))
		{
			return null;
		}
		return appId;
	}

	private static Task<SKImage?> RunOnStaThreadAsync(Func<SKImage?> work)
	{
		var completion = new TaskCompletionSource<SKImage?>(TaskCreationOptions.RunContinuationsAsynchronously);
		Thread thread = new Thread(() =>
		{
			try
			{
				completion.SetResult(work());
			}
			catch (Exception exception)
			{
				completion.SetException(exception);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Glimbar sender icon";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return completion.Task;
	}

	private static bool IsBlank(SKBitmap bitmap)
	{
		for (int index = 0; index < bitmap.Height; index += 2)
		{
			for (int loopIndex = 0; loopIndex < bitmap.Width; loopIndex += 2)
			{
				if (bitmap.GetPixel(loopIndex, index).Alpha > AlphaThreshold)
				{
					return false;
				}
			}
		}
		return true;
	}

	private static SKImage? CopyIcon(SKImage icon)
	{
		using SKPixmap pixmap = icon.PeekPixels();
		return (pixmap == null) ? null : SKImage.FromPixelCopy(pixmap);
	}
}
