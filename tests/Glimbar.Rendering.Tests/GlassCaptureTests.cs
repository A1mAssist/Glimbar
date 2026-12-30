using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

[Collection(nameof(NativeGlassTintTests))]
public sealed class GlassCaptureTests
{
	[Fact]
	public void ReuseNeedsTheSameCropAndOrderedWindowFramesEvenAcrossSharedSessions()
	{
		using var capture = new SeeThroughWindowCapture();
		var region = (-200, 0, 200, 100);
		var front = new SeeThroughWindowCapture.Layer(15, -100, 32, -20, 60, true);
		var back = new SeeThroughWindowCapture.Layer(13, -200, 0, 0, 100, false);
		Assert.False(capture.CanReuseReadback(region, [front, back]));
		capture.RememberReadback(region, [front, back]);
		Assert.True(capture.CanReuseReadback(region, [front, back]));
		Assert.False(capture.CanReuseReadback(region, [front, back with { Frame = 16 }]));
		Assert.False(capture.CanReuseReadback(region, [front with { Top = 33 }, back]));
		Assert.False(capture.CanReuseReadback(region, [front with { Layered = false }, back]));
		Assert.False(capture.CanReuseReadback(region, [back, front]));
		Assert.False(capture.CanReuseReadback(region, [back]));
		Assert.False(capture.CanReuseReadback((-199, 0, 200, 100), [front, back]));
		capture.ResetFrameFingerprint();
		Assert.False(capture.CanReuseReadback(region, [front, back]));
	}

	[Fact]
	public void EmptyWindowPoolsNeverProduceASyntheticBlackFrame()
	{
		var first = new SeeThroughWindowCapture.FirstFrame();
		Assert.False(first.CanComposite(0, 0));
		Assert.False(first.Retry);
		Assert.False(first.CanComposite(2, 0));
		Assert.True(first.Retry);
		Assert.False(first.CanComposite(2, 1));
		Assert.True(first.CanComposite(2, 2));
		Assert.False(first.Retry);
		Assert.True(first.CanComposite(2, 1));
		Assert.False(first.Retry);

		first = default;
		for (int i = 0; i < 10; i++) Assert.False(first.CanComposite(2, 0));
		Assert.False(first.Retry);
		Assert.True(first.CanComposite(2, 1));
	}

	[Fact]
	public void CaptureWaitsForTheOwnerToFinishConfiguration()
	{
		using var read = new ManualResetEventSlim();
		using var capture = new ScreenCaptureService(() => { read.Set(); return default; });
		Assert.False(read.Wait(50));
		capture.EnsureStarted();
		Assert.True(read.Wait(TimeSpan.FromSeconds(2)));
	}

	[Fact]
	public void EachIslandWidensBeforeExpansionAndCropsAfterItSettles()
	{
		long deadline = 0;
		(bool Paused, bool Crop) Step(long ms, IslandMode mode, bool animating = false, bool suspended = false, bool hover = false) =>
			IslandWindow.GetCaptureState(mode, animating, suspended, hover, ms, ref deadline);

		Assert.Equal((false, true), Step(10, IslandMode.Idle));
		Assert.Equal((false, false), Step(20, IslandMode.Compact, hover: true));
		Assert.Equal((false, false), Step(1500, IslandMode.Expanded));
		Assert.Equal((false, false), Step(3000, IslandMode.Compact, animating: true));
		Assert.Equal((false, false), Step(3999, IslandMode.Compact));
		Assert.Equal((false, true), Step(4000, IslandMode.Compact));
		Assert.Equal((true, false), Step(4001, IslandMode.Slim, suspended: true));
		Assert.Equal((false, true), Step(4002, IslandMode.Slim));
		Assert.Equal((false, false), Step(4010, IslandMode.Hidden, animating: true));
		Assert.Equal((true, false), Step(4050, IslandMode.Hidden));
		Assert.Equal((false, true), Step(6000, IslandMode.Idle));
	}

	[Fact]
	public void AllCaptureBackendsUseTheVisibleRegionOnOffsetMonitors()
	{
		var stage = (-1920, -200, 1920, 160);
		Assert.Equal((-1600, -185, 850, 55), ScreenCaptureService.GetCaptureRegion(stage, (-1600, -185, 850, 55)));
		Assert.Equal((-1920, -200, 380, 100), ScreenCaptureService.GetCaptureRegion(stage, (-1940, -220, 400, 120)));
		Assert.Equal(stage, ScreenCaptureService.GetCaptureRegion(stage, null));
		Assert.Equal(stage, ScreenCaptureService.GetCaptureRegion(stage, (300, 500, 700, 80)));
	}

