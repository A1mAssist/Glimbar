using System.IO;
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

		Assert.Equal(70f, geometry.GetStatusWidth(false));
		Assert.Equal(139f, geometry.GetStatusWidth(true));
		Assert.Equal(24f, geometry.GetGlyphWidth((int)QuickPart.Battery));
		Assert.Equal(QuickPart.Network, geometry.HitTestPart(34f, true));
		Assert.Equal(QuickPart.Volume, geometry.HitTestPart(36f, true));
		Assert.Equal(QuickPart.Volume, geometry.HitTestPart(64f, true));
		Assert.Equal(QuickPart.Battery, geometry.HitTestPart(66f, true));
		Assert.Equal(QuickPart.Battery, geometry.HitTestPart(130f, true));
		Assert.Equal(QuickPart.Network, geometry.HitTestPart(34f, false));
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

		Assert.True(CountVisiblePixels(pixels, 10, 30) > 0);
		Assert.True(CountVisiblePixels(pixels, 40, 60) > 0);
		Assert.True(CountVisiblePixels(pixels, 70, 94) > 0);
		Assert.True(CountVisiblePixels(pixels, 95, 129) > 0);
		Assert.Equal(powered, CountPixels(pixels, 70, 129, pixel => pixel.Green > pixel.Red + 20) > 0);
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

		Assert.True(CountDifferentPixels(ninetyNine, low, 95, 129) > 0);
		Assert.Equal(0, CountPixels(ninetyNine, 70, 94, pixel => pixel.Alpha > 0 && pixel.Red > 240 && pixel.Green is > 120 and < 190));
		Assert.True(CountPixels(low, 70, 94, pixel => pixel.Alpha > 0 && pixel.Red > 240 && pixel.Green is > 120 and < 190) > 0);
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

		Assert.True(CountVisiblePixels(pixels, 98, 130) > 0);
		Assert.Equal(0, CountVisiblePixels(pixels, 130, pixels.Width));
	}

	[Fact]
	public void ChargingBolt_RisesAboveTheWindowRim()
	{
		using var renderer = new TaskbarOverlayRenderer();
		using SKBitmap charging = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 79, true, true));
		using SKBitmap discharging = RenderQuickStatus(renderer,
			new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0.6f, false, true, 79, false));

		Assert.True(CountVisiblePixels(charging, 74, 90, 10, 15) > 0);
		Assert.Equal(0, CountVisiblePixels(discharging, 74, 90, 10, 15));
		Assert.Equal(0, CountVisiblePixels(discharging, 95, 97));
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
