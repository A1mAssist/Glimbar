using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

[CollectionDefinition(nameof(NativeGlassTintTests), DisableParallelization = true)]
public sealed class GlassSliderCollection { }

[Collection(nameof(NativeGlassTintTests))]
public sealed class NativeGlassTintTests
{
	[Theory]
	[InlineData(0, 0.28f, 0.55f, 1f, 0.7f)]
	[InlineData(50, 0.40f, 2.2f, 1f, 1f)]
	[InlineData(100, 0.52f, 8.8f, 0.25f, 1f)]
	public void NativeTintHasItsOwnRampWithoutChangingCapture(int percent, float opacity, float sigma, float scale, float tint)
	{
		Assert.Equal(opacity, VolumeBlurMapper.GetNativeTintOpacity(percent), 5);
		Assert.Equal(new GlassBlurLook(sigma, scale, tint), VolumeBlurMapper.ComputeGlassBlurLook(percent, 2.2f));
	}

	[Fact]
	public void SliderChangesBothTheShaderAndItsRestingSnapshot()
	{
		using var bitmap = new SKBitmap(360, 140);
		using var canvas = new SKCanvas(bitmap);
		using var cache = new NativeGlassSurfaceCache();
		var bounds = SKRect.Create(bitmap.Width, bitmap.Height);
		var colour = ThemePalette.Resolve("glass", "blue").Pill;
		byte Draw(NativeGlassSurfaceCache source)
		{
			canvas.Clear(SKColors.Transparent);
			Assert.True(source.TryDraw(canvas, null, bounds, 32, bounds, 32, 1, colour, 0, 0, IslandSide.Top, 1));
			Assert.True(bitmap.GetPixel(180, 0).Alpha < 255);
			return bitmap.GetPixel(180, 70).Alpha;
		}

		byte SetAndDraw(int percent)
		{
			DisplayColorFilter.SetGlassBlurPercent(percent);
			using var fresh = new NativeGlassSurfaceCache();
			byte expected = Draw(fresh);
			Assert.Equal(expected, Draw(cache)); // direct
			Assert.Equal(expected, Draw(cache)); // snapshot
			Assert.Equal(expected, Draw(cache)); // reuse
			return expected;
		}

		int previous = DisplayColorFilter.GlassBlurPercent;
		try
		{
			byte normal = SetAndDraw(50);
			Assert.True(SetAndDraw(0) < normal);
			Assert.True(SetAndDraw(100) > normal);
			Assert.Equal(normal, SetAndDraw(50));
		}
		finally
		{
			DisplayColorFilter.SetGlassBlurPercent(previous);
		}
	}

	[Theory]
	[InlineData("glass", 360, 140, false)]
	[InlineData("glass", 212, 36, false)]
	[InlineData("candyglass", 212, 36, false)]
	[InlineData("christmas", 212, 36, true)]
	public void TintProtectsWhiteTextButKeepsTheEdgesClear(string theme, int width, int height, bool notch)
	{
		using var bitmap = new SKBitmap(width, height);
		using var canvas = new SKCanvas(bitmap);
		using var cache = new NativeGlassSurfaceCache();
		var bounds = SKRect.Create(width, height);
		var colour = ThemePalette.Resolve(theme, "blue").Pill;
		float radius = Math.Min(height / 2, 32);
		var deviceBounds = bounds;
		if (notch) deviceBounds.Top -= radius;
		SKColor Draw(SKColor background)
		{
			canvas.Clear(background);
			Assert.True(cache.TryDraw(canvas, null, bounds, radius, deviceBounds, radius, 1, colour,
				notch ? 10 : 0, 0, IslandSide.Top, 1));
			return bitmap.GetPixel(width / 2, height / 2);
		}

		int previous = DisplayColorFilter.GlassBlurPercent;
		try
		{
			foreach (int percent in new[] { 0, 50, 100 })
			{
				DisplayColorFilter.SetGlassBlurPercent(percent);
				var centre = Draw(SKColors.Transparent);
				Assert.InRange(centre.Alpha, 1, 190);
				Assert.True(bitmap.GetPixel(width / 2, 3).Alpha < centre.Alpha);
				Assert.True(bitmap.GetPixel(width / 2, height - 4).Alpha < centre.Alpha);
				var whitePlate = Draw(SKColors.White);
				AssertReadable(whitePlate);
				if (theme == "candyglass") Assert.True(whitePlate.Red > whitePlate.Blue && whitePlate.Blue > whitePlate.Green);
			}
		}
		finally { DisplayColorFilter.SetGlassBlurPercent(previous); }
	}

	[Fact]
	public void BrightPatchOnDarkCaptureStaysReadableAndSliderInvalidatesFrozenSnapshot()
	{
		using var bitmap = new SKBitmap(256, 96);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.White);
		using var image = SKImage.FromBitmap(bitmap);
		var backdrop = new GlassBackdrop(image, default, 0.05f);
		using var cache = new IslandGlassSurfaceCache();
		var bounds = SKRect.Create(256, 96);
		SKColor Draw(int percent)
		{
			DisplayColorFilter.SetGlassBlurPercent(percent);
			var shader = cache.GetOrCreateShader(backdrop, bounds, 22, 1, ThemePalette.Resolve("glass", "blue").Pill,
				default, 0, 0, IslandSide.Top, 1);
			Assert.NotNull(shader);
			Assert.False(cache.TryDrawSnapshot(canvas, null, bounds, 22));
			Assert.True(cache.TryDrawSnapshot(canvas, null, bounds, 22));
			var centre = bitmap.GetPixel(128, 48);
			AssertReadable(centre);
			return centre;
		}
		int previous = DisplayColorFilter.GlassBlurPercent;
		try { Assert.NotEqual(Draw(0), Draw(50)); }
		finally { DisplayColorFilter.SetGlassBlurPercent(previous); }
	}

	private static void AssertReadable(SKColor colour)
	{
		double contrast = ColorMath.GetContrastRatio(ThemePalette.ToRgb(SKColors.White), ThemePalette.ToRgb(colour));
		Assert.True(contrast >= 4.5, $"White on {colour}: {contrast:F2}:1");
	}
}
