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
}
