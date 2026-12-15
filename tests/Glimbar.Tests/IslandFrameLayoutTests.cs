using System.Globalization;
using System.IO;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

internal static class IslandFrameSample
{
	public static readonly DateTimeOffset Now = new(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(8));
	public static MediaSnapshot Playing => MediaSnapshot.Empty with { HasSession = true, IsPlaying = true, Title = "Sunset" };

	public static PanelContent CreateWidgetContent() => new()
	{
		Widgets = [WidgetTiles.Date, WidgetTiles.Timer, WidgetTiles.Weather, WidgetTiles.Stats],
		Timer = new FocusTimer(), Events = [], Reminders = new([], false, Now), Ticker = [], TickerStatus = "",
		Weather = WeatherSnapshot.Empty with { Place = "上海", Temperature = 12, High = 15, Low = 8, At = Now },
		Stats = new(21, 15, 47, 302000, 48000, 7.52, 16)
	};

	public static SKImage CreateCover()
	{
		using var cover = new SKBitmap(24, 24);
		cover.Erase(SKColors.CornflowerBlue);
		using var art = new SKCanvas(cover);
		using var paint = new SKPaint { Color = SKColors.Orange };
		art.DrawRect(0, 12, 24, 12, paint);
		return SKImage.FromBitmap(cover);
	}

	public static void SavePreview(SKBitmap bitmap, string file)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory) return;
		Directory.CreateDirectory(directory);
		using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(Path.Combine(directory, file), data.ToArray());
	}
}

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandFrameLayoutTests
{
	[Theory]
	[InlineData(1f)]
	[InlineData(1.5f)]
	[InlineData(2f)]
	public void CompactFrameShowsTheBottomOfTheAlbumCover(float dpi)
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var artwork = CreateCover();
		float stageWidth = metrics.CompactWidth + 2 * metrics.StagePadding;
		using var bitmap = new SKBitmap((int)(stageWidth * dpi), (int)((metrics.CompactHeight + 2 * metrics.TopOffset) * dpi));
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, dpi, stageWidth, controller, Playing, artwork, default,
			new PanelContent { Timer = new FocusTimer() }, Now, 1);
		SavePreview(bitmap, $"compact-{dpi * 100:0}.png");

		var bounds = renderer.GetWindowShape(controller, stageWidth).Rect;
		Assert.Equal((metrics.CompactWidth, metrics.CompactHeight), (bounds.Width, bounds.Height));
		float x = bounds.Left + controller.CompactArtworkInset + metrics.CompactArtSize / 2;
		float y = bounds.MidY + metrics.CompactArtSize / 2 - 2;
		Assert.Equal(SKColors.Orange, bitmap.GetPixel((int)(x * dpi), (int)(y * dpi)));
		Assert.Equal(IslandHit.Body, renderer.HitTest(x, y).Kind);
	}

	[Theory]
	[InlineData(1f, 1f)]
	[InlineData(1.5f, 1f)]
	[InlineData(2f, 1f)]
	[InlineData(1.5f, 0.8f)]
	[InlineData(1.5f, 1.3f)]
	public void ExpandedFrameFitsBothWidgetRowsAndMapsTheirControls(float dpi, float openScale)
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SetMediaSessionAvailable(true);
		controller.SnapToTargets();
		controller.SelectPanel(CardPanel.Widgets);
		controller.SetOpenRequested(true);
		for (int frame = 0; frame < 90; frame++) controller.AdvanceAnimations(1f / 60);
		Assert.False(controller.IsAnimating);
		float stageWidth = metrics.ExpandedWidth * openScale + 2 * metrics.StagePadding;
		float stageHeight = metrics.WidgetsHeight * openScale + 2 * metrics.TopOffset;
		using var bitmap = new SKBitmap((int)MathF.Ceiling(stageWidth * dpi), (int)MathF.Ceiling(stageHeight * dpi));
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		var culture = CultureInfo.CurrentCulture;
		string language = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
			GlimbarLocalization.SetLanguage("zh-Hans");
			using var renderer = new IslandRenderer(metrics) { ReduceMotion = true, OpenScale = openScale };
			renderer.DrawFrame(canvas, dpi, stageWidth, controller, Playing, null, default, CreateWidgetContent(), Now, 2);
			SavePreview(bitmap, $"widgets-{dpi * 100:0}-{openScale * 100:0}.png");

			var bounds = renderer.GetWindowShape(controller, stageWidth).Rect;
			Assert.Equal(metrics.ExpandedWidth * openScale, bounds.Width, 3);
			Assert.Equal(metrics.WidgetsHeight * openScale, bounds.Height, 3);
			float X(float offset) => stageWidth / 2 + offset * openScale;
			float Y(float offset) => metrics.TopOffset + offset * openScale;
			Assert.Equal(IslandHit.Tab, renderer.HitTest(X(0), Y(13)).Kind);
			Assert.Equal(IslandHit.TimerToggle, renderer.HitTest(X(87), Y(82)).Kind);
			foreach (var (offset, tile) in new[] { (-94, WidgetTiles.Weather), (94, WidgetTiles.Stats) })
			{
				float x = X(offset), y = Y(170);
				Assert.Equal(new Hit(IslandHit.WidgetSettings, (int)tile), renderer.HitTest(x, y));
				var tilePixel = bitmap.GetPixel((int)(x * dpi), (int)(y * dpi));
				var gapPixel = bitmap.GetPixel((int)(X(0) * dpi), (int)(y * dpi));
				Assert.True(tilePixel.Red > gapPixel.Red);
			}
		}
		finally
		{
			CultureInfo.CurrentCulture = culture;
			GlimbarLocalization.SetLanguage(language);
		}
	}
}
