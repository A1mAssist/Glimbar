using System.Text;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class GraphicsRenderingBoundaryTests
{
	[Fact]
	public void UninitializedPipelineSkipsCallbacksAndReleasesOnce()
	{
		using var renderer = new D3D12CompositionRenderer();
		renderer.Resize(0, -5);
		Assert.Equal((1, 1), (renderer.Width, renderer.Height));
		Assert.True(renderer.IsDeviceLost());
		Assert.Equal(IntPtr.Zero, renderer.FrameLatencyWaitable);
		Assert.Empty(renderer.GetDebugMessages());
		bool called = false;
		renderer.RenderOffscreen(_ => called = true);
		Assert.Throws<InvalidOperationException>(() => renderer.RenderFrame(_ => called = true, () => called = true));
		Assert.Throws<InvalidOperationException>(() => renderer.CommitComposition());
		Assert.False(called);

		renderer.Dispose();
		renderer.Dispose();
		Assert.Throws<ObjectDisposedException>(() => renderer.RenderFrame(_ => { }));
		Assert.Throws<ObjectDisposedException>(() => renderer.Resize(2, 2));
		using var emptyFrame = default(CapturedFrame);
		Assert.Null(emptyFrame.Backdrop);
	}

	[Fact]
	public void CombiningMarksEmojiJoinersAndTagsStayWithTheBaseGlyph()
	{
		int[] attached = [0x0301, 0x0903, 0x20DD, 0x200D, 0x20E3, 0xFE0E, 0xFE0F, 0x1F3FB, 0x1F3FF, 0xE0020, 0xE007F];
		int[] separate = [0x41, 0x200C, 0x1F3FA, 0x1F400, 0xE001F, 0xE0080];
		Assert.All(attached, code => Assert.True(TextShaper.ShouldUsePreviousFont(new Rune(code))));
		Assert.All(separate, code => Assert.False(TextShaper.ShouldUsePreviousFont(new Rune(code))));

		using var font = new SKFont(SKTypeface.Default, 18);
		var missing = new List<int>();
		var runs = TextShaper.SplitIntoFontRuns("a\u0301\U0010FFFFb", font, (code, _) =>
		{
			missing.Add(code);
			return null;
		});
		Assert.Equal([0x10FFFF], missing);
		var run = Assert.Single(runs);
		Assert.Same(font, run.Font);
		Assert.Equal("a\u0301b", run.Text);
	}

	[Fact]
	public void DetachedOutlineKeepsWhitespaceAdvanceAndReturnsVisibleGlyphs()
	{
		using var font = new SKFont(SKTypeface.Default, 24);
		using var cache = new TextShaperCache();
		var space = cache.ShapeTextPath(" ", font);
		Assert.Null(space.Path);
		Assert.True(space.Width > 0);
		var letter = cache.ShapeTextPath("A", font);
		using var path = letter.Path;
		Assert.NotNull(path);
		Assert.False(path.IsEmpty);
		Assert.True(letter.Width > 0);
	}

	[Fact]
	public void PixelGlyphsAppendToTheOriginalPathAndSurviveRepeatedDrawing()
	{
		using var builder = new SKPathBuilder();
		builder.AddRect(SKRect.Create(1, 1, 4, 4));
		using var path = builder.Detach();
		PixelGlyphPainter.AppendTextPath(path, "", 12, 24, 16, 1);
		Assert.Equal(SKRect.Create(1, 1, 4, 4), path.Bounds);
		using var pixels = new SKBitmap(64, 32);
		using var canvas = new SKCanvas(pixels);
		using var paint = new SKPaint { Color = SKColors.White };
		foreach (int x in new[] { 12, 40 })
		{
			PixelGlyphPainter.AppendTextPath(path, "IT", x, 24, 16, 1);
			canvas.Clear(SKColors.Transparent);
			canvas.DrawPath(path, paint);
			Assert.Equal(SKColors.White, pixels.GetPixel(2, 2));
			Assert.Equal(SKColors.White, pixels.GetPixel(13, 16));
			Assert.Equal(SKColors.White, pixels.GetPixel(x + 1, 16));
		}
	}
}
