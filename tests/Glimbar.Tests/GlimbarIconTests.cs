using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class GlimbarIconTests
{
	[Fact]
	public void EveryIconDrawsVisibleLineAndFilledGeometry()
	{
		Assert.NotNull(FontCatalog.GetIconTypeface());
		foreach (GlimbarIcon icon in Enum.GetValues<GlimbarIcon>())
		{
			foreach (bool filled in new[] { false, true })
			{
				using var bitmap = new SKBitmap(28, 28);
				using var canvas = new SKCanvas(bitmap);
				canvas.Clear(SKColors.Transparent);
				IconPainter.DrawCenteredIcon(canvas, icon, 14f, 14f, 24f, SKColors.White, filled);
				Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha > 0);
			}
		}
	}

	[Fact]
	public void SmallTaskbarSizedIconsRemainVisible()
	{
		using var bitmap = new SKBitmap(20, 20);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.BatteryCharging, 10f, 10f, 16f, SKColors.White);
		Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha > 0);
	}

	[Fact]
	public void IslandBellUsesTallCenteredTaskbarGlyph()
	{
		using var bitmap = new SKBitmap(48, 48);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Bell, 24f, 24f, 24f, SKColors.White);

		int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
		for (int y = 0; y < bitmap.Height; y++)
		{
			for (int x = 0; x < bitmap.Width; x++)
			{
				if (bitmap.GetPixel(x, y).Alpha == 0) continue;
				left = Math.Min(left, x);
				right = Math.Max(right, x);
				top = Math.Min(top, y);
				bottom = Math.Max(bottom, y);
			}
		}

		Assert.True(right >= left && bottom >= top);
		Assert.True(bottom - top > right - left);
		Assert.InRange(Math.Abs((left + right) / 2f - 24f), 0f, 1f);
		Assert.InRange(Math.Abs((top + bottom) / 2f - 24f), 0f, 1f);
	}
}
