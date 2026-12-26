using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class LightGarlandPainterTests
{
	[Fact]
	public void ChangingDpiOrClosingOneScreenKeepsTheOtherAtlasUsable()
	{
		using var first = new LightGarlandPainter.BulbAtlas();
		using var second = new LightGarlandPainter.BulbAtlas();
		using SKBitmap bitmap = new(320, 96, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKCanvas canvas = new(bitmap);
		SKPoint[] anchors = [new(12f, 16f), new(148f, 16f)];
		var bulbs = LightGarlandPainter.LayoutBulbs(anchors, 4f, 2);
		byte[] Draw(LightGarlandPainter.BulbAtlas atlas, float scale, float time)
		{
			canvas.ResetMatrix();
			canvas.Scale(scale);
			canvas.Clear(SKColors.Transparent);
			atlas.Draw(canvas, bulbs, [0f, 15f], anchors, time);
			return bitmap.Bytes;
		}

		byte[] expected = Draw(first, 1.5f, 0f);
		Assert.Equal(expected, Draw(second, 1.5f, 0f));
		Draw(first, 2f, 1f);
		Assert.Equal(expected, Draw(second, 1.5f, 0f));
		Draw(first, 1.5f, 1f);
		first.Dispose();
		Assert.Equal(expected, Draw(second, 1.5f, 0f));
	}

	[Fact]
	public void AtlasFollowsMovingBulbsAndKeepsEveryLightLevel()
	{
		using var atlas = new LightGarlandPainter.BulbAtlas();
		using SKBitmap bitmap = new(240, 96, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKCanvas canvas = new(bitmap);
		canvas.Scale(1.5f);
		SKPoint[] anchors = [new(12f, 16f), new(148f, 16f)];
		List<LightGarlandPainter.BulbPlace> bulbs = [];
		LightGarlandPainter.LayoutBulbs(anchors, 4f, 2, bulbs);
		float[] angles = [0f, 15f];
		int previousGlow = 0;
		for (int step = 40; step <= 63; step++)
		{
			float time = MathF.Asin((Math.Max(0.64f, step / 63f) - 0.82f) / 0.18f) / 2.1f;
			canvas.Clear(SKColors.Transparent);
			atlas.Draw(canvas, bulbs, angles, anchors, time);
			// One 8-bit sample can round two levels to the same alpha; integrate the glow beside the red bulb.
			int glow = 0;
			for (int y = 24; y < 44; y++)
				for (int x = 72; x < 84; x++)
					glow += bitmap.GetPixel(x, y).Alpha;
			Assert.True(glow > previousGlow);
			previousGlow = glow;
		}
		Assert.True(bitmap.GetPixel(69, 34).Red > bitmap.GetPixel(69, 34).Green);
		Assert.True(bitmap.GetPixel(15, 26).Alpha > 0);
		Assert.True(bitmap.GetPixel(225, 26).Alpha > 0);

		anchors[0].Y += 24f;
		anchors[1].Y += 24f;
		LightGarlandPainter.LayoutBulbs(anchors, 4f, 2, bulbs);
		canvas.Clear(SKColors.Transparent);
		atlas.Draw(canvas, bulbs, angles, anchors, 0f);
		Assert.Equal(2, bulbs.Count);
		Assert.Equal(0, bitmap.GetPixel(69, 34).Alpha);
		Assert.True(bitmap.GetPixel(69, 70).Alpha > 200);
	}

	[Theory]
	[InlineData(1f, 255, 144, 176)]
	[InlineData(0.5f, 127, 36, 44)]
	public void HollyGradientsKeepTheOriginalLeafAndBerryOpacity(float opacity, int fade, int afterVein, int afterHighlight)
	{
		using SKBitmap bitmap = new(160, 160, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKCanvas canvas = new(bitmap);
		canvas.Clear(SKColors.Transparent);
		LightGarlandPainter.DrawHolly(canvas, new SKPoint(80f, 80f), 100f, 0f, false, opacity);
		// Sample inside each gradient, away from the veins, highlights and overlapping edges.
		Assert.Equal(fade, bitmap.GetPixel(110, 57).Alpha);
		Assert.Equal(afterVein, bitmap.GetPixel(50, 57).Alpha);
		Assert.Equal(afterVein, bitmap.GetPixel(70, 94).Alpha);
		Assert.Equal(afterHighlight, bitmap.GetPixel(92, 95).Alpha);
		Assert.Equal(afterHighlight, bitmap.GetPixel(81, 59).Alpha);
	}

	[Fact]
	public void ResizingSnowInvalidatesOldContoursGradientsAndSnapshots()
	{
		using var snow = new LightGarlandPainter.SnowDriftGeometry(seed: 3);
		using var corners = new LightGarlandPainter.CornerSnowBankGeometry();
		using SKBitmap bitmap = new(480, 200, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKCanvas canvas = new(bitmap);
		canvas.Scale(1.5f);
		SKRect wide = SKRect.Create(8.5f, 6f, 300.25f, 110f);
		foreach (SKRect bounds in new[] { wide, SKRect.Create(84f, 3f, 120f, 39f), SKRect.Create(31f, 9f, 240f, 90f), wide })
		{
			float radius = MathF.Min(25f, bounds.Height / 2f);
			Assert.True(snow.UpdateIslandTop(bounds, radius));
			Assert.True(corners.Update(bounds, radius, 8f, 64f));
			canvas.Clear(SKColors.Transparent);
			snow.Draw(canvas, 1f);
			corners.Draw(canvas, 0.75f);
			byte[] resized = bitmap.Bytes;

			canvas.Clear(SKColors.Transparent);
			using var fresh = LightGarlandPainter.CreateSnowDriftGeometry(bounds.Left + 1f, bounds.Right - 1f,
				x => LightGarlandPainter.GetTopEdgeY(bounds, radius, x), MathF.Min(5f, bounds.Top - 0.5f), 3);
			fresh.Draw(canvas, 1f);
			LightGarlandPainter.DrawCornerSnowBanks(canvas, bounds, radius, 8f, 64f, 0.75f);
			Assert.Equal(bitmap.Bytes, resized);
			Assert.False(snow.UpdateIslandTop(bounds, radius));
			Assert.False(corners.Update(bounds, radius, 8f, 64f));
		}
	}

	[Fact]
	public void SnowMatchesWhenSwitchingFromMovingGeometryToSnapshot()
	{
		using var snow = LightGarlandPainter.CreateSnowDriftGeometry(12.25f, 207.75f, _ => 16f, 5f, 3);
		using SKBitmap bitmap = new(224, 48, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKCanvas canvas = new(bitmap);
		canvas.Clear(SKColors.Transparent);
		snow.Draw(canvas, 1f, allowSnapshot: false);
		byte[] moving = bitmap.Bytes;
		Assert.True(bitmap.GetPixel(100, 15).Alpha > 200);
		// Seed 3 leaves a flat run around x=100 and a pronounced overhang around x=127.
		Assert.InRange((int)bitmap.GetPixel(100, 18).Alpha, 1, 85);
		Assert.Equal(255, bitmap.GetPixel(127, 18).Alpha);
		Assert.Equal(0, bitmap.GetPixel(100, 36).Alpha);

		canvas.Clear(SKColors.Transparent);
		snow.Draw(canvas, 1f);
		Assert.Equal(moving, bitmap.Bytes);
	}
}
