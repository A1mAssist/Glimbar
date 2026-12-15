using System.IO;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class IslandRenderingBehaviorTests
{
	[Theory]
	[InlineData(1f, 0f, 0)]
	[InlineData(1.25f, 0.6f, 55)]
	[InlineData(2f, 1f, 95)]
	public void RoundedTimelineBarsPreservePixelsWithoutAllocatingWrappers(float scale, float hover, int head)
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var expected = new SKBitmap(640, 64);
		using var actual = new SKBitmap(640, 64);
		using var reference = new SKCanvas(expected);
		using var canvas = new SKCanvas(actual);
		using var paint = new SKPaint { IsAntialias = true };
		reference.Clear(SKColors.Transparent);
		canvas.Clear(SKColors.Transparent);
		reference.Scale(scale);
		canvas.Scale(scale);
		var bars = new (float X, float Y, float Height, SKColor Color)[96];
		for (int i = 0; i < bars.Length; i++)
		{
			float height = MathF.Max(2.2f, (i % 13) / 12f * (12f + 4f * hover));
			var rect = SKRect.Create(2 + 3.2f * i, 16 - height / 2, 2.4f, height);
			using var round = new SKRoundRect(rect, MathF.Min(2.4f, height) / 2f);
			paint.Color = SKColors.CornflowerBlue.WithAlpha((byte)(i <= head ? 255 : i < head + 12 ? 112 : 56));
			reference.DrawRoundRect(round, paint);
			bars[i] = (rect.Left, rect.Top, height, paint.Color);
		}
		renderer.DrawRoundedBar(canvas, 0, 0, 1, 1, SKColors.Transparent);
		long before = GC.GetAllocatedBytesForCurrentThread();
		foreach (var (x, y, height, color) in bars)
			renderer.DrawRoundedBar(canvas, x, y, 2.4f, height, color);
		long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.InRange(bytes, 0, 512);
		Assert.True(expected.Bytes.AsSpan().SequenceEqual(actual.Bytes));
	}

	[Fact]
	public void MediaTimelinesShowHoverAndSeekToThePointerWhenDragged()
	{
		var now = DateTimeOffset.UnixEpoch;
		var media = MediaSnapshot.Empty with
		{
			Title = "Morning Light", HasSession = true, CanSeek = true,
			Timeline = new LyricMediaTimeline(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(4), now, false)
		};
		string[] styles = ["shape", "wave", "simple", "comet"];
		const int width = 360, height = 76;
		using var preview = new SKBitmap(width * 3, height * styles.Length);
		using var canvas = new SKCanvas(preview);
		canvas.Clear(SKColors.Black);
		for (int row = 0; row < styles.Length; row++)
		{
			using var renderer = new IslandRenderer(new IslandMetrics()) { ProgressBarStyle = styles[row], ReduceMotion = true };
			int cy = row * height + 36;
			for (int state = 0; state < 3; state++)
			{
				int x = state * width;
				renderer.PressedHit = state == 2 ? new Hit(IslandHit.Progress) : Hit.None;
				canvas.Save();
				canvas.Translate(x, 0);
				renderer.DrawMediaTimeline(canvas, SKRect.Create(0, cy - 126, width, 168), media, now, 1,
					state == 0 ? null : new SKPoint(259, cy));
				canvas.Restore();
				Assert.Equal(IslandHit.Progress, renderer.HitTest(259, cy).Kind);
				Assert.Equal(0.75, renderer.GetSeekFraction(259));
				Assert.Equal(state != 0, preview.GetPixel(x + 259, cy - 24) != SKColors.Black);
			}
			// At 50% the track is unplayed while hovering, then filled when dragged to 75%.
			int Peak(int x) => Enumerable.Range(x - 5, 11).Max(i => Enumerable.Range(cy - 6, 13).Max(j => (int)preview.GetPixel(i, j).Red));
			Assert.True(Peak(width * 2 + 180) > Peak(width + 180), styles[row]);
		}
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } directory)
		{
			Directory.CreateDirectory(directory);
			using var data = preview.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(directory, "media-timelines.png"), data.ToArray());
		}
	}

	[Fact]
	public void OverlayDistinguishesMissingSamplesFromZeroLoad()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var empty = StatsSnapshot.Empty;
		foreach (var metric in new[] { OverlayItem.Cpu, OverlayItem.Gpu, OverlayItem.Ram, OverlayItem.Fps })
		{
			var missing = renderer.GetOverlayReadout(metric, default, empty);
			Assert.Equal("–", missing.Value);
			Assert.Null(missing.Level);
		}

		var stats = empty with { Gpu = 0, TotalGb = 16 };
		foreach (var metric in new[] { OverlayItem.Cpu, OverlayItem.Gpu, OverlayItem.Ram })
		{
			var idle = renderer.GetOverlayReadout(metric, default, stats);
			Assert.Equal("0%", idle.Value);
			Assert.Equal(0f, idle.Level);
		}
		var fps = renderer.GetOverlayReadout(OverlayItem.Fps, new PanelContent { Fps = 0 }, empty);
		Assert.Equal("0", fps.Value);
		Assert.Null(fps.Level);
	}

	[Theory]
	[InlineData("classic")]
	[InlineData("outline")]
	[InlineData("bigdate")]
	[InlineData("stacked")]
	[InlineData("mono")]
	public void DateTileSurvivesStyleChangesAndReleasesIntermediatePixels(string style)
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var now = new DateTimeOffset(2026, 12, 14, 9, 32, 0, TimeSpan.Zero);
		using var first = Assert.IsType<TilePicture>(renderer.RenderDayClockPicture(now, 1f, 100, "white", style));
		var alternate = style == "stacked" ? "mono" : "stacked";
		var intermediate = Assert.IsType<TilePicture>(renderer.RenderDayClockPicture(now, 1.25f, 75, "white", alternate));
		intermediate.Dispose();
		Assert.Empty(intermediate.Pixels);
		using var last = Assert.IsType<TilePicture>(renderer.RenderDayClockPicture(now, 1f, 100, "white", style));
		Assert.Equal((first.Width, first.Height), (last.Width, last.Height));
		int byteCount = first.Width * first.Height * 4;
		Assert.True(first.Pixels.AsSpan(0, byteCount).ContainsAnyExcept((byte)0, (byte)1));
		Assert.True(first.Pixels.AsSpan(0, byteCount).SequenceEqual(last.Pixels.AsSpan(0, byteCount)));
	}

	[Fact]
	public void NotificationSlideTracksDistinctDeliveriesAndSettlesWithoutRestarting()
	{
		using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = false };
		var first = new NotificationItem(7, "Mail", "", "Review", "Ready", null);
		var second = first with { };
		Assert.Equal(0f, renderer.AdvanceNotificationSlide(first, 0, 1f, 0f));
		Assert.Equal(1f, renderer.AdvanceNotificationSlide(second, 1, 1f, 0f));
		float halfway = renderer.AdvanceNotificationSlide(second, 1, 1f, 0.05f);
		Assert.InRange(halfway, 0.44f, 0.46f);
		Assert.True(renderer.NeedsRedraw);
		Assert.Equal(0f, renderer.AdvanceNotificationSlide(second, 1, 1f, 0.3f));
		Assert.Equal(-1f, renderer.AdvanceNotificationSlide(first, 0, 1f, 0f));
	}

	[Fact]
	public void NotificationSlideRespectsHudFadeAndReducedMotion()
	{
		using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = false };
		var first = new NotificationItem(7, "Mail", "", "Review", "Ready", null);
		renderer.AdvanceNotificationSlide(first, 0, 1f, 0f);
		Assert.Equal(0f, renderer.AdvanceNotificationSlide(first with { Id = 8 }, 1, 0.5f, 0f));
		renderer.ReduceMotion = true;
		Assert.Equal(0f, renderer.AdvanceNotificationSlide(first, 0, 1f, 0f));
	}

	[Theory]
	[InlineData(-1, false, 0, 1)]
	[InlineData(0, true, 0, 1)]
	[InlineData(0.1, true, -2.5, 0.5)]
	[InlineData(0.2, false, 12, 0)]
	[InlineData(0.52, false, 0, 1)]
	public void TitleTransitionSeparatesTheOutgoingAndIncomingTracks(float elapsed, bool oldTitle, float y, float alpha)
	{
		var frame = IslandRenderer.TrackTransition(elapsed);
		Assert.Equal(oldTitle, frame.Outgoing);
		Assert.Equal(y, frame.Offset, 4);
		Assert.Equal(alpha, frame.Opacity, 4);
	}

	[Theory]
	[InlineData(IslandHit.VolumeSlider, 45, 0, 1)]
	[InlineData(IslandHit.BrightnessSlider, 45, 80, 0.2)]
	[InlineData(IslandHit.NightLightStrength, 40, 50, 0.4)]
	[InlineData(IslandHit.MusicVolume, 7, 60, 0)]
	[InlineData(IslandHit.MusicVolume, 50, 60, 0.5)]
	[InlineData(IslandHit.MusicVolume, 120, 60, 1)]
	public void SliderUsesItsOwnAxisAndThumbInset(IslandHit kind, float x, float y, float expected)
	{
		Assert.Equal(expected, IslandRenderer.SliderFraction(kind, SKRect.Create(100, 100), new SKPoint(x, y)), 5);
		Assert.Equal(-1, IslandRenderer.SliderFraction(kind, SKRect.Empty, default));
	}

	[Fact]
	public void PreviewNeverCutsAnEmojiOrCombiningSequenceAtTheCharacterLimit()
	{
		string prefix = new('a', 599);
		Assert.Equal(prefix, IslandRenderer.PreviewPrefix(prefix + "👩‍💻", 600));
		Assert.Equal(prefix, IslandRenderer.PreviewPrefix(prefix + "e\u0301", 600));
		Assert.Equal(prefix + "好", IslandRenderer.PreviewPrefix(prefix + "好啊", 600));
	}

	[Fact]
	public void ReloadingFontsKeepsPreviewWrappingAndEmptyLinesIntact()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var font = new SKFont(SKTypeface.Default, 14);
		Assert.Equal(["first", "", "next"], renderer.WrapPreviewText("first\r\n\nnext\n", font, 130, 5));
		Assert.Empty(renderer.WrapPreviewText("abc", font, 40, 0));
		Assert.Equal(["👩‍💻", "e\u0301", "好"], renderer.WrapPreviewText("👩‍💻e\u0301好", font, 0, 4));
		renderer.ReloadFonts();
		const string path = "a/b/something-long.txt";
		var lines = renderer.WrapPreviewText(path, font, font.MeasureText("a/b/so"), 20);
		Assert.Equal("a/b/", lines[0]);
		Assert.Equal(path, string.Concat(lines));
	}
}
