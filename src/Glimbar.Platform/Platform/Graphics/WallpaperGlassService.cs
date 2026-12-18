using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Windowing;
using SkiaSharp;
using Glimbar.Core.Clipboard;
using Glimbar.Core.UiSupport;

namespace Glimbar.Platform.Graphics;

internal static class WallpaperGlassService
{
	public sealed record WallpaperMonitor
	{
		public string Id { get; set; }

		public NativeRect Rect { get; set; }

		public string Path { get; set; }

		public WallpaperMonitor(string id, NativeRect rect, string path)
		{
			this.Id = id;
			this.Rect = rect;
			this.Path = path;
		}

		public void Deconstruct(out string id, out NativeRect rect, out string path)
		{
			id = Id;
			rect = Rect;
			path = Path;
		}
	}

	public sealed record StoredWallpaperPicture
	{
		public SKImage Image { get; set; }

		public int Width { get; set; }

		public int Height { get; set; }

		public StoredWallpaperPicture(SKImage image, int width, int height)
		{
			this.Image = image;
			this.Width = width;
			this.Height = height;
		}

		public void Deconstruct(out SKImage image, out int width, out int height)
		{
			image = Image;
			width = Width;
			height = Height;
		}
	}

	public enum DesktopWallpaperPosition
	{
		Center,
		Tile,
		Stretch,
		Fit,
		Fill,
		Span
	}

	[ComImport]
	[Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
	private class DesktopWallpaper
	{
	}

	[ComImport]
	[Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDesktopWallpaper
	{
		void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaperPath);

		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

		[return: MarshalAs(UnmanagedType.LPWStr)]
		string GetMonitorDevicePathAt(uint monitorIndex);

		uint GetMonitorDevicePathCount();

		NativeRect GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);

		void SetBackgroundColor(uint color);

		uint GetBackgroundColor();

		void SetPosition(DesktopWallpaperPosition position);

		DesktopWallpaperPosition GetPosition();
	}

	private const int StillRefreshMs = 60000;
	private const int PollIntervalMs = 5000;
	private const int SettleIntervalMs = 2500;
	private const int IdleTimeoutMs = 25000;
	private const float BaseBlurSigma = 4f;
	private const long NoTimestamp = long.MinValue / 2;

	private static volatile GlassBlurLook _requestedLook = VolumeBlurMapper.ComputeGlassBlurLook(50, BaseBlurSigma);
	private static GlassBlurLook? _appliedLook;
	private static volatile GlassBackdrop? _currentBackdrop;
	private static volatile GlassBackdrop? _stillBackdrop;
	private static string _stillSignature = "";
	private static long _lastStillRefresh = NoTimestamp;
	private static long _lastWallpaperWrite;
	private static long _lastRequest;
	private static Timer? _refreshTimer;
	private static string _windowSignature = "";
	private static LiveWallpaperRead _liveRead = LiveWallpaperRead.CreateInitialState();
	private static readonly object _refreshGate = new();
	private static volatile bool _liveFrameKept;
	private static readonly bool _decodeFullSize = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_GLASS_FULL") == "1";
	private static readonly string? _comparisonDirectory = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_GLASS_SAVE");

	public static GlassBackdrop? StillBackdrop => _stillBackdrop;
	public static Action? OnBackdropChanged { get; set; }
	public static bool HasLiveWallpaperFrame() => _liveFrameKept;
	public static GlassBlurLook BlurLook => _requestedLook;

	public static GlassBackdrop? RequestBackdrop(double nowSeconds)
	{
		long now = Environment.TickCount64;
		bool wake = now - Interlocked.Exchange(ref _lastRequest, now) > IdleTimeoutMs;
		if (_refreshTimer == null)
		{
			var timer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
			if (Interlocked.CompareExchange(ref _refreshTimer, timer, null) == null)
			{
				wake = true;
			}
			else
			{
				timer.Dispose();
			}
		}
		if (wake)
		{
			_refreshTimer.Change(0, Timeout.Infinite);
		}
		return _currentBackdrop;
	}

	public static void InvalidateStillWallpaper()
	{
		Interlocked.Exchange(ref _lastStillRefresh, NoTimestamp);
		_refreshTimer?.Change(400, Timeout.Infinite);
	}

