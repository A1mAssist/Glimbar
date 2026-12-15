using System.Diagnostics;
using System.Globalization;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandRenderPerformanceTests(Xunit.Abstractions.ITestOutputHelper output)
{
	[Theory]
	[InlineData("date")]
	[InlineData("compact")]
	[InlineData("title")]
	[InlineData("music")]
	[InlineData("widgets")]
	[InlineData("overlay")]
	public void DrawWarmFrames(string scene) => Run(scene, null);

	[Fact]
	public void WidgetLayoutReusesTheEmptySlotAndFollowsInPlaceChanges()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var tiles = new List<WidgetTiles>();
		var bounds = SKRect.Create(400, 230);
		var empty = renderer.GetWidgetArrangement(tiles, bounds);
		Assert.Equal(WidgetTiles.None, Assert.Single(empty.Slots).Tile);
		Assert.Same(empty, renderer.GetWidgetArrangement(tiles, bounds));
		tiles.Add(WidgetTiles.Timer);
		Assert.Equal(WidgetTiles.Timer, Assert.Single(renderer.GetWidgetArrangement(tiles, bounds).Slots).Tile);
		tiles[0] = WidgetTiles.Weather;
		Assert.Equal(WidgetTiles.Weather, Assert.Single(renderer.GetWidgetArrangement(tiles, bounds).Slots).Tile);
		tiles.Clear();
		Assert.Equal(WidgetTiles.None, Assert.Single(renderer.GetWidgetArrangement(tiles, bounds).Slots).Tile);
	}

	internal void Run(string scene, D3D12CompositionRenderer? device)
	{
		var culture = CultureInfo.CurrentCulture;
		string language = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
			GlimbarLocalization.SetLanguage("zh-Hans");
			Measure(scene, Environment.GetEnvironmentVariable("GLIMBAR_ISLAND_BENCH") == "1", device);
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
			GlimbarLocalization.SetLanguage(language);
		}
	}

	private void Measure(string scene, bool benchmark, D3D12CompositionRenderer? device)
	{
		const float dpi = 1.5f;
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		bool music = scene is "music" or "short" or "plain" or "simple";
		bool playing = scene is "compact" or "title" || music;
		controller.SetMediaSessionAvailable(playing || scene == "widgets");
		controller.SetTitleInPill(scene == "title");
		controller.SetOverlayActive(scene == "overlay");
		if (music || scene == "widgets")
		{
			controller.SelectPanel(music ? CardPanel.Media : CardPanel.Widgets);
			controller.SetOpenRequested(true);
		}
		controller.SnapToTargets();
		var media = controller.HasMediaSession ? Playing with
		{
			Title = scene == "short" ? "夜晚" : "十二月的夜晚 · December in Shanghai", Artist = "星河乐队",
			Timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(95), TimeSpan.FromSeconds(240), Now, true),
			CanSeek = true, CanSkipNext = true, CanSkipPrevious = true
		} : MediaSnapshot.Empty;
		var content = CreateWidgetContent() with
		{
			Idle = new IdleShow(IdleFaceKind.Date, default, default),
			OverlayItems = OverlayItem.All & ~OverlayItem.Frametime
		};
		using var cover = playing ? CreateCover() : null;
		using var renderer = new IslandRenderer(metrics) { OverlayBars = true, UseAlbumBackground = scene != "plain", ProgressBarStyle = scene == "simple" ? "simple" : "wave" };
		float width = controller.Width + 2 * metrics.StagePadding;
		float height = controller.Height + 2 * metrics.TopOffset;
		using var bitmap = new SKBitmap((int)MathF.Ceiling(width * dpi), (int)MathF.Ceiling(height * dpi));
		if (device != null)
		{
			device.Resize(bitmap.Width, bitmap.Height);
			device.RenderOffscreen(canvas => RunBatches(canvas, canvas.Surface));
		}
		else
		{
			using var raster = new SKCanvas(bitmap);
			RunBatches(raster, null);
		}
		void Draw(SKCanvas canvas, int frame)
		{
			double seconds = frame / 60d;
			if (scene == "overlay")
			{
				content.Fps = 60 + frame / 6 % 3;
				content.Stats = content.Stats with { Cpu = 21 + frame / 60 % 10 };
			}
			canvas.Clear(SKColors.Transparent);
			renderer.DrawFrame(canvas, dpi, width, controller, media, cover, default, content, Now.AddSeconds(seconds), seconds);
		}

		void RunBatches(SKCanvas canvas, SKSurface? surface)
		{
		void Save(string moment)
		{
			if (surface != null) Assert.True(surface.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
			SavePreview(bitmap, $"{(surface == null ? "" : "gpu-")}{scene}-{moment}.png");
		}
		// Let asynchronous album extraction settle without advancing the playback clock.
		Draw(canvas, 0);
		if (playing) Assert.True(SpinWait.SpinUntil(() =>
		{
			Draw(canvas, 0);
			return !renderer.NeedsAnimationFrame || renderer.AnimationRequester != "SyncLook";
		}, TimeSpan.FromSeconds(5)));
		int frame = 1;
		int warmup = benchmark ? 240 : 4;
		for (; frame <= warmup; frame++)
		{
			Draw(canvas, frame);
			surface?.Flush(true, false);
		}
		Save("warm");
		int frames = benchmark ? 240 : 4;
		int batches = benchmark ? 7 : 1;
		var times = new double[batches];
		var bytes = new double[batches];
		for (int batch = 0; batch < batches; batch++)
		{
			long allocated = GC.GetAllocatedBytesForCurrentThread();
			long start = Stopwatch.GetTimestamp();
			for (int i = 0; i < frames; i++)
			{
				Draw(canvas, frame++);
				surface?.Flush(true, i == frames - 1);
			}
			times[batch] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / frames;
			bytes[batch] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)frames;
		}
		Array.Sort(times);
		Array.Sort(bytes);
		output.WriteLine($"{(surface == null ? "raster" : "D3D12")} {scene} {batches}x{frames} median {times[batches / 2]:F2} us/frame {bytes[batches / 2]:F1} B/frame");
		Save("end");
		output.WriteLine($"{scene} preview frames at 60 Hz: warm={warmup}, end={frame - 1}");
		Assert.Equal(1, canvas.SaveCount);
		}
		var bounds = renderer.GetWindowShape(controller, width).Rect;
		Assert.NotEqual(Hit.None, renderer.HitTest(bounds.MidX, bounds.MidY));
		if (scene == "music") Assert.Equal(IslandHit.Progress, renderer.HitTest(bounds.MidX, bounds.Top + 126).Kind);
		if (scene == "widgets") Assert.Equal(IslandHit.TimerToggle, renderer.HitTest(bounds.MidX + 87, bounds.Top + 82).Kind);
		if (scene == "overlay") Assert.True(renderer.OverlayWidth > 0);
	}

	[Theory]
	[InlineData("short")]
	[InlineData("plain")]
	[InlineData("simple")]
	public void ProfileMusic(string scene) => Run(scene, null);
}

public sealed partial class GraphicsDeviceTests
{
	[DesktopGraphicsFact]
	public Task IslandRenderPerformanceOnDevice() => OnDevice(device =>
	{
		var benchmark = new IslandRenderPerformanceTests(output);
		foreach (string scene in new[] { "compact", "date", "widgets", "title", "overlay", "music" })
			benchmark.Run(scene, device);
	});
}
