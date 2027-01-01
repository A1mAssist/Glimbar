using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TrayMonochromeTests
{
	[Theory]
	[InlineData(16, 16)]
	[InlineData(20, 20)]
	[InlineData(24, 24)]
	[InlineData(32, 32)]
	[InlineData(48, 16)]
	[InlineData(16, 32)]
	public void FlatBadgesKeepTheirOuterShapeAndKnockOutContrastingDetails(int sourceSize, int pixels)
	{
		using var sizes = new TaskbarIconSizes();
		foreach (var body in new[] { new SKColor(30, 215, 96), new SKColor(40, 150, 230), SKColors.Black })
		foreach (bool whiteDetail in new[] { false, true })
		{
			if (body == SKColors.Black && !whiteDetail) continue;
			using var source = Badge(sourceSize, body, whiteDetail ? SKColors.White : SKColors.Black);
			foreach (bool dark in new[] { false, true })
			{
				var mask = sizes.Fit(source, pixels, trayMask: true, darkSurface: dark);
				using var bitmap = SKBitmap.FromImage(mask);
				Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
				Assert.True(bitmap.GetPixel(pixels / 2, pixels / 6).Alpha > 220, "The disk is part of the logo, not a removable tile.");
				Assert.True(bitmap.GetPixel(pixels / 2, (int)(pixels * .36f)).Alpha < 60, "The internal mark must remain a clear cutout.");
				Assert.Same(mask, sizes.Fit(source, pixels, trayMask: true, darkSurface: dark));
			}
		}
	}

	[Theory]
	[InlineData(16, false)]
	[InlineData(16, true)]
	[InlineData(32, false)]
	[InlineData(32, true)]
	public void RectangularBackingsStillExposeTheGlyphIncludingTransparentPadding(int pixels, bool padded)
	{
		using var bitmap = new SKBitmap(pixels, pixels);
		using (var canvas = new SKCanvas(bitmap))
		using (var paint = new SKPaint { IsAntialias = true, Color = new SKColor(20, 200, 100) })
		{
			canvas.Clear(SKColors.Transparent);
			float pad = padded ? pixels / 8f : 0;
			canvas.DrawRoundRect(SKRect.Create(pad, pad, pixels - 2 * pad, pixels - 2 * pad), pixels / 10f, pixels / 10f, paint);
			paint.Color = SKColors.White;
			canvas.DrawRect(SKRect.Create(pixels * .3f, pixels * .3f, pixels * .4f, pixels * .4f), paint);
		}
		using var source = SKImage.FromBitmap(bitmap);
		using var sizes = new TaskbarIconSizes();
		foreach (bool dark in new[] { false, true })
		{
			using var mask = SKBitmap.FromImage(sizes.Fit(source, pixels, trayMask: true, darkSurface: dark));
			Assert.Equal(255, mask.GetPixel(pixels / 2, pixels / 2).Alpha);
			Assert.Equal(0, mask.GetPixel(pixels / 2, 0).Alpha);
		}
	}

	[Fact]
	public void AntialiasedRimCountsTowardsTheBadgeBoundsEvenWhenNotOpaque()
	{
		using var original = Badge(16, new SKColor(30, 215, 96), SKColors.Black);
		using var bitmap = SKBitmap.FromImage(original);
		for (int y = 0; y < 16; y++)
		for (int x = 0; x < 16; x++)
		{
			if (x is not (0 or 15) && y is not (0 or 15)) continue;
			var c = bitmap.GetPixel(x, y);
			bitmap.SetPixel(x, y, c.WithAlpha(Math.Min(c.Alpha, (byte)128)));
		}
		using var source = SKImage.FromBitmap(bitmap);
		using var sizes = new TaskbarIconSizes();
		using var mask = SKBitmap.FromImage(sizes.Fit(source, 16, trayMask: true));
		Assert.True(mask.GetPixel(8, 2).Alpha > 220);
		Assert.Equal(bitmap.GetPixel(8, 0).Alpha, mask.GetPixel(8, 0).Alpha);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void NativeTemplatesKeepTheirAlphaIncludingHolesAndSoftEdges(bool white)
	{
		using var bitmap = new SKBitmap(16, 16);
		using (var canvas = new SKCanvas(bitmap))
		using (var paint = new SKPaint { IsAntialias = true, Color = white ? SKColors.White : SKColors.Black,
			Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f })
		{
			canvas.Clear(SKColors.Transparent);
			canvas.DrawCircle(8, 8, 5.5f, paint);
		}
		using var source = SKImage.FromBitmap(bitmap);
		using var sizes = new TaskbarIconSizes();
		foreach (bool dark in new[] { false, true })
		{
			using var mask = SKBitmap.FromImage(sizes.Fit(source, 16, trayMask: true, darkSurface: dark));
			Assert.Equal(bitmap.Pixels.Select(c => c.Alpha), mask.Pixels.Select(c => c.Alpha));
		}
	}

	private static SKImage Badge(int pixels, SKColor body, SKColor detail)
	{
		using var bitmap = new SKBitmap(pixels, pixels);
		using var canvas = new SKCanvas(bitmap);
		using var paint = new SKPaint { IsAntialias = true, Color = body };
		canvas.Clear(SKColors.Transparent);
		canvas.DrawCircle(pixels / 2f, pixels / 2f, pixels * .49f, paint);
		paint.Color = detail;
		foreach (float y in new[] { .28f, .54f })
			canvas.DrawRect(SKRect.Create(pixels * .25f, pixels * y, pixels * .5f, pixels * .16f), paint);
		return SKImage.FromBitmap(bitmap);
	}
}