	public static void MarkIdle()
	{
		Interlocked.Exchange(ref _lastRequest, NoTimestamp);
	}

	public static void SetGlassBlurPercent(int blurPercent)
	{
		_requestedLook = VolumeBlurMapper.ComputeGlassBlurLook(blurPercent, BaseBlurSigma);
		_refreshTimer?.Change(700, Timeout.Infinite);
	}

	private static void Refresh()
	{
		int dueTime = PollIntervalMs;
		bool active = false;
		lock (_refreshGate)
		{
			try
			{
				long now = Environment.TickCount64;
				if (now - Interlocked.Read(in _lastRequest) <= IdleTimeoutMs)
				{
					active = true;
					var look = _requestedLook;
					long lastWrite = GetWriteTime(GetTranscodedWallpaperPath());
					if (now - Interlocked.Read(in _lastStillRefresh) >= StillRefreshMs ||
						!ReferenceEquals(look, _appliedLook) || lastWrite != _lastWallpaperWrite)
					{
						Interlocked.Exchange(ref _lastStillRefresh, now);
						_appliedLook = look;
						_lastWallpaperWrite = lastWrite;
						RefreshStillOnStaThread(look);
					}
					dueTime = RefreshLiveWallpaper();
				}
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Wallpaper glass: " + exception.Message);
			}
		}
		if (active)
		{
			_refreshTimer?.Change(dueTime, Timeout.Infinite);
		}
	}

	private static int RefreshLiveWallpaper()
	{
		var windows = WindowBackdropCapture.FindWallpaperWindows();
		if (windows.Count == 0)
		{
			_liveFrameKept = false;
			if (_windowSignature.Length > 0)
			{
				PlatformLog.Log("Wallpaper glass: live wallpaper gone");
			}
			_windowSignature = "";
			PublishBackdrop(_stillBackdrop);
			return PollIntervalMs;
		}
		string signature = WindowBackdropCapture.GetWindowSignature(windows) + "|" + RuntimeHelpers.GetHashCode(_stillBackdrop);
		if (signature != _windowSignature)
		{
			_windowSignature = signature;
			_liveRead = LiveWallpaperRead.CreateInitialState();
			_liveFrameKept = false;
			PlatformLog.Log($"Wallpaper glass: a live wallpaper behind the icons, from {WindowBackdropCapture.GetProcessNames(windows)} ({windows.Count} window(s))");
			if (_currentBackdrop == null)
			{
				PublishBackdrop(_stillBackdrop);
			}
			return SettleIntervalMs;
		}
		if (_liveRead.Kept)
		{
			return PollIntervalMs;
		}
		var look = _appliedLook ?? _requestedLook;
		using var capture = new WindowBackdropCapture();
		var desktop = capture.CaptureDesktop(windows, _stillBackdrop, look.Sigma, look.Scale);
		bool wasUnreadable = _liveRead.Unreadable;
		_liveRead = _liveRead.RecordReadResult(desktop != null);
		if (desktop != null)
		{
			PublishBackdrop(desktop);
			if (_liveRead.Kept)
			{
				_liveFrameKept = true;
				PlatformLog.Log($"Wallpaper glass: live wallpaper, {windows.Count} window(s), frame kept");
			}
		}
		else if (_liveRead.Unreadable && !wasUnreadable)
		{
			PlatformLog.Log("Wallpaper glass: the live wallpaper gives no picture to read (black, or its window refuses); the widgets bend the wallpaper file's picture, and it is read again every few seconds");
			PublishBackdrop(_stillBackdrop);
		}
		else if (_currentBackdrop == null)
		{
			PublishBackdrop(_stillBackdrop);
		}
		return _liveRead.ReadAgainSoon ? SettleIntervalMs : PollIntervalMs;
	}

	private static void PublishBackdrop(GlassBackdrop? backdrop)
	{
		if (!ReferenceEquals(backdrop, _currentBackdrop))
		{
			_currentBackdrop = backdrop;
			OnBackdropChanged?.Invoke();
		}
	}

