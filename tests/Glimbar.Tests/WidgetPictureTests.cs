using System.IO;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public class WidgetPictureTests
{
	private static TilePicture Picture(IslandRenderer renderer, float scale = 1f, float size = 1f)
	{
		var content = new PanelContent
		{
			Extras = new WidgetExtras
			{
				Todos = [new TodoItem("1", "Review notes"), new TodoItem("2", "Morning walk", true), new TodoItem("3", "Pick up bread")]
			}
		};
		return Assert.IsType<TilePicture>(renderer.RenderWidgetPicture(WidgetTiles.Todo, content,
			DateTimeOffset.UnixEpoch, scale, size, new DesktopView()));
	}

	[Fact]
	public void DesktopHitRegionsUseDipsAndDoNotLeakIntoTheIsland()
	{
		using var renderer = new IslandRenderer(new IslandMetrics())
		{
			Pointer = new SKPoint(12, 14),
			Theme = new ThemePalette("purewhite", SKColors.White, false, SKColors.Blue)
		};
		var originalInk = IslandRenderer.GetForegroundColor();
		using var frame = Picture(renderer, 2, 1.25f);
		var size = renderer.GetWidgetSize(WidgetTiles.Todo, 3);
		Assert.Equal(size.Width * 1.25, frame.WidthDip);
		Assert.Equal(size.Height * 1.25, frame.HeightDip);
		Assert.Equal((int)Math.Ceiling(frame.WidthDip * 2), frame.Width);
		Assert.Equal((int)Math.Ceiling(frame.HeightDip * 2), frame.Height);
		Assert.True(frame.Pixels.Length >= frame.Width * frame.Height * 4);
		Assert.Equal(new Hit(IslandHit.TodoToggle, 0), frame.HitTest(35, 38 * 1.25));
		Assert.Equal(new Hit(IslandHit.TodoToggle, 1), frame.HitTest(35, 56 * 1.25));
		Assert.Equal(Hit.None, renderer.HitTest(35, 38));
		Assert.Equal(new SKPoint(12, 14), renderer.Pointer);
		Assert.Equal(originalInk, IslandRenderer.GetForegroundColor());
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } directory)
		{
			Directory.CreateDirectory(directory);
			using var image = SKImage.FromPixelCopy(new SKImageInfo(frame.Width, frame.Height,
				SKColorType.Bgra8888, SKAlphaType.Premul), frame.Pixels, frame.Width * 4);
			using var data = image.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(directory, "todo.png"), data.ToArray());
		}
	}

	[Fact]
	public void OnlyLatestFramePerTileSurvivesAndReentrantPublishStartsAnotherBatch()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var pending = new PendingWidgetFrames();
		using var first = Picture(renderer);
		using var second = Picture(renderer, 1.5f);
		using var third = Picture(renderer, 2);
		using var next = Picture(renderer, 2.5f);
		Assert.True(pending.Publish("todo", first));
		Assert.False(pending.Publish("todo", second));
		Assert.Empty(first.Pixels);
		Assert.False(pending.Publish("todo#2", third));
		var received = new Dictionary<string, TilePicture>();
		pending.Flush((tile, picture) =>
		{
			Assert.NotEmpty(picture.Pixels);
			received.Add(tile, picture);
			if (tile == "todo") Assert.True(pending.Publish(tile, next));
		});
		Assert.Same(second, received["todo"]);
		Assert.Same(third, received["todo#2"]);
		Assert.Empty(second.Pixels);
		Assert.Empty(third.Pixels);
		Assert.NotEmpty(next.Pixels);
		pending.Flush((_, frame) => Assert.Same(next, frame));
		Assert.Empty(next.Pixels);
	}

	[Fact]
	public void FailedDisplayReleasesTheWholeBatchAndRecordCopiesShareOneLease()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var pending = new PendingWidgetFrames();
		using var first = Picture(renderer);
		using var second = Picture(renderer);
		using var copy = first with { };
		pending.Publish("a", first);
		pending.Publish("b", second);
		Assert.Throws<InvalidOperationException>(() => pending.Flush((_, _) => throw new InvalidOperationException()));
		Assert.Empty(first.Pixels);
		Assert.Empty(copy.Pixels);
		Assert.Empty(second.Pixels);
		Assert.Equal(IslandHit.TodoToggle, first.HitTest(30, 38).Kind);
	}

	[Fact]
	public void CallerOwnedBuffersAreUntouchedAndTopmostHitWins()
	{
		byte[] bytes = new byte[4];
		var bounds = SKRect.Create(1, 1);
		var frame = new TilePicture(bytes, 1, 1, 1, 1,
			[new TileHit(new Hit(IslandHit.Body), bounds), new TileHit(new Hit(IslandHit.TodoAdd), bounds)]);
		frame.Dispose();
		Assert.Same(bytes, frame.Pixels);
		Assert.Equal(IslandHit.TodoAdd, frame.HitTest(0.5, 0.5).Kind);
		Assert.Equal(Hit.None, frame.HitTest(-1, -1));
	}

	[Theory]
	[InlineData(-124, -24, true)]
	[InlineData(24, 74, true)]
	[InlineData(25, 74, false)]
	[InlineData(-125, 0, false)]
	[InlineData(0, 75, false)]
	public void DroppingWithin24PixelsCancelsPlacement(int x, int y, bool cancel)
	{
		var origin = new NativeRect { Left = -100, Right = 0, Top = 0, Bottom = 50 };
		Assert.Equal(cancel, IslandWindowHost.IsDropNearIsland(origin, x, y));
	}
}
