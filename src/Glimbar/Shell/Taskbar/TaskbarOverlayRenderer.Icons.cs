using System;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	public sealed record FittedIcon
	{
		public int Pixels { get; set; }
		public SKImage Image { get; set; }

		public FittedIcon(int pixels, SKImage image)
		{
			Pixels = pixels;
			Image = image;
		}

		public void Deconstruct(out int pixels, out SKImage image)
		{
			pixels = Pixels;
			image = Image;
		}
	}

	private static readonly ConditionalWeakTable<SKImage, FittedIcon> FittedIcons = new();
	private static readonly ConditionalWeakTable<SKImage, object> IconTintDecisions = new();
	private static readonly object TintIcon = new();
	private static readonly object KeepOriginalColor = new();
	private SKPaint? _lightTrayPaint;

	private GlimbarIcon TrayChevron => Edge switch
	{
		IslandSide.Left => GlimbarIcon.ChevronRight,
		IslandSide.Right => GlimbarIcon.ChevronLeft,
		IslandSide.Top => GlimbarIcon.ChevronDown,
		_ => GlimbarIcon.ChevronUp
	};

	private void DrawIconImage(SKCanvas canvas, SKImage image, SKRect bounds)
	{
		bool nativeSize = Math.Abs(image.Width - bounds.Width * _renderScale) < 0.5f
			&& Math.Abs(image.Height - bounds.Height * _renderScale) < 0.5f;
		var sampling = nativeSize ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.Mitchell);
		canvas.DrawImage(image, bounds, sampling, _iconPaint);
	}

	private void DrawTrayIcon(SKCanvas canvas, SKRect slot, TrayIconState tray)
	{
		SKRect bounds = SnapIconBounds(SKRect.Create(slot.MidX - 8f, slot.MidY - 8f, 16f, 16f));
		if (tray.Icon is not { } icon)
		{
			// A tray icon whose bitmap could not be read leaves its slot empty.
			return;
		}
		if (s_lightSurface && ShouldTintOnLightSurface(icon))
		{
			if (_lightTrayPaint == null)
			{
				using var tint = SKColorFilter.CreateBlendMode(PrimaryColor, SKBlendMode.SrcIn);
				_lightTrayPaint = new SKPaint { ColorFilter = tint };
			}
			canvas.DrawImage(icon, bounds, new SKSamplingOptions(SKCubicResampler.Mitchell), _lightTrayPaint);
			return;
		}
		int pixels = (int)MathF.Round(bounds.Width * _renderScale);
		DrawIconImage(canvas, GetFittedTrayIcon(icon, pixels), bounds);
	}

	internal static SKImage GetFittedTrayIcon(SKImage icon, int pixels)
	{
		if (pixels <= 0 || (icon.Width == pixels && icon.Height == pixels))
		{
			return icon;
		}
		if (FittedIcons.TryGetValue(icon, out var cached) && cached.Pixels == pixels)
		{
			return cached.Image;
		}
		SKImage fitted = FitTrayIcon(icon, pixels) ?? icon;
		FittedIcons.AddOrUpdate(icon, new FittedIcon(pixels, fitted));
		return fitted;
	}

	private static SKImage? FitTrayIcon(SKImage icon, int pixels)
	{
		using SKBitmap source = SKBitmap.FromImage(icon);
		if (source == null)
		{
			return null;
		}
		SKBitmap current = source.Copy();
		try
		{
			if (current.Width < pixels)
			{
				// Enlarge by a whole number first to preserve the edges of small tray glyphs.
				int factor = (int)Math.Ceiling((double)pixels / current.Width);
				current = ResizeAndRelease(current, current.Width * factor, current.Height * factor, new SKSamplingOptions(SKFilterMode.Nearest));
				current = ResizeAndRelease(current, pixels, pixels, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			}
			else
			{
				while (current.Width / 2 >= pixels)
				{
					current = ResizeAndRelease(current, current.Width / 2, current.Height / 2, new SKSamplingOptions(SKFilterMode.Linear));
				}
				if (current.Width != pixels)
				{
					current = ResizeAndRelease(current, pixels, pixels, new SKSamplingOptions(SKCubicResampler.Mitchell));
				}
			}
			return SKImage.FromBitmap(current);
		}
		finally
		{
			current.Dispose();
		}
	}

	private static SKBitmap ResizeAndRelease(SKBitmap source, int width, int height, SKSamplingOptions sampling)
	{
		var resized = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		try
		{
			using var image = SKImage.FromBitmap(source);
			using var canvas = new SKCanvas(resized);
			canvas.Clear(SKColors.Transparent);
			canvas.DrawImage(image, new SKRect(0f, 0f, width, height), sampling);
		}
		catch
		{
			resized.Dispose();
			throw;
		}
		source.Dispose();
		return resized;
	}

	internal static bool ShouldTintOnLightSurface(SKImage icon)
	{
		if (IconTintDecisions.TryGetValue(icon, out var decision))
		{
			return decision == TintIcon;
		}
		bool tint = false;
		try
		{
			using SKBitmap bitmap = SKBitmap.FromImage(icon);
			tint = bitmap != null && IsBrightNeutralIcon(bitmap);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: a tray icon could not be read: " + exception.Message);
		}
		IconTintDecisions.AddOrUpdate(icon, tint ? TintIcon : KeepOriginalColor);
		return tint;
	}

	private static bool IsBrightNeutralIcon(SKBitmap bitmap)
	{
		int visiblePixels = 0;
		int brightNeutralPixels = 0;
		for (int y = 0; y < bitmap.Height; y++)
		{
			for (int x = 0; x < bitmap.Width; x++)
			{
				SKColor pixel = bitmap.GetPixel(x, y);
				if (pixel.Alpha < 96)
				{
					continue;
				}
				visiblePixels++;
				byte brightest = Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue));
				byte darkest = Math.Min(pixel.Red, Math.Min(pixel.Green, pixel.Blue));
				if (darkest > 176 && brightest - darkest < 48)
				{
					brightNeutralPixels++;
				}
			}
		}
		return visiblePixels > 4 && brightNeutralPixels >= visiblePixels * 0.85;
	}
}
