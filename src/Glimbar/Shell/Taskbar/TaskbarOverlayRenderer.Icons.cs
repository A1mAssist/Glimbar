using System;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private TaskbarIconSizes? _ownedIconSizes;
	internal TaskbarIconSizes? SharedIconSizes { get; set; }
	internal TaskbarIconSizes IconSizes => SharedIconSizes ?? (_ownedIconSizes ??= new());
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

	private void DrawTrayIcon(SKCanvas canvas, SKRect slot, TrayIconState tray, float magnification = 1f)
	{
		float size = 16f * MathF.Max(1f, magnification);
		SKRect bounds = SnapIconBounds(SKRect.Create(slot.MidX - size / 2f, slot.MidY - size / 2f, size, size));
		if (tray.Icon is not { } icon)
		{
			// A tray icon whose bitmap could not be read leaves its slot empty.
			return;
		}
		int pixels = (int)MathF.Round(bounds.Width * _renderScale);
		if (Edge == IslandSide.Top && MenuSettings?.MenuBarMonochromeTray != false)
		{
			var mask = IconSizes.Fit(icon, pixels, trayMask: true, darkSurface: !_lightSurface);
			canvas.DrawImage(mask, bounds, new SKSamplingOptions(SKFilterMode.Nearest), Fill(StatusColor));
			return;
		}
		if (_lightSurface && ShouldTintOnLightSurface(icon))
		{
			if (_lightTrayPaint == null)
			{
				using var tint = SKColorFilter.CreateBlendMode(PrimaryColor, SKBlendMode.SrcIn);
				_lightTrayPaint = new SKPaint { ColorFilter = tint };
			}
			canvas.DrawImage(icon, bounds, new SKSamplingOptions(SKCubicResampler.Mitchell), _lightTrayPaint);
			return;
		}
		DrawIconImage(canvas, IconSizes.Fit(icon, pixels), bounds);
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
