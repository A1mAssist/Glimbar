using System;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class MusicCardArtwork : IDisposable
{
	public const int BackdropSampleWidth = 6;

	public const int BackdropSampleHeight = 60;

	public SKImage? BlurredBackdrop { get; private set; }

	public SKImage? BrightenedBackdrop { get; private set; }

	public SKImage? GlowArtwork { get; private set; }

	public AlbumTint? AlbumTint { get; private set; }

	public const float ReferenceGlowDiameter = 260f;

	public const float ReferenceCoverWidth = 74f;

	private const float _backdropWidth = 245f;

	private const float _backdropHeight = 95f;

	private const float _glowSize = 130f;

	private const float _saturationBoost = 0.7f;

	private const float _brightnessBoost = 0.9f;

	private const float _glowScale = 1.4f;

	public static SKImage? CreateArtworkThumbnail(SKImage image)
	{
		try
		{
			using SKSurface thumbnailSurface = SKSurface.Create(new SKImageInfo(160, 160, SKColorType.Rgba8888, SKAlphaType.Premul));
			thumbnailSurface.Canvas.DrawImage(image, new SKRect(0f, 0f, 160f, 160f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			return thumbnailSurface.Snapshot();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Music card look: " + exception.Message);
			return null;
		}
	}

	public static MusicCardArtwork CreateFromArtwork(SKImage image)
	{
		var artwork = new MusicCardArtwork();
		try
		{
			artwork.BlurredBackdrop = CreateBlurredBackdrop(image);
			artwork.BrightenedBackdrop = BrightenArtwork(artwork.BlurredBackdrop);
			artwork.GlowArtwork = CreateGlowArtwork(image);
			artwork.AlbumTint = ExtractAlbumTint(image);
			return artwork;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Music card look: " + exception.Message);
			artwork.Dispose();
			return new MusicCardArtwork();
		}
	}

	private static SKImage BrightenArtwork(SKImage image)
	{
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (!image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
		{
			throw new InvalidOperationException("the streaks could not be read");
		}
		SKColor[] pixels = bitmap.Pixels;
		for (int index = 0; index < pixels.Length; index++)
		{
			SKColor pixel = pixels[index];
			pixel.ToHsl(out var hue, out var saturation, out var lightness);
			float boostedLightness = 70f + 20f * (lightness / 100f);
			pixels[index] = SKColor.FromHsl(hue, Math.Min(100f, saturation * 1.4f), boostedLightness, pixel.Alpha);
		}
		bitmap.Pixels = pixels;
		return SKImage.FromBitmap(bitmap);
	}

	private static SKImage CreateBlurredBackdrop(SKImage artwork)
	{
		using SKBitmap bitmap = new SKBitmap(6, 60, SKColorType.Rgba8888, SKAlphaType.Premul);
		using (SKCanvas sampleCanvas = new SKCanvas(bitmap))
		{
			SKRect source = new SKRect((float)artwork.Width * 0.125f, 0f, (float)artwork.Width * 0.875f, artwork.Height);
			sampleCanvas.DrawImage(artwork, source, new SKRect(0f, 0f, 6f, 60f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		}
		using SKImage sampleImage = SKImage.FromBitmap(bitmap);
		using SKSurface backdropSurface = SKSurface.Create(new SKImageInfo(245, 95, SKColorType.Rgba8888, SKAlphaType.Premul));
		using SKColorFilter colorFilter = SKColorFilter.CreateColorMatrix(BuildSaturationMatrix(1.7f, 1.05f));
		using SKImageFilter imageFilter = SKImageFilter.CreateBlur(1.5f, 1.5f, SKShaderTileMode.Clamp);
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true,
			ColorFilter = colorFilter,
			ImageFilter = imageFilter
		};
		backdropSurface.Canvas.DrawImage(sampleImage, new SKRect(0f, 0f, 245f, 95f), new SKSamplingOptions(SKFilterMode.Linear), paint);
		return backdropSurface.Snapshot();
	}

	private static SKImage CreateGlowArtwork(SKImage image)
	{
		using SKSurface glowSurface = SKSurface.Create(new SKImageInfo(130, 130, SKColorType.Rgba8888, SKAlphaType.Premul));
		SKCanvas canvas = glowSurface.Canvas;
		canvas.Clear(SKColors.Transparent);
		using SKColorFilter colorFilter = SKColorFilter.CreateColorMatrix(BuildSaturationMatrix(1.6f, 1f));
		using SKImageFilter imageFilter = SKImageFilter.CreateBlur(11f, 11f, SKShaderTileMode.Decal);
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true,
			ColorFilter = colorFilter,
			ImageFilter = imageFilter
		};
		float halfSize = 21.5f;
		canvas.Translate(65f, 65f);
		canvas.RotateDegrees(92f);
		canvas.Scale(1.35f, 1.45f);
		canvas.DrawImage(image, new SKRect(0f - halfSize, 0f - halfSize, halfSize, halfSize), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
		return glowSurface.Snapshot();
	}

	private static AlbumTint? ExtractAlbumTint(SKImage image)
	{
		using SKBitmap sampleBitmap = new SKBitmap(24, 24, SKColorType.Rgba8888, SKAlphaType.Premul);
		using (SKCanvas sampleCanvas = new SKCanvas(sampleBitmap))
		{
			sampleCanvas.DrawImage(image, new SKRect(0f, 0f, 24f, 24f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		}
		RgbColor[] colors = new RgbColor[576];
		for (int y = 0; y < 24; y++)
		{
			for (int x = 0; x < 24; x++)
			{
				SKColor pixel = sampleBitmap.GetPixel(x, y);
				colors[y * 24 + x] = new RgbColor(pixel.Red, pixel.Green, pixel.Blue);
			}
		}
		return global::Glimbar.Core.Media.Lyrics.AlbumTint.FromColors(colors);
	}

	private static float[] BuildSaturationMatrix(float saturation, float brightness)
	{
		return new float[20]
		{
			(0.2126f + 0.7874f * saturation) * brightness,
			(0.7152f - 0.7152f * saturation) * brightness,
			(0.0722f - 0.0722f * saturation) * brightness,
			0f,
			0f,
			(0.2126f - 0.2126f * saturation) * brightness,
			(0.7152f + 0.2848f * saturation) * brightness,
			(0.0722f - 0.0722f * saturation) * brightness,
			0f,
			0f,
			(0.2126f - 0.2126f * saturation) * brightness,
			(0.7152f - 0.7152f * saturation) * brightness,
			(0.0722f + 0.9278f * saturation) * brightness,
			0f,
			0f,
			0f,
			0f,
			0f,
			1f,
			0f
		};
	}

	public void Dispose()
	{
		BlurredBackdrop?.Dispose();
		BrightenedBackdrop?.Dispose();
		GlowArtwork?.Dispose();
	}
}
