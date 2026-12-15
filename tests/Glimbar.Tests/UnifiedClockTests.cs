using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;
using static Glimbar.Tests.IslandFrameSample;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class UnifiedClockTests
{
	[Fact]
	public void OnlyClockIsSelectableAndDrawingIdsDoNotBecomeSelections()
	{
		Assert.Single(WidgetListNormalizer.AllTiles, tile => tile == WidgetTiles.Clock);
		Assert.Equal([WidgetTiles.Clock, WidgetTiles.Timer],
			WidgetListNormalizer.Parse(["DayClock", "Clock", "AnalogClock", "Clock", "Timer"], WidgetTiles.None));
		var layout = new IslandController.DesktopWidgetLayout();
		layout.Update([new("DayClock", 0, 0), new("AnalogClock@2", 1, 1)]);
		layout.UpdateVisibility(new() { ["DayClock"] = (1, true), ["AnalogClock@2"] = (1, true) });
		Assert.Equal(WidgetTiles.None, layout.Configured | layout.Visible);
		foreach (var id in new[] { WidgetTiles.AnalogClock, WidgetTiles.DayClock })
		{
			Assert.DoesNotContain(id, WidgetListNormalizer.AllTiles);
			Assert.Empty(WidgetListNormalizer.Toggle([], id));
			Assert.Empty(IslandWindowHost.ToggleWidget([], id));
		}
	}

	[Theory]
	[InlineData("world", "world")]
	[InlineData("analog", "analog")]
	[InlineData("date", "date")]
	[InlineData("unknown", "world")]
	[InlineData(null, "world")]
	public void StoredClockKeepsCityAndLayoutOptions(string? style, string expected)
	{
		var before = new AppSettings
		{
			ClockStyle = style!, WorldClockCity = "London", WorldClockCity2 = "Tokyo", WorldClockCity3 = "Sydney",
			DayClockStyle = "mono", DayClockColor = "#00AAFF", DayClockSize = 155,
			ChosenWidgets = ["Clock"], DesktopWidgets = [new("Clock@2", -460, 37, 125)]
		};
		var json = JsonSerializer.Serialize(before, AppJsonSerializerContext.Default.AppSettings);
		var settings = Assert.IsType<AppSettings>(AppSettings.ParseStoredJson(json));
		Assert.Equal(expected, settings.ClockStyle);
		Assert.Equal(("London", "Tokyo", "Sydney"), (settings.WorldClockCity, settings.WorldClockCity2, settings.WorldClockCity3));
		Assert.Equal(("mono", "#00AAFF", 155), (settings.DayClockStyle, settings.DayClockColor, settings.DayClockSize));
		Assert.Equal(WidgetTiles.Clock, Assert.Single(settings.GetSelectedWidgets()));
		Assert.Equal(before.DesktopWidgets, settings.DesktopWidgets);
	}

	[Fact]
	public void SwitchingFacesRedrawsEachCopyInPlaceAndChangesBackdropPolicy()
	{
		var original = new DesktopWidget("Clock", -840, 22, 140);
		var settings = IslandController.PlaceWidgetOnMonitor(new() { DesktopWidgets = [original] }, "Clock", 16, 56, _ => false);
		Assert.Equal(new DesktopWidget("Clock@2", 16, 56), settings.DesktopWidgets[1]);
		var layout = new IslandController.DesktopWidgetLayout();
		layout.Update(settings.DesktopWidgets, clockStyle: "world");
		foreach (var (style, face) in new[] { ("date", WidgetTiles.DayClock), ("analog", WidgetTiles.AnalogClock), ("world", WidgetTiles.Clock) })
		{
			var previous = layout.Items;
			Assert.True(layout.Update(settings.DesktopWidgets, clockStyle: style));
			Assert.False(layout.Update(settings.DesktopWidgets, clockStyle: style));
			var rendered = new Dictionary<string, double> { ["Timer"] = 1, ["Clock"] = 1, ["Clock@2"] = 1 };
			Assert.False(layout.InvalidateEdits(previous, rendered));
			Assert.Equal("Timer", Assert.Single(rendered).Key);
			Assert.Equal(WidgetTiles.Clock, layout.Configured);
			layout.UpdateVisibility(new() { ["Clock"] = (1, true), ["Clock@2"] = (1, true) });
			Assert.Equal(face, layout.Visible);
			Assert.Equal(style == "world", layout.HasBackdropTiles);
			Assert.Equal(style != "world", WidgetTypeRules.IsStandalone("Clock", style));
			Assert.Equal(new IslandController.DesktopTile("Clock", face, -840, 22, 140, null), layout.Items[0]);
			Assert.Equal(new IslandController.DesktopTile("Clock@2", face, 16, 56, null, null), layout.Items[1]);
		}
	}

	[Fact]
	public void ExpandedIslandAndPreviewDrawTheSelectedFaceAndKeepTheClockHit()
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SetMediaSessionAvailable(true);
		controller.SelectPanel(CardPanel.Widgets);
		controller.SetOpenRequested(true);
		controller.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		float width = metrics.ExpandedWidth + 2 * metrics.StagePadding;
		using var bitmap = new SKBitmap((int)(width * 2), (int)((metrics.WidgetsHeight + 2 * metrics.TopOffset) * 2));
		using var canvas = new SKCanvas(bitmap);
		var cities = new IslandController.WidgetCityCache().Resolve("London", "Tokyo", "Sydney", Now.Offset);
		Assert.Equal(["London", "Tokyo", "Sydney"], cities.Cities.Select(city => city.City));
		var content = CreateWidgetContent() with { Widgets = [WidgetTiles.Clock, WidgetTiles.Timer, WidgetTiles.Weather, WidgetTiles.Stats] };
		var frames = new List<byte[]>();
		foreach (var style in new[] { "world", "analog", "date" })
		{
			content.Extras = new WidgetExtras { City = cities.City, Cities = cities.Cities, ClockStyle = style };
			canvas.Clear(SKColors.Transparent);
			renderer.DrawFrame(canvas, 2, width, controller, Playing, null, default, content, Now, 2);
			Assert.Equal(new Hit(IslandHit.WidgetSettings, (int)WidgetTiles.Clock), renderer.HitTest(width / 2 - 84, metrics.TopOffset + 60));
			var pixels = bitmap.Bytes;
			Assert.DoesNotContain(frames, earlier => earlier.AsSpan().SequenceEqual(pixels));
			frames.Add(pixels);
			SavePreview(bitmap, $"island-clock-{style}.png");

			using var preview = Assert.IsType<TilePicture>(renderer.RenderWidgetPicture(WidgetTiles.Clock, content, Now, 2));
			var face = WidgetTypeRules.ForDisplay(WidgetTiles.Clock, style);
			using var reference = Assert.IsType<TilePicture>(renderer.RenderWidgetPicture(face, content with
			{
				Extras = content.Extras with { ClockStyle = "world" }
			}, Now, 2, desktop: new DesktopView()));
			Assert.True(Pixels(preview).SequenceEqual(Pixels(reference)));
			if (style != "world") continue;
			using var single = Assert.IsType<TilePicture>(renderer.RenderWidgetPicture(WidgetTiles.Clock,
				content with { Extras = new WidgetExtras { City = cities.City } }, Now, 2, desktop: new DesktopView()));
			Assert.False(Pixels(single).SequenceEqual(Pixels(preview)));
			SavePicture(preview, "desktop-clock-world");
			SavePicture(single, "desktop-clock-single");
		}
	}

	[Fact]
	public void StandaloneFacesDrawOnTransparentBackgroundsAndKeepAllFiveDateLayouts()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var frames = new List<byte[]>();
		using var analog = Assert.IsType<TilePicture>(renderer.RenderAnalogClockPicture(Now, 1, 150, "teal"));
		Assert.Equal((279, 279), (analog.Width, analog.Height));
		CheckFrame(analog, "analog");
		foreach (var (key, _) in DatePartFormatter.StylePresets)
		{
			using var picture = Assert.IsType<TilePicture>(renderer.RenderDayClockPicture(Now, 1, 100, "teal", key));
			CheckFrame(picture, key);
		}
		Assert.Equal(6, frames.Count);

		void CheckFrame(TilePicture picture, string key)
		{
			Assert.InRange(picture.Pixels[3], 0, 1);
			Assert.True(Pixels(picture).ContainsAnyExcept((byte)0, (byte)1));
			Assert.DoesNotContain(frames, previous => Pixels(picture).SequenceEqual(previous));
			frames.Add(Pixels(picture).ToArray());
			SavePicture(picture, "desktop-clock-" + key);
		}
	}

	private static ReadOnlySpan<byte> Pixels(TilePicture frame) => frame.Pixels.AsSpan(0, frame.Width * frame.Height * 4);

	private static void SavePicture(TilePicture frame, string name)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory) return;
		Directory.CreateDirectory(directory);
		using var image = SKImage.FromPixelCopy(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul),
			frame.Pixels, frame.Width * 4);
		using var data = image.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(Path.Combine(directory, name + ".png"), data.ToArray());
	}
}
