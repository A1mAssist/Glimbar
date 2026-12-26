using Glimbar.Platform.Graphics;
using SkiaSharp;
using Xunit;
using Cache = Glimbar.Platform.Graphics.GlassLensRenderer.Cache;
using Geometry = Glimbar.Platform.Graphics.GlassLensRenderer.GlassCardGeometry;

namespace Glimbar.Rendering.Tests;

public sealed class GlassLensRendererTests
{
	private static Geometry Card(int width, int height = 10) => new(SKRect.Create(width, height), 0, 13, 1, SKRect.Empty);

	private static GlassLensRenderer Touch(Cache cache, int width)
	{
		var lens = cache.Rent(Card(width));
		Assert.NotNull(lens);
		cache.Return(lens, reusable: true);
		return lens;
	}

	[Fact]
	public void ResizingEvictsOnlyTheColdestLensesNeededToFitTheByteBudget()
	{
		// Square corners, no flat core: 8 B of pixels + 4 B offset + 28 B floats + 60 B samples per pixel.
		var cache = new Cache(42_000);
		var hot = Touch(cache, 20);
		var cold = Touch(cache, 21);
		Assert.Same(hot, Touch(cache, 20));
		var resized = Touch(cache, 22);
		Assert.Same(hot, Touch(cache, 20));
		Assert.Same(resized, Touch(cache, 22));
		Assert.NotSame(cold, Touch(cache, 21));
		cache.Expire(long.MaxValue);
	}

	[Fact]
	public void NinthSmallGeometryDoesNotFlushTheWholeCache()
	{
		var cache = new Cache(1_000_000);
		var oldest = Touch(cache, 10);
		var next = Touch(cache, 11);
		for (int width = 12; width <= 18; width++) Touch(cache, width);
		cache.Expire(Environment.TickCount64);
		Assert.Same(next, Touch(cache, 11));
		Assert.NotSame(oldest, Touch(cache, 10));
		cache.Expire(long.MaxValue);
	}

	[Fact]
	public void OversizeMissPreservesCachedLensAndFlatCoreReducesSampleCost()
	{
		var cache = new Cache(20_000);
		var hot = Touch(cache, 20);
		Assert.Null(cache.Rent(Card(8192, 8192)));
		Assert.Null(cache.Rent(Card(21)));
		Assert.Same(hot, Touch(cache, 20));
		var lens = cache.Rent(Card(25) with { Flat = SKRect.Create(3, 2, 10, 6) });
		Assert.NotNull(lens);
		cache.Return(lens, reusable: false);
		Touch(cache, 20);
		cache.Expire(long.MaxValue);
	}

	[Fact]
	public void ActiveLensSurvivesNestedDrawAndIdleExpiryWithoutChangingPixels()
	{
		var cache = new Cache(40_000);
		var geometry = Card(20) with { Radius = 4f };
		using var source = new SKBitmap(20, 10);
		source.Erase(SKColors.Coral);
		using var image = SKImage.FromBitmap(source);
		var backdrop = new GlassBackdrop(image, default, 0.5f);
		using var target = new SKBitmap(20, 10);
		using var canvas = new SKCanvas(target);
		byte[] Draw(GlassLensRenderer lens)
		{
			canvas.Clear(SKColors.Transparent);
			Assert.True(lens.TryDraw(canvas, backdrop, default, SKColors.Black, 0.3f));
			Assert.Equal(255, target.GetPixel(10, 5).Alpha);
			return target.Bytes;
		}

		var active = cache.Rent(geometry);
		Assert.NotNull(active);
		var expected = Draw(active);
		var nested = cache.Rent(geometry);
		Assert.NotNull(nested);
		Assert.NotSame(active, nested);
		Assert.Null(cache.Rent(geometry));
		cache.Return(nested, reusable: true);
		cache.Expire(long.MaxValue);
		Assert.Equal(expected, Draw(active));
		cache.Return(active, reusable: true);
		cache.Expire(long.MaxValue);
		var recreated = cache.Rent(geometry);
		Assert.NotNull(recreated);
		Assert.NotSame(active, recreated);
		Assert.Equal(expected, Draw(recreated));
		cache.Return(recreated, reusable: false);
	}
}
