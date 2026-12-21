using Glimbar.Core.Agents;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class KikiBrandGlyphTests
{
	[Fact]
	public void UsesOfficialVermilionAndMonolineCraneGeometry()
	{
		Assert.Equal(new SKColor(200, 64, 26), AgentsPainter.GetAgentKindColor(AgentKind.Kiki));

		using SKPath path = Assert.IsType<SKPath>(SKPath.ParseSvgPathData(IconPaths.Kiki));
		Assert.False(path.IsEmpty);
		SKRect bounds = path.TightBounds;
		Assert.InRange(bounds.Left, 1.9f, 2.1f);
		Assert.InRange(bounds.Top, 3.4f, 3.6f);
		Assert.InRange(bounds.Right, 20.9f, 21.1f);
		Assert.True(bounds.Width > 18f && bounds.Height > 14f);

		using IslandRenderer renderer = new(new IslandMetrics());
		AgentsPainter painter = new(renderer);
		using SKBitmap bitmap = new(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas canvas = new(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			painter.DrawAgentBrandGlyph(canvas, AgentKind.Kiki, 32f, 32f, 32f, AgentsPainter.GetAgentKindColor(AgentKind.Kiki));
		}
		SKColor[] pixels = bitmap.Pixels;
		Assert.True(pixels.Count(pixel => pixel.Alpha > 0) > 100);
		Assert.Contains(pixels, pixel => pixel.Alpha == 255 && pixel.Red == 200 && pixel.Green == 64 && pixel.Blue == 26);
		// The wing's interior stays hollow; a filled path would paint this pixel.
		Assert.Equal(0, pixels[30 * 64 + 36].Alpha);
	}
}
