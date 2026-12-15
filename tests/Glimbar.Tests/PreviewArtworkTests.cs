using Glimbar.Windowing;
using SkiaSharp;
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
}
