using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class MusicCardArtwork : IDisposable
{
	public AlbumTint? AlbumTint { get; private set; }

	public MediaPalette? Palette { get; private set; }

	public static SKImage? CreateArtworkThumbnail(SKImage image)
	{
		try
		{
			using SKSurface thumbnailSurface = SKSurface.Create(new SKImageInfo(256, 256, SKColorType.Rgba8888, SKAlphaType.Premul));
			thumbnailSurface.Canvas.DrawImage(image, new SKRect(0f, 0f, 256f, 256f), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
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
			artwork.Palette = ExtractMediaPalette(image);
			artwork.AlbumTint = artwork.Palette is { } palette
				? global::Glimbar.Core.Media.Lyrics.AlbumTint.FromPalette(palette)
				: ExtractAlbumTint(image);
			return artwork;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Music card look: " + exception.Message);
			artwork.Dispose();
			return new MusicCardArtwork();
		}
	}

	private static MediaPalette? ExtractMediaPalette(SKImage image)
	{
		const int sampleSize = 96;
		using SKBitmap sampleBitmap = new SKBitmap(new SKImageInfo(sampleSize, sampleSize, SKColorType.Rgba8888, SKAlphaType.Premul));
		using (SKCanvas sampleCanvas = new SKCanvas(sampleBitmap))
		{
			sampleCanvas.Clear(SKColors.Transparent);
			sampleCanvas.DrawImage(image, new SKRect(0f, 0f, sampleSize, sampleSize),
				new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		}
		SKColor[] pixels = sampleBitmap.Pixels;
		List<RgbColor> colors = new List<RgbColor>(pixels.Length);
		foreach (SKColor pixel in pixels)
		{
			if (pixel.Alpha >= 128)
			{
				colors.Add(new RgbColor(pixel.Red, pixel.Green, pixel.Blue));
			}
		}
		return MediaPalette.FromColors(colors);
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

	public void Dispose()
	{
	}
}