	private static void RefreshStillOnStaThread(GlassBlurLook look)
	{
		Thread thread = new Thread(() =>
		{
			try
			{
				RefreshStill(look);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Wallpaper glass: " + exception.Message);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Wallpaper glass";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		thread.Join();
	}

	public static GlassBackdrop WithRegionLuminance(GlassBackdrop backdrop, SKRectI region)
	{
		using SKPixmap pixmap = backdrop.Image.PeekPixels();
		if (pixmap == null)
		{
			return backdrop;
		}
		float scale = backdrop.Scale;
		int left = Math.Clamp((int)((float)(region.Left - backdrop.Origin.X) * scale), 0, backdrop.Image.Width - 1);
		int top = Math.Clamp((int)((float)(region.Top - backdrop.Origin.Y) * scale), 0, backdrop.Image.Height - 1);
		int right = Math.Clamp((int)((float)(region.Right - backdrop.Origin.X) * scale), left + 1, backdrop.Image.Width);
		int bottom = Math.Clamp((int)((float)(region.Bottom - backdrop.Origin.Y) * scale), top + 1, backdrop.Image.Height);
		double luminanceSum = 0.0;
		int sampleCount = 0;
		int stepX = Math.Max(1, (right - left) / 16);
		int stepY = Math.Max(1, (bottom - top) / 16);
		for (int y = top; y < bottom; y += stepY)
		{
			for (int x = left; x < right; x += stepX)
			{
				SKColor pixelColor = pixmap.GetPixelColor(x, y);
				luminanceSum += (0.2126 * (double)(int)pixelColor.Red + 0.7152 * (double)(int)pixelColor.Green + 0.0722 * (double)(int)pixelColor.Blue) / 255.0;
				sampleCount++;
			}
		}
		GlassBackdrop result = backdrop with { };
		result.Luminance = (sampleCount == 0) ? backdrop.Luminance : ((float)(luminanceSum / (double)sampleCount));
		return result;
	}

	private static void RefreshStill(GlassBlurLook look)
	{
		IDesktopWallpaper desktopWallpaper = (IDesktopWallpaper)new DesktopWallpaper();
		try
		{
			List<WallpaperMonitor> monitors = new List<WallpaperMonitor>();
			for (uint monitorIndex = 0u; monitorIndex < desktopWallpaper.GetMonitorDevicePathCount(); monitorIndex++)
			{
				string monitorId = desktopWallpaper.GetMonitorDevicePathAt(monitorIndex);
				NativeRect monitorBounds;
				try
				{
					monitorBounds = desktopWallpaper.GetMonitorRECT(monitorId);
				}
				catch (COMException)
				{
					continue;
				}
				if (monitorBounds.Width > 0 && monitorBounds.Height > 0)
				{
					string wallpaperPath;
					try
					{
						wallpaperPath = desktopWallpaper.GetWallpaper(monitorId) ?? "";
					}
					catch (COMException)
					{
						wallpaperPath = "";
					}
					if (wallpaperPath.Length == 0 || !File.Exists(wallpaperPath))
					{
						wallpaperPath = GetTranscodedWallpaperPath();
					}
					monitors.Add(new WallpaperMonitor(monitorId, monitorBounds, wallpaperPath));
				}
			}
			if (monitors.Count != 0)
			{
				DesktopWallpaperPosition position = desktopWallpaper.GetPosition();
				uint backgroundColor = desktopWallpaper.GetBackgroundColor();
				string monitorSignature = string.Join("|", monitors.Select(monitor =>
					$"{monitor.Rect.Left},{monitor.Rect.Top},{monitor.Rect.Right},{monitor.Rect.Bottom}:{monitor.Path}:{GetWriteTime(monitor.Path)}"));
				string signature = monitorSignature + $"|{position}|{backgroundColor}|{look.Sigma}";
				if (signature != _stillSignature || _stillBackdrop == null)
				{
					_stillSignature = signature;
					_stillBackdrop = DrawGlassBackdrop(monitors, position, backgroundColor, look);
					PlatformLog.Log($"Wallpaper glass: {monitors.Count} monitor(s), {position}");
				}
			}
		}
		finally
		{
			Marshal.ReleaseComObject(desktopWallpaper);
		}
	}

	private static string GetTranscodedWallpaperPath()
	{
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft\\Windows\\Themes\\TranscodedWallpaper");
		if (!File.Exists(path))
		{
			return "";
		}
		return path;
	}

	private static long GetWriteTime(string path)
	{
		try
		{
			return (path.Length > 0) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
		}
		catch (IOException)
		{
			return 0L;
		}
	}

	private static GlassBackdrop? DrawGlassBackdrop(IReadOnlyList<WallpaperMonitor> monitors,
		DesktopWallpaperPosition position, uint backgroundColor, GlassBlurLook look)
	{
		int desktopLeft = monitors.Min((WallpaperMonitor monitor) => monitor.Rect.Left);
		int desktopTop = monitors.Min((WallpaperMonitor monitor) => monitor.Rect.Top);
		int desktopWidth = monitors.Max((WallpaperMonitor monitor) => monitor.Rect.Right) - desktopLeft;
		int desktopHeight = monitors.Max((WallpaperMonitor monitor) => monitor.Rect.Bottom) - desktopTop;
		using SKSurface surface = SKSurface.Create(new SKImageInfo(desktopWidth, desktopHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(new SKColor((byte)(backgroundColor & 0xFF), (byte)((backgroundColor >> 8) & 0xFF), (byte)((backgroundColor >> 16) & 0xFF)));
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true
		};
		SKSamplingOptions sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
		(string Path, SKRect Area, DesktopWallpaperPosition Fit)[] placements = position == DesktopWallpaperPosition.Span
			? [(monitors[0].Path, SKRect.Create(0f, 0f, desktopWidth, desktopHeight), DesktopWallpaperPosition.Fill)]
			: monitors.Select(monitor => (monitor.Path,
				SKRect.Create(monitor.Rect.Left - desktopLeft, monitor.Rect.Top - desktopTop, monitor.Rect.Width, monitor.Rect.Height),
				position)).ToArray();
		var pictures = new Dictionary<string, StoredWallpaperPicture?>(StringComparer.OrdinalIgnoreCase);
		try
		{
			foreach (var (path, area, fit) in placements)
			{
				if (!pictures.TryGetValue(path, out var picture))
				{
					// Decode once at a size large enough for every monitor using this image.
					var uses = placements.Where(candidate => string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
						.Select(candidate => (candidate.Area, candidate.Fit)).ToList();
					picture = LoadWallpaperPicture(path, uses.AsReadOnly());
					pictures[path] = picture;
				}
				if (picture is null)
				{
					continue;
				}
				SKImage image = picture.Image;
				canvas.Save();
				canvas.ClipRect(area);
				if (fit == DesktopWallpaperPosition.Tile)
				{
					for (float y = area.Top; y < area.Bottom; y += (float)image.Height)
					{
						for (float x = area.Left; x < area.Right; x += (float)image.Width)
						{
							canvas.DrawImage(image, x, y, sampling, paint);
						}
					}
				}
				else
				{
					canvas.DrawImage(image, CalculateWallpaperDestination(picture.Width, picture.Height, area, fit), sampling, paint);
				}
				canvas.Restore();
			}
		}
		finally
		{
			foreach (var loadedPicture in pictures.Values)
			{
				loadedPicture?.Image.Dispose();
			}
		}
		using SKImage sharp = surface.Snapshot();
		var backdrop = BackdropBlur.Create(sharp, new SKPointI(desktopLeft, desktopTop), 0.5f, look.Sigma, look.Scale);
		SaveBlurComparison(sharp, backdrop.Image);
		return backdrop;
	}

	private static void SaveBlurComparison(SKImage sharp, SKImage blurred)
	{
		if (string.IsNullOrEmpty(_comparisonDirectory))
		{
			return;
		}
		try
		{
			Directory.CreateDirectory(_comparisonDirectory);
			(string, SKImage)[] images = new (string, SKImage)[2]
			{
				("wallpaper-glass-sharp.png", sharp),
				("wallpaper-glass-blurred.png", blurred)
			};
			foreach (var (path, image) in images)
			{
				using SKData encoded = image.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(Path.Combine(_comparisonDirectory, path), encoded.ToArray());
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			PlatformLog.Log("Wallpaper glass: not saved for comparing: " + exception.Message);
		}
	}

	private static StoredWallpaperPicture? LoadWallpaperPicture(string path, IReadOnlyList<(SKRect Area, DesktopWallpaperPosition Fit)> uses)
	{
		if (path.Length == 0)
		{
			return null;
		}
		try
		{
			if (!_decodeFullSize)
			{
				StoredWallpaperPicture? scaledPicture = TryDecodeScaledWallpaper(path, uses);
				if (scaledPicture is not null)
				{
					return scaledPicture;
				}
			}
			SKImage image = SKImage.FromEncodedData(path);
			return (image == null) ? null : new StoredWallpaperPicture(image, image.Width, image.Height);
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Wallpaper glass: " + Path.GetFileName(path) + ": " + exception.Message);
			return null;
		}
	}

	private static StoredWallpaperPicture? TryDecodeScaledWallpaper(string path, IReadOnlyList<(SKRect Area, DesktopWallpaperPosition Fit)> uses)
	{
		using SKCodec codec = SKCodec.Create(path);
		if (codec == null || codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
		{
			return null;
		}
		SKImageInfo sourceInfo = codec.Info;
		double requiredScale = uses.Max(((SKRect Area, DesktopWallpaperPosition Fit) wallpaper) =>
		{
			DesktopWallpaperPosition fit = wallpaper.Fit;
			return ((uint)fit > 1u) ? FrameTimeAnalyzer.ComputeRatio(sourceInfo.Width, sourceInfo.Height, wallpaper.Area.Width, wallpaper.Area.Height, wallpaper.Fit != DesktopWallpaperPosition.Fit) : 1.0;
		});
		int scaleBucket = FrameTimeAnalyzer.BucketFor(requiredScale);
		if (scaleBucket >= 8)
		{
			return null;
		}
		SKSizeI scaledDimensions = codec.GetScaledDimensions((float)scaleBucket / 8f);
		if (scaledDimensions.Width >= sourceInfo.Width || scaledDimensions.Height >= sourceInfo.Height || (double)scaledDimensions.Width < (double)sourceInfo.Width * requiredScale - 1.0 || (double)scaledDimensions.Height < (double)sourceInfo.Height * requiredScale - 1.0)
		{
			return null;
		}
		SKImageInfo decodedInfo = new SKImageInfo(scaledDimensions.Width, scaledDimensions.Height, SKColorType.Bgra8888, (sourceInfo.AlphaType == SKAlphaType.Opaque) ? SKAlphaType.Opaque : SKAlphaType.Premul);
		using SKBitmap bitmap = new SKBitmap();
		if (!bitmap.TryAllocPixels(decodedInfo))
		{
			return null;
		}
		if (codec.GetPixels(decodedInfo, bitmap.GetPixels()) != SKCodecResult.Success)
		{
			return null;
		}
		bitmap.SetImmutable();
		SKImage image = SKImage.FromBitmap(bitmap);
		if (image == null)
		{
			return null;
		}
		PlatformLog.Log($"Wallpaper glass: {Path.GetFileName(path)} is {sourceInfo.Width}x{sourceInfo.Height}, drawn at {requiredScale:0.000} of that: decoded at {scaledDimensions.Width}x{scaledDimensions.Height}");
		return new StoredWallpaperPicture(image, sourceInfo.Width, sourceInfo.Height);
	}

	private static SKRect CalculateWallpaperDestination(float imageWidth, float imageHeight, SKRect area, DesktopWallpaperPosition position)
	{
		switch (position)
		{
			case DesktopWallpaperPosition.Center:
				return SKRect.Create(area.MidX - imageWidth / 2f, area.MidY - imageHeight / 2f, imageWidth, imageHeight);
			case DesktopWallpaperPosition.Stretch:
				return area;
			case DesktopWallpaperPosition.Fit:
				{
					float fitScale = Math.Min(area.Width / imageWidth, area.Height / imageHeight);
					return SKRect.Create(area.MidX - imageWidth * fitScale / 2f, area.MidY - imageHeight * fitScale / 2f, imageWidth * fitScale, imageHeight * fitScale);
				}
			default:
				{
					float fillScale = Math.Max(area.Width / imageWidth, area.Height / imageHeight);
					return SKRect.Create(area.MidX - imageWidth * fillScale / 2f, area.MidY - imageHeight * fillScale / 2f, imageWidth * fillScale, imageHeight * fillScale);
				}
		}
	}
}
