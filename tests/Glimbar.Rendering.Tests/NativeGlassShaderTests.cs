using System.Numerics;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class NativeGlassShaderTests
{
	[Fact]
	public void ReusingBuildersDoesNotRetintOrReplaceAnEarlierWindowsBackdrop()
	{
		var bounds = SKRect.Create(128, 80);
		using var bitmap = new SKBitmap(128, 80);
		using var canvas = new SKCanvas(bitmap);
		using var paint = new SKPaint();
		SKShader? Build(SKColor color)
		{
			canvas.Clear(color);
			using var source = SKImage.FromBitmap(bitmap);
			return LiquidGlassShader.CreateGlassShader(new GlassBackdrop(source, default, 0.2f), bounds, 20, 1, SKColors.Black, default);
		}
		SKColor Centre(SKShader? shader)
		{
			Assert.NotNull(shader);
			canvas.Clear(SKColors.Transparent);
			paint.Shader = shader;
			canvas.DrawPaint(paint);
			return bitmap.GetPixel(64, 40);
		}
		using var red = Build(SKColors.Red);
		using var blue = Build(SKColors.Blue);
		using var light = LiquidGlassShader.CreateNativeGlassShader(bounds, 20, 1, SKColors.Black, 0.25f, 0, 0, IslandSide.Top, 1);
		using var dark = LiquidGlassShader.CreateNativeGlassShader(bounds, 20, 1, SKColors.Black, 0.5f, 0, 0, IslandSide.Top, 1);
		Assert.True(Centre(light).Alpha < Centre(dark).Alpha);
		var a = Centre(red);
		var b = Centre(blue);
		Assert.True(a.Red > a.Blue && b.Blue > b.Red);
		Assert.Equal(a, Centre(red));
	}

	[Fact]
	public void NativeShaderDrawsAPremultipliedTintAndRimThenReusesItsSnapshot()
	{
		var bounds = new SKRect(20f, 20f, 220f, 120f);
		using var surface = SKSurface.Create(new SKImageInfo(240, 140, SKColorType.Bgra8888, SKAlphaType.Premul));
		using var cache = new NativeGlassSurfaceCache();

		bool direct = cache.TryDraw(surface.Canvas, null, bounds, 24f, bounds, 24f, 1f,
			new SKColor(20, 20, 22), 0f, 0f, IslandSide.Bottom, 1f);
		surface.Canvas.Clear(SKColors.Transparent);
		bool cached = cache.TryDraw(surface.Canvas, null, bounds, 24f, bounds, 24f, 1f,
			new SKColor(20, 20, 22), 0f, 0f, IslandSide.Bottom, 1f);

		Assert.True(direct);
		Assert.True(cached);
		using SKImage image = surface.Snapshot();
		using SKBitmap bitmap = SKBitmap.FromImage(image);
		SKColor center = bitmap.GetPixel(120, 70);
		SKColor rim = bitmap.GetPixel(120, 21);
		Assert.True(center.Alpha > 0);
		Assert.True(center.Red <= center.Alpha && center.Green <= center.Alpha && center.Blue <= center.Alpha);
		Assert.True(rim.Red > center.Red);
		Assert.Equal(0, bitmap.GetPixel(2, 2).Alpha);
	}

	[Theory]
	[InlineData("glass")]
	[InlineData("acrylic")]
	public void OnlyTheAttachedNotchNeedsAPath(string theme)
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics)
		{
			Theme = ThemePalette.Resolve(theme, "blue"),
			NativeGlassBackdrop = theme == "glass",
			ReduceMotion = true
		};
		var controller = new CardPanelController(metrics);
		controller.SnapToTargets();
		using var frame = new SKBitmap(512, 320);
		using var canvas = new SKCanvas(frame);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 1f, frame.Width, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 1d / 60d);

		var shape = renderer.GetWindowShape();
		Assert.True(shape.MainActive);
		Assert.False(shape.IsNotch);
		Assert.Null(shape.Outline);
		Assert.Equal(controller.CornerRadius, shape.Main.Radius);
		Assert.True(frame.GetPixel((int)shape.Main.Bounds.MidX, (int)shape.Main.Bounds.MidY).Alpha > 0);

		controller.SetNotchShape(true);
		controller.SnapToTargets();
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 1f, frame.Width, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 2d / 60d);
		shape = renderer.GetWindowShape();
		Assert.True(shape.MainActive);
		Assert.True(shape.IsNotch);
		Assert.NotNull(shape.Outline);
		Assert.True(shape.Outline!.Bounds.Width > shape.Main.Bounds.Width);

		controller.SnapPresence(0f);
		((IIslandPaintContext)renderer).RequestAnimationFrame("last visible frame");
		Assert.True(renderer.NeedsAnimationFrame);
		renderer.DrawFrame(canvas, 1f, frame.Width, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 3d / 60d);
		Assert.False(renderer.NeedsAnimationFrame);
		Assert.False(renderer.NeedsRedraw);
		Assert.False(renderer.GetWindowShape().MainActive);
		Assert.Null(renderer.GetWindowShape().Outline);
	}

	[Theory]
	[InlineData("glass", IslandSide.Top)]
	[InlineData("acrylic", IslandSide.Left)]
	public void SnapRetreatMatchesBothPaintedIslandsWithoutFadingTheCompanionTwice(string theme, IslandSide side)
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics)
		{
			Theme = ThemePalette.Resolve(theme, "blue"), NativeGlassBackdrop = theme == "glass",
			ReduceMotion = true, Side = side, SideCenterY = 160f, StageHeight = 320f
		};
		var controller = new CardPanelController(metrics);
		controller.SetSidePlacement(side == IslandSide.Left);
		controller.SetFocusTimerActive(true);
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		controller.SnapPresence(0.5f);
		using var frame = new SKBitmap(740, 500);
		using var canvas = new SKCanvas(frame);
		canvas.Clear(SKColors.Transparent);
		canvas.Translate(7.25f, 9.5f);
		renderer.DrawFrame(canvas, 1.5f, 480f, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 1d / 60d);

		var shape = renderer.GetWindowShape();
		Assert.True(shape.MainActive && shape.CompanionActive);
		Assert.False(shape.IsNotch);
		Assert.Null(shape.Outline);
		Assert.Equal(controller.CornerRadius * 1.5f * 0.97f, shape.Main.Radius, 3);
		foreach (var island in new[] { shape.Main, shape.Companion })
		{
			Assert.Equal(0.5f, island.Opacity);
			var rect = island.Bounds;
			var clip = AcrylicWindowTarget.Normalize(rect, island.Radius, false, true, island.Opacity);
			Assert.Equal(new Vector2(rect.Left, rect.Top), clip.Offset);
			Assert.Equal(new Vector2(rect.Width, rect.Height), clip.Size);
			Assert.Equal(island.Radius, clip.Radius);
			int x = (int)rect.MidX, y = (int)rect.MidY;
			Assert.True(frame.GetPixel((int)rect.Left + 1, y).Alpha > 0);
			Assert.True(frame.GetPixel(x, (int)rect.Top + 1).Alpha > 0);
			Assert.Equal(0, frame.GetPixel((int)rect.Left - 2, y).Alpha);
			Assert.Equal(0, frame.GetPixel(x, (int)rect.Top - 2).Alpha);
		}
	}

	[Fact]
	public void ClipCacheDetectsChangedConicsAndRejectsIncompleteContours()
	{
		static SKPath Path(float weight)
		{
			using var builder = new SKPathBuilder();
			builder.MoveTo(2, 3);
			builder.ConicTo(2, 23, 22, 23, weight);
			builder.LineTo(22, 3);
			builder.Close();
			builder.AddRect(SKRect.Create(30, 3, 20, 20));
			return builder.Detach();
		}
		using var first = Path(0.5f);
		using var same = Path(0.5f);
		using var changed = Path(0.75f);
		var cache = new CompositionOutline();
		Assert.True(cache.Update(first));
		Assert.False(cache.Update(same));
		Assert.True(cache.Update(changed));
		Assert.True(cache.Update(changed, new Vector2(2, 3)));
		Span<Vector2> points = stackalloc Vector2[32];
		Span<int> counts = stackalloc int[2];
		Assert.Equal(2, cache.Flatten(points, counts));
		Assert.Equal(Vector2.Zero, points[0]);
		Assert.Equal(new Vector2(28, 0), points[counts[0]]);
		Assert.Equal(0, cache.Flatten(points[..5], counts));
		Assert.Equal(0, cache.Flatten(points, counts[..1]));
		changed.Reset();
		Assert.True(cache.Update(changed));
		Assert.Equal(0, cache.Flatten(points, counts));
	}
}
