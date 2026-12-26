using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class RevealRenderingTests
{
	[Fact]
	public void MovingGlassKeepsGeometryLiveAndRestoresTheMaterialAfterAnAttachedPane()
	{
		using var bitmap = new SKBitmap(160, 96);
		using var canvas = new SKCanvas(bitmap);
		using var paint = new SKPaint();
		byte[] Draw(SKRect bounds, IslandSide side, float scale, float flare, float rim)
		{
			using var glass = LiquidGlassShader.CreateNativeGlassShader(bounds, 18, scale, SKColors.Blue, 0.3f,
				flare, bounds.Left, side, rim);
			Assert.NotNull(glass);
			canvas.Clear(SKColors.Transparent);
			paint.Shader = glass;
			canvas.DrawPaint(paint);
			return bitmap.Bytes;
		}
		var compact = SKRect.Create(12, 4, 136, 32);
		var expanded = SKRect.Create(12, 4, 136, 80);
		var initial = Draw(compact, IslandSide.Top, 1, 0, 1);
		Assert.NotEqual(initial, Draw(expanded, IslandSide.Top, 1, 0, 1));
		var attached = Draw(expanded, IslandSide.Left, 1.5f, 12, 0.5f);
		Assert.NotEqual(attached, Draw(expanded, IslandSide.Left, 1.5f, 12, 1));
		Assert.Equal(initial, Draw(compact, IslandSide.Top, 1, 0, 1));
	}

	[Fact]
	public void ReusedGarlandBatchesDoNotLeaveBulbsAtPreviousPositions()
	{
		using var atlas = new LightGarlandPainter.BulbAtlas();
		using var bitmap = new SKBitmap(400, 112);
		using var canvas = new SKCanvas(bitmap);
		using var wire = new SKPath();
		byte[] Draw(SKPoint[] anchors, float scale, float t)
		{
			canvas.ResetMatrix();
			canvas.Scale(scale);
			canvas.Clear(SKColors.Transparent);
			LightGarlandPainter.UpdateWirePath(wire, anchors, 4.2f);
			LightGarlandPainter.DrawWire(canvas, wire, 0.9f, 1f);
			var bulbs = LightGarlandPainter.LayoutBulbs(anchors, 4.2f, 2);
			atlas.Draw(canvas, bulbs, new float[bulbs.Count], anchors, t);
			return bitmap.Bytes;
		}
		SKPoint[] small = [new(16, 15), new(80, 15)];
		var first = Draw(small, 1.5f, 1f);
		Draw([new(20, 30), new(80, 30), new(160, 30)], 2f, 2f);
		Draw([new(32, 22), new(96, 22)], 1.5f, 3f);
		Assert.Equal(first, Draw(small, 1.5f, 1f));
	}
}
