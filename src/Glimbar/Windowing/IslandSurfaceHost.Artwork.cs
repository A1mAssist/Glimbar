using System;
using System.IO;
using Glimbar.App;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class IslandSurfaceHost
{
	private static readonly string TranscodedWallpaperPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"Microsoft", "Windows", "Themes", "TranscodedWallpaper");

	internal static SKImage? CreatePreviewBackdrop(int width, int height, string? wallpaperPath = null, float dpiScale = 1f)
	{
		if (width <= 0 || height <= 0)
		{
			return null;
		}
		using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(new SKColor(16, 16, 20));
		if (!DrawPreviewWallpaper(canvas, width, height, wallpaperPath ?? TranscodedWallpaperPath))
		{
			DrawNeutralPreviewBackdrop(canvas, width, height);
		}
		DrawPreviewFooterScrim(canvas, width, height, dpiScale);
		return surface.Snapshot();
	}

	private static bool DrawPreviewWallpaper(SKCanvas canvas, int width, int height, string path)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
		{
			return false;
		}
		try
		{
			using SKCodec? codec = SKCodec.Create(path);
			if (codec == null)
			{
				return false;
			}
			SKImageInfo sourceInfo = codec.Info;
			if (sourceInfo.Width <= 0 || sourceInfo.Height <= 0)
			{
				return false;
			}
			float fillScale = MathF.Max((float)width / sourceInfo.Width, (float)height / sourceInfo.Height);
			float decodeScale = MathF.Min(1f, fillScale);
			SKSizeI decodedSize = decodeScale < 0.999f
				? codec.GetScaledDimensions(decodeScale)
				: new SKSizeI(sourceInfo.Width, sourceInfo.Height);
			if (decodedSize.Width <= 0 || decodedSize.Height <= 0)
			{
				return false;
			}
			SKImageInfo decodedInfo = new(decodedSize.Width, decodedSize.Height,
				SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKBitmap bitmap = new();
			if (!bitmap.TryAllocPixels(decodedInfo) ||
				codec.GetPixels(decodedInfo, bitmap.GetPixels()) != SKCodecResult.Success)
			{
				return false;
			}
			bitmap.SetImmutable();
			using SKImage? wallpaper = SKImage.FromBitmap(bitmap);
			if (wallpaper == null)
			{
				return false;
			}
			float drawWidth = sourceInfo.Width * fillScale;
			float drawHeight = sourceInfo.Height * fillScale;
			canvas.DrawImage(wallpaper,
				SKRect.Create((width - drawWidth) * 0.5f, 0f, drawWidth, drawHeight),
				new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Preview wallpaper: " + exception.Message);
			return false;
		}
	}

	private static void DrawNeutralPreviewBackdrop(SKCanvas canvas, int width, int height)
	{
		using var paint = new SKPaint { IsAntialias = true };
		using (var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
			[new SKColor(38, 35, 48), new SKColor(15, 15, 19)], SKShaderTileMode.Clamp))
		{
			paint.Shader = gradient;
			canvas.DrawRect(0, 0, width, height, paint);
		}
		using (var violetGlow = SKShader.CreateRadialGradient(new SKPoint(width * 0.82f, 0), width * 0.6f,
			[new SKColor(127, 82, 159, 92), new SKColor(127, 82, 159, 0)], SKShaderTileMode.Clamp))
		{
			paint.Shader = violetGlow;
			canvas.DrawRect(0, 0, width, height, paint);
		}
	}

	private static void DrawPreviewFooterScrim(SKCanvas canvas, int width, int height, float dpiScale)
	{
		float top = MathF.Max(0f, height - 72f * dpiScale);
		if (top >= height)
		{
			return;
		}
		using var fade = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, height),
			[new SKColor(0, 0, 0, 0), new SKColor(0, 0, 0, 150)], SKShaderTileMode.Clamp);
		using var paint = new SKPaint { Shader = fade };
		canvas.DrawRect(0, top, width, height - top, paint);
	}

	internal static float EstimatePreviewLuminance(SKImage image)
	{
		using SKPixmap? pixmap = image.PeekPixels();
		if (pixmap == null)
		{
			return 0.12f;
		}
		int stepX = Math.Max(1, image.Width / 16);
		int stepY = Math.Max(1, image.Height / 16);
		double sum = 0.0;
		int count = 0;
		for (int y = stepY / 2; y < image.Height; y += stepY)
		{
			for (int x = stepX / 2; x < image.Width; x += stepX)
			{
				SKColor color = pixmap.GetPixelColor(x, y);
				sum += (0.2126 * color.Red + 0.7152 * color.Green + 0.0722 * color.Blue) / 255.0;
				count++;
			}
		}
		return count == 0 ? 0.12f : (float)(sum / count);
	}

	internal static SKImage? CreatePreviewCover(int index)
	{
		if (index == 0)
		{
			// Passionfruit (Drake, More Life). Official Apple Music artwork, 1024x1024.
			using Stream? stream = typeof(IslandSurfaceHost).Assembly.GetManifestResourceStream("Glimbar.Assets.preview.passionfruit.jpg");
			if (stream == null)
			{
				return null;
			}
			using SKData data = SKData.Create(stream);
			return SKImage.FromEncodedData(data);
		}
		using var surface = SKSurface.Create(new SKImageInfo(240, 240, SKColorType.Rgba8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		using var paint = new SKPaint { IsAntialias = true };
		switch (index)
		{
			case 1:
				DrawWaves(surface.Canvas, paint);
				break;
			default:
				DrawFlowers(surface.Canvas, paint);
				break;
		}
		return surface.Snapshot();
	}

	private static void DrawWaves(SKCanvas canvas, SKPaint paint)
	{
		using var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(240, 240),
			[new SKColor(11, 61, 145), new SKColor(0, 180, 216)], SKShaderTileMode.Clamp);
		paint.Shader = gradient;
		canvas.DrawRect(0, 0, 240, 240, paint);
		paint.Shader = null;
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = 6f;
		using var builder = new SKPathBuilder();
		for (int row = 0; row < 7; row++)
		{
			float baseline = 60 + row * 26;
			builder.MoveTo(0, baseline + MathF.Sin(row) * 9f);
			for (int x = 8; x <= 240; x += 8)
			{
				builder.LineTo(x, baseline + MathF.Sin(x / 22f + row) * 9f);
			}
			using var wave = builder.Detach();
			paint.Color = new SKColor(202, 240, 248, (byte)(255f * (0.25f + row * 0.1f)));
			canvas.DrawPath(wave, paint);
		}
		paint.Style = SKPaintStyle.Fill;
		paint.Color = new SKColor(255, 255, 255, 208);
		canvas.DrawCircle(178, 52, 18, paint);
	}

	private static void DrawFlowers(SKCanvas canvas, SKPaint paint)
	{
		var background = new SKColor(18, 53, 36);
		canvas.Clear(background);
		(float X, float Y, SKColor Color)[] flowers =
		[
			(70, 80, new SKColor(181, 228, 140)),
			(160, 70, new SKColor(255, 230, 109)),
			(120, 160, new SKColor(82, 183, 136)),
			(190, 175, new SKColor(217, 237, 146)),
			(50, 185, new SKColor(118, 200, 147))
		];
		foreach (var (x, y, color) in flowers)
		{
			paint.Color = color;
			for (int petal = 0; petal < 6; petal++)
			{
				canvas.Save();
				canvas.Translate(x + MathF.Cos(petal) * 18f, y + MathF.Sin(petal) * 18f);
				canvas.RotateRadians(petal);
				canvas.DrawOval(0, 0, 20, 10, paint);
				canvas.Restore();
			}
			paint.Color = background;
			canvas.DrawCircle(x, y, 9, paint);
		}
	}
}
