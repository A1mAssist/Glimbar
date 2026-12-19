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
		if ((uint)index >= (uint)PreviewTracks.Length)
		{
			return null;
		}
		// Official Apple Music album artwork, 1024x1024.
		using Stream? stream = typeof(IslandSurfaceHost).Assembly.GetManifestResourceStream(PreviewTracks[index].CoverResource);
		if (stream == null)
		{
			return null;
		}
		using SKData data = SKData.Create(stream);
		return SKImage.FromEncodedData(data);
	}

	internal static SKImage? CreatePreviewCoverThumbnail(int index)
	{
		const int coverSize = 256;
		if ((uint)index >= (uint)PreviewTracks.Length)
		{
			return null;
		}
		try
		{
			using Stream? stream = typeof(IslandSurfaceHost).Assembly.GetManifestResourceStream(PreviewTracks[index].CoverResource);
			if (stream == null)
			{
				return null;
			}
			using SKData data = SKData.Create(stream);
			using SKCodec? codec = SKCodec.Create(data);
			if (codec == null)
			{
				return null;
			}
			SKImageInfo sourceInfo = codec.Info;
			if (sourceInfo.Width <= 0 || sourceInfo.Height <= 0)
			{
				return null;
			}
			float decodeScale = MathF.Min(1f, (float)coverSize / MathF.Min(sourceInfo.Width, sourceInfo.Height));
			SKSizeI decodedSize = decodeScale < 0.999f
				? codec.GetScaledDimensions(decodeScale)
				: new SKSizeI(sourceInfo.Width, sourceInfo.Height);
			if (decodedSize.Width <= 0 || decodedSize.Height <= 0)
			{
				return null;
			}
			SKImageInfo decodedInfo = new(decodedSize.Width, decodedSize.Height,
				SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKBitmap bitmap = new();
			if (!bitmap.TryAllocPixels(decodedInfo) ||
				codec.GetPixels(decodedInfo, bitmap.GetPixels()) != SKCodecResult.Success)
			{
				return null;
			}
			bitmap.SetImmutable();
			using SKImage? decoded = SKImage.FromBitmap(bitmap);
			using SKSurface? surface = SKSurface.Create(new SKImageInfo(coverSize, coverSize,
				SKColorType.Bgra8888, SKAlphaType.Premul));
			if (decoded == null || surface == null)
			{
				return null;
			}
			surface.Canvas.Clear(SKColors.Transparent);
			float fillScale = MathF.Max((float)coverSize / decoded.Width, (float)coverSize / decoded.Height);
			float drawWidth = decoded.Width * fillScale;
			float drawHeight = decoded.Height * fillScale;
			surface.Canvas.DrawImage(decoded,
				SKRect.Create((coverSize - drawWidth) * 0.5f, (coverSize - drawHeight) * 0.5f, drawWidth, drawHeight),
				new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			return surface.Snapshot();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Preview cover: " + exception.Message);
			return null;
		}
	}
}
