using Glimbar.Windowing;
using SkiaSharp;
using System.IO;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

public sealed class PreviewArtworkTests
{
	[Fact]
	public void FirstPreviewTrackUsesEmbeddedHighResolutionAlbumCover()
	{
		using SKImage? cover = IslandSurfaceHost.CreatePreviewCover(0);

		Assert.NotNull(cover);
		Assert.Equal(1024, cover.Width);
		Assert.Equal(1024, cover.Height);
		using SKBitmap bitmap = SKBitmap.FromImage(cover);
		SavePreview(bitmap, "preview-passionfruit-cover.png");
	}

	[Fact]
	public void PreviewBackdropCropsTheCurrentWallpaperFromTheTopCentre()
	{
		string path = Path.Combine(Path.GetTempPath(), $"glimbar-preview-wallpaper-{Guid.NewGuid():N}.png");
		try
		{
			using (var source = new SKBitmap(400, 400, SKColorType.Bgra8888, SKAlphaType.Premul))
			{
				using var canvas = new SKCanvas(source);
				using var paint = new SKPaint { Color = new SKColor(35, 170, 86) };
				canvas.DrawRect(0, 0, 400, 200, paint);
				paint.Color = new SKColor(180, 40, 40);
				canvas.DrawRect(0, 200, 400, 200, paint);
				using SKImage sourceImage = SKImage.FromBitmap(source);
				using SKData encoded = sourceImage.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(path, encoded.ToArray());
			}

			using SKImage? backdrop = IslandSurfaceHost.CreatePreviewBackdrop(200, 100, path);

			Assert.NotNull(backdrop);
			Assert.Equal(200, backdrop.Width);
			Assert.Equal(100, backdrop.Height);
			using SKBitmap bitmap = SKBitmap.FromImage(backdrop);
			SKColor top = bitmap.GetPixel(100, 25);
			SKColor bottom = bitmap.GetPixel(100, 95);
			Assert.True(top.Green > top.Red && top.Green > top.Blue, $"Expected the top green half, got {top}.");
			Assert.True(bottom.Green > bottom.Red, $"Expected the footer scrim to preserve the wallpaper hue, got {bottom}.");
			Assert.True(bottom.Green < top.Green, "The footer scrim should darken the bottom edge.");
		}
		finally
		{
			File.Delete(path);
		}
	}
}
