using System.IO;
using System.Reflection;
using Glimbar.Core.Common;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Windows;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarOverlayRendererTests
{
	[Theory]
	[InlineData(IslandSide.Top, 2f, 3f, 2f, 3f)]
	[InlineData(IslandSide.Bottom, 2f, 3f, 2f, 3f)]
	[InlineData(IslandSide.Left, 2f, 3f, -3f, 2f)]
	[InlineData(IslandSide.Right, 2f, 3f, 3f, 2f)]
	public void GetEdgeTransform_MapsPointsForEachTaskbarEdge(
		IslandSide edge, float x, float y, float expectedX, float expectedY)
	{
		SKPoint mapped = TaskbarOverlayRenderer.GetEdgeTransform(edge).MapPoint(new SKPoint(x, y));

		Assert.Equal(expectedX, mapped.X);
		Assert.Equal(expectedY, mapped.Y);
	}

	[Fact]
	public void GetBarBounds_CentersBarAndKeepsIslandInsetAtScaledPixelBoundaries()
	{
		SKRect bounds = TaskbarOverlayRenderer.GetBarBounds(960f, 1024f, 300f, 1.5f, 8f);

		Assert.Equal(new SKRect(330f, 970f, 630f, 1016f), bounds);
	}

	[Fact]
	public void GetDockLift_UsesTheDockSwellLiftAndAcceptsNoSwell()
	{
		Assert.Equal(0f, TaskbarOverlayRenderer.GetDockLift(null, 100f));

		var swell = new Glimbar.Core.Common.DockSwell(
			Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), extra: 0f, peak: 0.5f, middle: 100f);

		Assert.Equal(12f, TaskbarOverlayRenderer.GetDockLift(swell, 100f));
		Assert.Equal(0f, TaskbarOverlayRenderer.GetDockLift(swell, 235f));
	}

	[Fact]
	public void GetFittedTrayIcon_ReturnsOriginalForInvalidOrAlreadyFittedSize()
	{
		using SKImage image = CreateImage(3, 3, SKColors.White);

		Assert.Same(image, TaskbarOverlayRenderer.GetFittedTrayIcon(image, 0));
		Assert.Same(image, TaskbarOverlayRenderer.GetFittedTrayIcon(image, 3));
	}

	[Fact]
	public void GetFittedTrayIcon_ResizesToSquareAndReusesTheFittedImage()
	{
		using SKImage image = CreateImage(2, 1, SKColors.White, SKColors.Black);

		SKImage fitted = TaskbarOverlayRenderer.GetFittedTrayIcon(image, 8);

		Assert.NotSame(image, fitted);
		Assert.Equal(8, fitted.Width);
		Assert.Equal(8, fitted.Height);
		Assert.Same(fitted, TaskbarOverlayRenderer.GetFittedTrayIcon(image, 8));
	}

	[Fact]
	public void GetFittedTrayIcon_KeepsDistinctSizesForDockMagnification()
	{
		using SKImage image = CreateImage(16, 16, SKColors.White);

		SKImage normal = TaskbarOverlayRenderer.GetFittedTrayIcon(image, 16);
		SKImage enlarged = TaskbarOverlayRenderer.GetFittedTrayIcon(image, 22);

		Assert.Same(image, normal);
		Assert.Equal(22, enlarged.Width);
		Assert.Equal(22, enlarged.Height);
		Assert.Same(enlarged, TaskbarOverlayRenderer.GetFittedTrayIcon(image, 22));
		Assert.Same(image, TaskbarOverlayRenderer.GetFittedTrayIcon(image, 16));
	}

	[Fact]
	public void DockSwell_MagnifiesEveryRightSideSlotAndKeepsContentInsideItsSlot()
	{
		using SKImage trayIcon = CreateImage(16, 16, new SKColor(120, 230, 80));
		using var renderer = new TaskbarOverlayRenderer();
		var scene = new TaskbarScene(
			[],
			new Dictionary<string, SKImage>(),
			[
				new TrayIconState("qq", "QQ", trayIcon, true),
				new TrayIconState("hidden", "Hidden", trayIcon, false),
			],
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 79, false),
			TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0),
			_ => false,
			input: new LanguageTag.LanguageTagValue("ENG", "US"));
		var layout = renderer.BuildArrangement(scene);
		const float layoutWidth = 520f;
		const float layoutHeight = 160f;
		float origin = TaskbarOverlayRenderer.GetSlotOriginX(layoutWidth, layout, 1f);

		using SKBitmap baseline = RenderRightSide(renderer, scene, layout, layoutWidth, layoutHeight, null);
		int barTop = (int)MathF.Round(layoutHeight - TaskbarOverlayRenderer.BarHeightDip);
		foreach (TaskbarSlotKind kind in new[]
		{
			TaskbarSlotKind.TrayMore, TaskbarSlotKind.Tray, TaskbarSlotKind.Input,
			TaskbarSlotKind.Quick, TaskbarSlotKind.Clock, TaskbarSlotKind.Bell,
		})
		{
			int index = 0;
			while (index < layout.Slots.Count && layout.Slots[index].Slot.Kind != kind)
			{
				index++;
			}
			if (index == layout.Slots.Count)
			{
				index = -1;
			}
			Assert.True(index >= 0, $"Missing slot kind {kind}");
			PlacedSlot placed = layout.Slots[index];
			DockSwell swell = TaskbarLayoutMetrics.BuildDockSwell(layout, placed.X + placed.Slot.Width / 2f, 1f, 140);
			using SKBitmap magnified = RenderRightSide(renderer, scene, layout, layoutWidth, layoutHeight, swell);

			var normalBounds = new SKRectI(
				(int)MathF.Ceiling(origin + placed.X) + 2,
				barTop + 4,
				(int)MathF.Floor(origin + placed.X + placed.Slot.Width) - 2,
				barTop + (int)TaskbarOverlayRenderer.BarHeightDip - 4);
			var enlargedBounds = new SKRectI(
				(int)MathF.Ceiling(origin + swell.Offsets[index]) + 2,
				normalBounds.Top,
				(int)MathF.Floor(origin + swell.Offsets[index] + swell.Widths[index]) - 2,
				barTop + (int)TaskbarOverlayRenderer.BarHeightDip - 4);
			int normalInk = CountBrightPixels(baseline, normalBounds);
			int enlargedInk = CountBrightPixels(magnified, enlargedBounds);
			Assert.True(normalInk > 10, $"Expected {kind} to draw visible content at rest, got {normalInk}.");
			Assert.True(enlargedInk > normalInk * 1.15f,
				$"Expected {kind} to grow when the pointer is over it, got {normalInk} -> {enlargedInk} pixels.");
		}

		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			foreach (TaskbarSlotKind kind in new[] { TaskbarSlotKind.Tray, TaskbarSlotKind.Input, TaskbarSlotKind.Quick, TaskbarSlotKind.Clock, TaskbarSlotKind.Bell })
			{
				PlacedSlot placed = Assert.Single(layout.Slots, entry => entry.Slot.Kind == kind);
				using SKBitmap preview = RenderRightSide(renderer, scene, layout, layoutWidth, layoutHeight,
					TaskbarLayoutMetrics.BuildDockSwell(layout, placed.X + placed.Slot.Width / 2f, 1f, 140));
				using SKData png = preview.Encode(SKEncodedImageFormat.Png, 100);
				File.WriteAllBytes(Path.Combine(renderDirectory, $"dock-swell-{kind.ToString().ToLowerInvariant()}.png"), png.ToArray());
			}
		}
	}

	[Theory]
	[InlineData(220, 225, 222, true)]
	[InlineData(255, 32, 32, false)]
	public void ShouldTintOnLightSurface_DistinguishesBrightNeutralAndColoredIcons(
		byte red, byte green, byte blue, bool expected)
	{
		using SKImage image = CreateImage(3, 2, new SKColor(red, green, blue));

		Assert.Equal(expected, TaskbarOverlayRenderer.ShouldTintOnLightSurface(image));
	}

	[Fact]
	public void ShouldTintOnLightSurface_IgnoresTransparentPixelsWhenCountingVisibleIconContent()
	{
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(3, 2));
		for (int y = 0; y < bitmap.Height; y++)
		{
			for (int x = 0; x < bitmap.Width; x++)
			{
				bitmap.SetPixel(x, y, x < 2 ? new SKColor(240, 240, 240) : SKColors.Transparent);
			}
		}
		using SKImage image = SKImage.FromBitmap(bitmap);

		Assert.False(TaskbarOverlayRenderer.ShouldTintOnLightSurface(image));
	}

	[Fact]
	public void QuickStatusGeometry_SeparatesIconsAndReservesSpaceForBatteryPercentage()
	{
		var geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();

		Assert.Equal(52f, geometry.GetStatusWidth(false));
		Assert.Equal(113f, geometry.GetStatusWidth(true));
		Assert.Equal(20f, geometry.GetGlyphWidth((int)QuickPart.Battery));
		Assert.Equal(QuickPart.Network, geometry.HitTestPart(10f, true));
		Assert.Equal(QuickPart.Volume, geometry.HitTestPart(27f, true));
		Assert.Equal(QuickPart.Volume, geometry.HitTestPart(46f, true));
		Assert.Equal(QuickPart.Battery, geometry.HitTestPart(52f, true));
		Assert.Equal(QuickPart.Battery, geometry.HitTestPart(100f, true));
		Assert.Equal(QuickPart.Network, geometry.HitTestPart(10f, false));
		Assert.Equal(QuickPart.Volume, geometry.HitTestPart(100f, false));
	}

	[Theory]
	[InlineData(false, 0f, false)]
	[InlineData(false, 0.05f, false)]
	[InlineData(false, 0.75f, false)]
	[InlineData(false, 0.75f, true)]
	[InlineData(true, 0.75f, false)]
	public void DrawQuickStatus_RendersVectorIconsAndBatteryPercentage(bool powered, float volume, bool muted)
	{
		using var renderer = new TaskbarOverlayRenderer();
		var status = new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), volume, muted, true, 79, powered, powered);
		using SKBitmap pixels = RenderQuickStatus(renderer, status);

		Assert.True(CountVisiblePixels(pixels, 4, 24) > 0);
		Assert.True(CountVisiblePixels(pixels, 28, 48) > 0);
		Assert.True(CountVisiblePixels(pixels, 54, 76) > 0);
		Assert.True(CountVisiblePixels(pixels, 77, 113) > 0);
		Assert.Equal(powered, CountPixels(pixels, 54, 76, pixel => pixel.Green > pixel.Red + 20) > 0);
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			using SKData png = pixels.Encode(SKEncodedImageFormat.Png, 100);
			string state = (muted ? "muted" : volume < 0.34f ? "low-volume" : "volume") + (powered ? "-charging" : "");
			File.WriteAllBytes(Path.Combine(renderDirectory, $"status-{state}.png"), png.ToArray());
		}
	}

	[Fact]
	public void BatteryPercentage_ChangesLabelAndLowChargeRetainsWarningColor()
	{
		using var renderer = new TaskbarOverlayRenderer();
		using SKBitmap ninetyNine = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 99, false));
		using SKBitmap low = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 14, false));

		Assert.True(CountDifferentPixels(ninetyNine, low, 77, 113) > 0);
		Assert.Equal(0, CountPixels(ninetyNine, 54, 76, pixel => pixel.Alpha > 0 && pixel.Red > 240 && pixel.Green is > 120 and < 190));
		Assert.True(CountPixels(low, 54, 76, pixel => pixel.Alpha > 0 && pixel.Red > 240 && pixel.Green is > 120 and < 190) > 0);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(9)]
	[InlineData(79)]
	[InlineData(100)]
	public void BatteryPercentage_FitsReservedLabelWidth(int percent)
	{
		using var renderer = new TaskbarOverlayRenderer();
		using SKBitmap pixels = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, percent, true));

		Assert.True(CountVisiblePixels(pixels, 77, 113) > 0);
		Assert.Equal(0, CountVisiblePixels(pixels, 113, pixels.Width));
	}

	[Fact]
	public void ChargingBolt_RisesAboveTheWindowRim()
	{
		using var renderer = new TaskbarOverlayRenderer();
		using SKBitmap charging = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 79, true, true));
		using SKBitmap discharging = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 79, false));

		Assert.True(CountVisiblePixels(charging, 60, 70, 14, 18) > 0);
		Assert.Equal(0, CountVisiblePixels(discharging, 60, 70, 14, 18));
		Assert.True(CountVisiblePixels(discharging, 74, 76) > 0);
	}

	[Fact]
	public void TrayHoverTooltip_ShowsTitleWithoutTheLegacyTrayIcon()
	{
		using SKImage trayIcon = CreateImage(16, 16, new SKColor(120, 230, 80));
		using var renderer = new TaskbarOverlayRenderer();
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [new TrayIconState("qq", "QQ", trayIcon, true)],
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, false, 0, false), TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0), _ => false);
		var layout = renderer.BuildArrangement(scene);
		var trayEntry = Assert.Single(layout.Slots, entry => entry.Slot.Kind == TaskbarSlotKind.Tray);
		float origin = TaskbarOverlayRenderer.GetSlotOriginX(360f, layout, 1f);
		float anchor = origin + trayEntry.X + trayEntry.Slot.Width / 2f;
		var pointer = new TaskbarPointer(-1, -1, "QQ", anchor);
		using var bitmap = new SKBitmap(360, 140);
		using (var canvas = new SKCanvas(bitmap))
		{
			renderer.DrawTaskbar(canvas, 1f, 360f, 140f, scene, layout, layout.Width, pointer);
		}

		int iconPixels = 0, titlePixels = 0;
		for (int y = 30; y < 92; y++)
		for (int x = 0; x < bitmap.Width; x++)
		{
			SKColor pixel = bitmap.GetPixel(x, y);
			if (pixel.Green > 200 && pixel.Red < 160 && pixel.Blue < 140) iconPixels++;
			if (pixel.Red > 225 && pixel.Green > 225 && pixel.Blue > 225) titlePixels++;
		}
		Assert.Equal(0, iconPixels);
		Assert.True(titlePixels > 20, $"Expected the tooltip title to be drawn, got {titlePixels} pixels.");
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(renderDirectory, "tray-hover.png"), png.ToArray());
		}
	}

	[Fact]
	public void TrayHoverTooltipWrapsAppLinesLikeWindows()
	{
		using SKImage trayIcon = CreateImage(16, 16, new SKColor(120, 230, 80));
		using var renderer = new TaskbarOverlayRenderer();
		renderer.IsIslandStyle = true;
		const string tip = "QQ: 1836616105\n声音: 关闭\n消息提醒框: 关闭\n会话消息: 任务栏头像不闪动";
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [new TrayIconState("qq", tip, trayIcon, true)],
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, false, 0, false), TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0), _ => false);
		var layout = renderer.BuildArrangement(scene);
		var trayEntry = Assert.Single(layout.Slots, entry => entry.Slot.Kind == TaskbarSlotKind.Tray);
		float anchor = TaskbarOverlayRenderer.GetSlotOriginX(400f, layout, 1f) + trayEntry.X + trayEntry.Slot.Width / 2f;
		var pointer = new TaskbarPointer(-1, -1, tip, anchor);
		int overlayHeight = (int)(TaskbarOverlayRenderer.BarHeightDip + TaskbarOverlayRenderer.IslandInsetDip
			+ TaskbarOverlayRenderer.HorizontalOverlayExtraDepthDip);
		using var bitmap = new SKBitmap(400, overlayHeight);
		using (var canvas = new SKCanvas(bitmap))
		{
			renderer.DrawTaskbar(canvas, 1f, 400f, overlayHeight, scene, layout, layout.Width, pointer);
		}

		SKColor dark = new(32, 32, 36);
		int darkRows = 0, darkColumns = 0;
		var rows = new bool[bitmap.Height];
		var columns = new bool[bitmap.Width];
		for (int y = 0; y < bitmap.Height; y++)
		for (int x = 0; x < bitmap.Width; x++)
		{
			SKColor pixel = bitmap.GetPixel(x, y);
			if (Math.Abs(pixel.Red - dark.Red) > 6 || Math.Abs(pixel.Green - dark.Green) > 6 || Math.Abs(pixel.Blue - dark.Blue) > 6) continue;
			rows[y] = true;
			columns[x] = true;
		}
		for (int y = 0; y < bitmap.Height; y++) darkRows += rows[y] ? 1 : 0;
		for (int x = 0; x < bitmap.Width; x++) darkColumns += columns[x] ? 1 : 0;
		Assert.False(rows[0], "The full multi-line tooltip must remain inside the overlay surface.");
		Assert.True(darkRows >= 60, $"Expected a multi-line card, got {darkRows} rows.");
		Assert.InRange(darkColumns, 150, 320);
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(renderDirectory, "tray-hover-multiline.png"), png.ToArray());
		}
		var labelState = typeof(TaskbarOverlayRenderer)
			.GetField("_pointerLabel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer)!;
		Assert.Equal(tip, labelState.GetType().GetField("Item1")!.GetValue(labelState)!.ToString());
		Assert.Equal(tip, labelState.GetType().GetField("Item3")!.GetValue(labelState)!.ToString());
	}

	[Fact]
	public void WrapPointerLabel_KeepsAppLinesAndWrapsOverlongTextWithoutEllipsis()
	{
		static float Measure(string text) => text.EnumerateRunes().Sum(rune => rune.Value > 0x2E80 ? 10f : 6f);
		const string tip = "QQ: 1836616105\n声音: 关闭\n消息提醒框: 关闭\n会话消息: 任务栏头像不闪动";

		string[] expectedTip = ["QQ: 1836616105", "声音: 关闭", "消息提醒框: 关闭", "会话消息: 任务栏头像不闪动"];
		Assert.Equal(expectedTip, TaskbarOverlayRenderer.WrapPointerLabel(tip, 500f, Measure));
		string[] expectedCrlf = ["第一行", "第二行"];
		Assert.Equal(expectedCrlf, TaskbarOverlayRenderer.WrapPointerLabel("第一行\r\n第二行\r\n", 500f, Measure));

		const string longLine = "Windows 原生托盘提示会保留换行，并在达到最大宽度后自动折行显示完整内容";
		IReadOnlyList<string> wrapped = TaskbarOverlayRenderer.WrapPointerLabel(longLine, 100f, Measure);
		Assert.True(wrapped.Count > 1);
		Assert.All(wrapped, line => Assert.True(Measure(line) <= 100f, $"Line too wide: {line}"));
		Assert.All(wrapped, line => Assert.DoesNotContain("…", line));
		Assert.DoesNotContain(wrapped, line => line.StartsWith('，'));
		Assert.Equal(longLine.Replace(" ", ""), string.Concat(wrapped).Replace(" ", ""));

		IReadOnlyList<string> token = TaskbarOverlayRenderer.WrapPointerLabel("abcdefghijklmnopqrstuvwxyz", 50f, Measure);
		Assert.All(token, line => Assert.True(Measure(line) <= 50f));
		Assert.Equal("abcdefghijklmnopqrstuvwxyz", string.Concat(token));
	}

	[Fact]
	public void TrayHoverTooltipWrapsOverlongSingleLineInsideWindowsWidth()
	{
		using SKImage trayIcon = CreateImage(16, 16, new SKColor(120, 230, 80));
		using var renderer = new TaskbarOverlayRenderer();
		const string tip = "Windows 原生托盘提示会保留应用写入的换行，并在超过最大宽度后自动折行显示完整内容，不会像旧版那样把多行压成一行再截断。";
		var scene = new TaskbarScene([], new Dictionary<string, SKImage>(), [new TrayIconState("qq", tip, trayIcon, true)],
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, false, 0, false), TaskbarExtras.Empty,
			new DateTime(2026, 12, 15, 12, 30, 0), _ => false);
		var layout = renderer.BuildArrangement(scene);
		var trayEntry = Assert.Single(layout.Slots, entry => entry.Slot.Kind == TaskbarSlotKind.Tray);
		float anchor = TaskbarOverlayRenderer.GetSlotOriginX(400f, layout, 1f) + trayEntry.X + trayEntry.Slot.Width / 2f;
		var pointer = new TaskbarPointer(-1, -1, tip, anchor);
		using var bitmap = new SKBitmap(400, 220);
		using (var canvas = new SKCanvas(bitmap))
		{
			renderer.DrawTaskbar(canvas, 1f, 400f, 220f, scene, layout, layout.Width, pointer);
		}

		SKColor dark = new(32, 32, 36);
		int darkRows = 0, darkColumns = 0;
		var rows = new bool[bitmap.Height];
		var columns = new bool[bitmap.Width];
		for (int y = 0; y < bitmap.Height; y++)
		for (int x = 0; x < bitmap.Width; x++)
		{
			SKColor pixel = bitmap.GetPixel(x, y);
			if (Math.Abs(pixel.Red - dark.Red) > 6 || Math.Abs(pixel.Green - dark.Green) > 6 || Math.Abs(pixel.Blue - dark.Blue) > 6) continue;
			rows[y] = true;
			columns[x] = true;
		}
		for (int y = 0; y < bitmap.Height; y++) darkRows += rows[y] ? 1 : 0;
		for (int x = 0; x < bitmap.Width; x++) darkColumns += columns[x] ? 1 : 0;
		Assert.True(darkRows >= 50, $"Expected a wrapped card, got {darkRows} rows.");
		// The rounded corners add a few antialiased edge pixels beyond the 320 DIP card bound.
		Assert.InRange(darkColumns, 200, 324);
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } renderDirectory)
		{
			Directory.CreateDirectory(renderDirectory);
			using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
			File.WriteAllBytes(Path.Combine(renderDirectory, "tray-hover-wrapped.png"), png.ToArray());
		}
		var labelState = typeof(TaskbarOverlayRenderer)
			.GetField("_pointerLabel", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer)!;
		string wrappedText = (string)labelState.GetType().GetField("Item3")!.GetValue(labelState)!;
		float wrappedWidth = (float)labelState.GetType().GetField("Item4")!.GetValue(labelState)!;
		Assert.InRange(wrappedWidth, 200f, 296f);
		Assert.Contains('\n', wrappedText);
		Assert.DoesNotContain("…", wrappedText);
		Assert.Equal(tip.Replace(" ", ""), wrappedText.Replace("\n", "").Replace(" ", ""));
	}

	private static SKImage CreateImage(int width, int height, params SKColor[] pixels)
	{
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(width, height));
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				bitmap.SetPixel(x, y, pixels.Length == 1 ? pixels[0] : pixels[y * width + x]);
			}
		}
		return SKImage.FromBitmap(bitmap);
	}

	private static SKBitmap RenderQuickStatus(TaskbarOverlayRenderer renderer, QuickStatus status)
	{
		var bitmap = new SKBitmap(new SKImageInfo(140, 46));
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawQuickStatus(canvas, SKRect.Create(0f, 0f, 140f, 46f), status);
		canvas.Flush();
		return bitmap;
	}

	private static SKBitmap RenderRightSide(TaskbarOverlayRenderer renderer, TaskbarScene scene, TaskbarArrangement layout,
		float layoutWidth, float layoutHeight, DockSwell? swell)
	{
		var bitmap = new SKBitmap((int)layoutWidth, (int)layoutHeight);
		using var canvas = new SKCanvas(bitmap);
		var pointer = new TaskbarPointer(-1, -1, null, 0f) { Swell = swell };
		renderer.DrawTaskbar(canvas, 1f, layoutWidth, layoutHeight, scene, layout, layout.Width, pointer);
		canvas.Flush();
		return bitmap;
	}

	private static int CountBrightPixels(SKBitmap bitmap, SKRectI bounds)
	{
		int count = 0;
		for (int y = Math.Max(0, bounds.Top); y < Math.Min(bitmap.Height, bounds.Bottom); y++)
		for (int x = Math.Max(0, bounds.Left); x < Math.Min(bitmap.Width, bounds.Right); x++)
		{
			SKColor pixel = bitmap.GetPixel(x, y);
			if (pixel.Alpha > 0 && Math.Max(pixel.Red, Math.Max(pixel.Green, pixel.Blue)) > 100)
			{
				count++;
			}
		}
		return count;
	}

	private static int CountVisiblePixels(SKBitmap bitmap, int left, int right)
	{
		int count = 0;
		for (int y = 8; y < 38; y++)
		for (int x = left; x < right; x++)
			if (bitmap.GetPixel(x, y).Alpha > 0) count++;
		return count;
	}

	private static int CountVisiblePixels(SKBitmap bitmap, int left, int right, int top, int bottom)
	{
		int count = 0;
		for (int y = top; y < bottom; y++)
		for (int x = left; x < right; x++)
			if (bitmap.GetPixel(x, y).Alpha > 0) count++;
		return count;
	}

	private static int CountPixels(SKBitmap bitmap, int left, int right, Func<SKColor, bool> predicate)
	{
		int count = 0;
		for (int y = 0; y < bitmap.Height; y++)
		for (int x = left; x < right; x++)
			if (predicate(bitmap.GetPixel(x, y))) count++;
		return count;
	}

	private static int CountDifferentPixels(SKBitmap left, SKBitmap right, int firstX, int lastX)
	{
		int count = 0;
		for (int y = 0; y < left.Height; y++)
		for (int x = firstX; x < lastX; x++)
			if (left.GetPixel(x, y) != right.GetPixel(x, y)) count++;
		return count;
	}
}
