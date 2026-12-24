using Glimbar.Core.Rules;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class NativeGlassShaderTests
{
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

	[Fact]
	public void NativeRendererPaintsGlassWithoutACapturedBackdrop()
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics)
		{
			Theme = ThemePalette.Resolve("glass", "blue"),
			NativeGlassBackdrop = true,
			ReduceMotion = true
		};
		var controller = new CardPanelController(metrics);
		controller.SnapToTargets();
		using var frame = new SKBitmap(512, 320);
		using var canvas = new SKCanvas(frame);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 1f, frame.Width, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 1d / 60d);

		var shape = renderer.GetWindowShape(controller, frame.Width);
		Assert.True(shape.MainActive);
		Assert.Null(shape.Outline);
		Assert.True(frame.GetPixel((int)shape.Rect.MidX, (int)shape.Rect.MidY).Alpha > 0);

		controller.SetNotchShape(true);
		controller.SnapToTargets();
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 1f, frame.Width, controller, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, 2d / 60d);
		shape = renderer.GetWindowShape(controller, frame.Width);
		Assert.True(shape.MainActive);
		Assert.NotNull(shape.Outline);
		Assert.True(shape.Outline!.Bounds.Width > shape.Rect.Width);
	}
}