	[Fact]
	public void MovingGeometryLeavesIdleWithoutBypassingOrPostponingTheActiveDeadline()
	{
		long start = ScreenCaptureService.SecondsToStopwatchTicks(10);
		long step = ScreenCaptureService.SecondsToStopwatchTicks(0.005);
		long last = 0;
		long Delay(long now, bool moving) => ScreenCaptureService.GetCaptureDelayTicks(now, last, 0, 100,
			targetFps: 25, idleFps: 12, averageSeconds: 0, overWallpaper: false, geometryChanged: moving);

		for (int move = 0; move < 400; move++)
		{
			long now = start + move * step;
			bool due = Delay(now, true) <= 0;
			Assert.Equal(move % 8 == 0, due);
			if (due) last = now;
		}
		Assert.Equal(ScreenCaptureService.SecondsToStopwatchTicks(0.25), Delay(last, false));
		last = 0;
		Assert.Equal(0, Delay(start, false));
	}

	[Fact]
	public void CoalescedMotionCoversInFlightMovesButNeverReusesADisplacedCrop()
	{
		var stage = (-1920, 0, 1920, 160);
		var crop = (-1900, 10, 400, 80);
		var padding = ScreenCaptureService.GetMotionPadding(default, (-1896, 10, 400, 80), crop);
		var captured = ScreenCaptureService.GetCaptureRegion(stage, crop, padding);
		Assert.True(ScreenCaptureService.Covers(captured, (-1904, 10, 400, 80)));
		Assert.False(ScreenCaptureService.Covers(captured, (-1800, 10, 400, 80)));
		Assert.False(ScreenCaptureService.Covers(captured, stage));
		Assert.Equal(crop, ScreenCaptureService.GetCaptureRegion(stage, crop));
		var jump = ScreenCaptureService.GetMotionPadding(padding, (0, 500, 400, 80), crop);
		Assert.Equal((80, 16), jump);
		Assert.Equal((-1920, 0, 500, 106), ScreenCaptureService.GetCaptureRegion(stage, crop, jump));
	}

	[Theory]
	[InlineData("glass")]
	[InlineData("acrylic")]
	public void BarAndPreviewUseOneTintOnTheSameCapturedPixels(string name)
	{
		using var source = new SKBitmap(200, 80);
		source.Erase(new SKColor(45, 96, 148));
		using var image = SKImage.FromBitmap(source);
		var backdrop = new GlassBackdrop(image, default, 0.35f, 0.25f);
		var theme = new ThemePalette(name, new SKColor(18, 18, 20, 158), true, SKColors.White);
		using var bar = new TaskbarOverlayRenderer { Theme = theme, Backdrop = backdrop, IsIslandStyle = true };
		using var preview = new TaskbarPreviewCardRenderer { Theme = theme, Backdrop = backdrop };
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false);
		var layout = bar.BuildArrangement(scene);
		var panel = GridLayout.LayoutWindowGrid([(1600f, 900f)], 0, 800);
		using var bitmap = new SKBitmap(800, 320);
		using var canvas = new SKCanvas(bitmap);
		SKColor Draw(int percent)
		{
			DisplayColorFilter.SetGlassBlurPercent(percent);
			bar.DrawTaskbar(canvas, 1, 800, 96, scene, layout, 760, TaskbarPointer.None);
			var barColour = bitmap.GetPixel(100, 65);
			Assert.Equal(255, barColour.Alpha);
			Assert.Equal(0, bitmap.GetPixel(10, 65).Alpha);
			preview.DrawPreviewPanel(canvas, 1, panel, [], default);
			// The lens strengthens toward the rim. Sample 22.5 px inside both surfaces.
			Assert.Equal(barColour, bitmap.GetPixel(100, 22));
			return barColour;
		}
		int previous = DisplayColorFilter.GlassBlurPercent;
		try { Assert.Equal(theme.Acrylic, Draw(0) == Draw(100)); }
		finally { DisplayColorFilter.SetGlassBlurPercent(previous); }
	}
}
