using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private static SKRect GetAspectFillRect(SKImage image, SKRect bounds)
	{
		float scale = MathF.Max(bounds.Width / (float)image.Width, bounds.Height / (float)image.Height);
		float width = (float)image.Width * scale;
		float height = (float)image.Height * scale;
		float left = bounds.MidX - width / 2f;
		float top = bounds.MidY - height / 2f;
		return new SKRect(left, top, left + width, top + height);
	}

	private SKColor GetIconTint(SKImage? image, SKColor color)
	{
		if (image == null)
		{
			return color;
		}
		if (_imageTintCache.TryGetValue(image, out StrongBox<SKColor>? cachedTint))
		{
			return cachedTint.Value;
		}
		SKColor tint = color;
		try
		{
			using SKBitmap thumbnail = new SKBitmap(12, 12, SKColorType.Rgba8888, SKAlphaType.Unpremul);
			using (SKCanvas canvas = new SKCanvas(thumbnail))
			{
				canvas.Clear(SKColors.Transparent);
				canvas.DrawImage(image, new SKRect(0f, 0f, 12f, 12f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			}
			List<RgbColor> samples = new List<RgbColor>();
			for (int row = 0; row < 12; row++)
			{
				for (int column = 0; column < 12; column++)
				{
					SKColor pixel = thumbnail.GetPixel(column, row);
					if (pixel.Alpha > 160)
					{
						samples.Add(new RgbColor(pixel.Red, pixel.Green, pixel.Blue));
					}
				}
			}
			AlbumTint? albumTint = global::Glimbar.Core.Media.Lyrics.AlbumTint.FromColors(samples);
			if (albumTint.HasValue)
			{
				AlbumTint palette = albumTint.GetValueOrDefault();
				tint = new SKColor(palette.Strong.R, palette.Strong.G, palette.Strong.B);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Icon colour: " + exception.Message);
		}
		_imageTintCache.AddOrUpdate(image, new StrongBox<SKColor>(tint));
		return tint;
	}

	private void DrawCardShadow(SKCanvas canvas, SKRect bounds, float radius, float opacity, float hover)
	{
		SKPaint paint = GetGlowPaintForColor(3f + 3f * hover, SKColors.Black.WithAlpha((byte)((112f + 48f * hover) * opacity)));
		canvas.DrawRoundRect(new SKRoundRect(SKRect.Create(bounds.Left + 2f, bounds.Top + 3f + 2f * hover, bounds.Width - 4f, bounds.Height), ScaleByPanelFactor(radius)), paint);
	}
}
