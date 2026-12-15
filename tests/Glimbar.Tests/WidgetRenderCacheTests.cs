using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class WidgetRenderCacheTests
{
	private static byte[] Render(IslandRenderer renderer, WidgetTiles tile, PanelContent content, float scale = 1.5f)
	{
		using var frame = renderer.RenderWidgetPicture(tile, content, Now, scale, 1, new DesktopView())!;
		if (tile == WidgetTiles.Note) Assert.Equal(IslandHit.NoteOpen, frame.HitTest(40, 26).Kind);
		return frame.Pixels.AsSpan(0, frame.Width * frame.Height * 4).ToArray();
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void BackgroundReuseTracksEveryGlassInputWithoutFreezingContent(bool acrylic)
	{
		using var first = CreateCover();
		using var solid = new SKBitmap(24, 24);
		solid.Erase(SKColors.Teal);
		using var second = SKImage.FromBitmap(solid);
		var source = new GlassBackdrop(first, new SKPointI(10, 10), 0.4f, 0.1f);
		var theme = new ThemePalette(acrylic ? "acrylic" : "glass", new SKColor(20, 20, 22, 210), true, SKColors.White);
		using var renderer = new IslandRenderer(new()) { Theme = theme, WidgetOrigin = new(10, 10), WidgetBackdrop = source };
		var content = new PanelContent { Extras = new WidgetExtras { Note = "早上好 · Good morning" } };
		void Compare(float scale = 1.5f)
		{
			using var fresh = new IslandRenderer(new()) { Theme = theme, WidgetOrigin = renderer.WidgetOrigin, WidgetBackdrop = source };
			var expected = Render(fresh, WidgetTiles.Note, content, scale);
			for (int i = 0; i < 3; i++)
				Assert.True(expected.AsSpan().SequenceEqual(Render(renderer, WidgetTiles.Note, content, scale)));
		}
		Compare();
		content.Extras = content.Extras with { Note = "新的内容 · 123" };
		Compare();
		source.Luminance = 0.9f;
		Compare();
		source.Origin = new(10, -12);
		Compare();
		renderer.WidgetOrigin = new(20, 42);
		Compare();
		source.Scale = 0.2f;
		Compare();
		theme.Pill = SKColors.Maroon;
		Compare();
		source.Image = second;
		Compare();
		Compare(1.25f);
		source.Image = first;
		Compare();
	}

	[Fact]
	public void FontReloadAndWidthChangesReflowTheSameNote()
	{
		var metrics = new IslandMetrics();
		var content = new PanelContent { Extras = new WidgetExtras { Note = "  Friday 9:00 会议 · Long line of words x 12345, finish the report and call the team.  " } };
		using var renderer = new IslandRenderer(metrics);
		Render(renderer, WidgetTiles.Note, content);
		metrics.ExpandedWidth -= 76;
		using (var fresh = new IslandRenderer(metrics))
			Assert.True(Render(fresh, WidgetTiles.Note, content).AsSpan().SequenceEqual(Render(renderer, WidgetTiles.Note, content)));
		metrics.ClockSize += 3;
		renderer.ReloadFonts();
		using var reloaded = new IslandRenderer(metrics);
		Assert.True(Render(reloaded, WidgetTiles.Note, content).AsSpan().SequenceEqual(Render(renderer, WidgetTiles.Note, content)));
	}

	[Fact]
	public void PhotoClipTracksCornerChangesAtTheSamePixelSize()
	{
		using var image = CreateCover();
		var content = CreateWidgetContent() with { Extras = new WidgetExtras { Photo = image } };
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SnapToTargets();
		using var surface = SKSurface.Create(new SKImageInfo(450, 200));
		using var renderer = new IslandRenderer(metrics);
		var rounded = Render(renderer, WidgetTiles.Photos, content);
		controller.SetCornerRoundness(0);
		renderer.DrawFrame(surface.Canvas, 1, 450, controller, Playing, null, default, content, Now, 1);
		var square = Render(renderer, WidgetTiles.Photos, content);
		using var fresh = new IslandRenderer(metrics);
		fresh.DrawFrame(surface.Canvas, 1, 450, controller, Playing, null, default, content, Now, 1);
		Assert.False(rounded.AsSpan().SequenceEqual(square));
		Assert.True(Render(fresh, WidgetTiles.Photos, content).AsSpan().SequenceEqual(square));
	}
}
