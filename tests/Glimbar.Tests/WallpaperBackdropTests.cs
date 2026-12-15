using System.Runtime.InteropServices;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class WallpaperBackdropTests
{
	private static readonly ScreenRect Screen = new(-32, 8, 32, 40);
	private static readonly NativeRect Bounds = new() { Left = -32, Top = 8, Right = 32, Bottom = 40 };

	[Theory]
	[InlineData(0, 0, 0, 0f)]
	[InlineData(255, 255, 255, 1f)]
	[InlineData(255, 0, 0, 0.0722f)]
	[InlineData(0, 255, 0, 0.7152f)]
	[InlineData(0, 0, 255, 0.2126f)]
	public void PlayerRegions_MeasureCompositedBgraAndKeepBlackVideoFrames(byte blue, byte green, byte red, float expected)
	{
		using var capture = new WindowBackdropCapture();
		var player = new WallpaperHostWindows([Screen], (screen, width, height, pixels, rowBytes) =>
		{
			Assert.Equal(Screen, screen);
			Assert.Equal((16, 8, 64), (width, height, rowBytes));
			Fill(pixels, width, height, rowBytes, blue, green, red);
			return true;
		});
		var regions = new Dictionary<string, NativeRect> { ["widget"] = Bounds };
		ulong fingerprint = 0;

		var results = capture.CapturePlayerRegions(player, null, regions, 4f, 0.5f, ref fingerprint);
		Assert.NotNull(results);
		var picture = Assert.Single(results).Value;
		using var image = picture.Image;
		capture.ReleaseBuffers();
		Assert.Equal(expected, picture.Luminance, 5);
		Assert.Equal(new SKPointI(-32, 8), picture.Origin);
		Assert.Equal(0.5f, picture.Scale);
		Assert.Equal((32, 16), (image.Width, image.Height));
		using var output = image.PeekPixels();
		Assert.Equal(new SKColor(red, green, blue), output.GetPixelColor(16, 8));
	}

	[Theory]
	[InlineData(0, false)]
	[InlineData(2, false)]
	[InlineData(3, true)]
	[InlineData(255, true)]
	public void DesktopProbe_RequiresAverageLuminanceAboveOnePercent(byte gray, bool readable)
	{
		using var buffer = GdiCaptureBuffer.Create(Bounds.Width, Bounds.Height);
		Assert.NotNull(buffer);
		var frame = buffer.Frame;
		Fill(frame.Pixels, frame.Width, frame.Height, frame.RowBytes, gray, gray, gray);

		var desktop = WallpaperCompositor.ComposeDesktop([new WallpaperLayer(frame, Bounds)], null, 4f, 1f);
		using var image = desktop?.Image;
		if (!readable)
		{
			Assert.Null(desktop);
			return;
		}
		Assert.NotNull(desktop);
		Assert.Equal(0.5f, desktop.Luminance);
		Assert.Equal(0.5f, desktop.Scale);
		Assert.Equal(new SKPointI(-32, 8), desktop.Origin);
		Assert.NotNull(image);
		Assert.Equal((32, 16), (image.Width, image.Height));
		using var output = image.PeekPixels();
		Assert.Equal(new SKColor(gray, gray, gray), output.GetPixelColor(16, 8));
	}

	[Fact]
	public void PlayerRegions_SkipRepeatsAndFailedCopiesButAlwaysAllowSingleRegionFallback()
	{
		using var capture = new WindowBackdropCapture();
		byte red = 255;
		bool available = true;
		var player = new WallpaperHostWindows([Screen], (_, width, height, pixels, rowBytes) =>
		{
			Fill(pixels, width, height, rowBytes, 0, 0, red);
			return available;
		});
		var regions = new Dictionary<string, NativeRect> { ["widget"] = Bounds };
		ulong fingerprint = 0;
		Dictionary<string, GlassBackdrop>? Read() => capture.CapturePlayerRegions(player, null, regions, 4f, 1f, ref fingerprint);

		var first = Read();
		Assert.NotNull(first);
		using var original = first["widget"].Image;
		ulong firstFingerprint = fingerprint;
		Assert.Null(Read());
		var fallback = capture.CapturePlayerRegion(player, null, Bounds, 4f, 1f);
		Assert.NotNull(fallback);
		using var replacement = fallback.Image;
		Assert.Equal(0.2126f, fallback.Luminance, 5);
		red = 0;
		available = false;
		Assert.Null(Read());
		Assert.Null(capture.CapturePlayerRegion(player, null, Bounds, 4f, 1f));
		Assert.Equal(firstFingerprint, fingerprint);
		available = true;
		var changed = Read();
		Assert.NotNull(changed);
		using var updated = changed["widget"].Image;
		Assert.NotEqual(firstFingerprint, fingerprint);
		Assert.Equal(0f, changed["widget"].Luminance);
		Assert.Null(Read());
		using var pixels = original.PeekPixels();
		Assert.Equal(SKColors.Red, pixels.GetPixelColor(32, 16));
	}

	[Fact]
	public void StaticPixels_RespectRegionIdentityGeometryLookAndStillVersion()
	{
		using var surface = BackdropBlur.CreateSurface(32, 16);
		surface.Canvas.Clear(SKColors.Blue);
		using var pixels = surface.PeekPixels();
		var frame = new BgraFrame(pixels.GetPixels(), pixels.RowBytes, pixels.Width, pixels.Height);
		var area = new NativeRect { Left = -32, Top = 8, Right = 0, Bottom = 24 };
		var half = new NativeRect { Left = -16, Top = 8, Right = 0, Bottom = 24 };
		var layers = new[] { new WallpaperLayer(frame, area) };
		var regions = new Dictionary<string, NativeRect> { ["A"] = area };
		float scale = 1, sigma = 1;
		GlassBackdrop? still = null;
		ulong fingerprint = 0;
		Dictionary<string, GlassBackdrop>? Read() => WallpaperCompositor.ComposeChangedRegions(
			layers, still, regions, sigma, scale, ref fingerprint);
		void Changed(SKColor? expectedLeft = null)
		{
			var pictures = Read();
			Assert.NotNull(pictures);
			try
			{
				Assert.Equal(regions.Count, pictures.Count);
				foreach (var (name, rect) in regions)
				{
					var picture = pictures[name];
					Assert.Equal(new SKPointI(rect.Left, rect.Top), picture.Origin);
					Assert.Equal(((int)(rect.Width * scale), (int)(rect.Height * scale)), (picture.Image.Width, picture.Image.Height));
				}
				if (expectedLeft is { } color)
				{
					using var output = pictures["A"].Image.PeekPixels();
					Assert.Equal(color, output.GetPixelColor(3, 4));
				}
				Assert.Null(Read());
			}
			finally
			{
				foreach (var picture in pictures.Values) picture.Image.Dispose();
			}
		}

		Changed(SKColors.Blue);
		regions["B"] = half;
		Changed();
		regions = new() { ["B"] = half, ["A"] = area };
		Assert.Null(Read());
		scale = 0.5f;
		Changed();
		sigma = 0;
		Changed();
		regions.Remove("B");
		regions["C"] = half;
		Changed();
		regions["C"] = half with { Left = -24, Right = -8 };
		Changed();
		layers[0] = new WallpaperLayer(frame, half);
		Changed(SKColors.Black);
		using var background = BackdropBlur.CreateSurface(32, 16);
		background.Canvas.Clear(SKColors.Red);
		using var red = background.Snapshot();
		still = new GlassBackdrop(red, new SKPointI(-32, 8), 0.5f);
		Changed(SKColors.Red);
		background.Canvas.Clear(SKColors.White);
		using var white = background.Snapshot();
		still = still with { Image = white };
		Changed(SKColors.White);
		still = still with { Scale = 0.5f };
		Changed();
		still = still with { Origin = new SKPointI(-16, 8) };
		Changed(SKColors.Black);
	}

	[Fact]
	public void StaticWallpaper_RequestAfterHidingStartsWithFreshFingerprint()
	{
		var regions = new Dictionary<string, NativeRect> { ["A"] = Bounds };
		var request = new WallpaperFrameService.RegionRequest(regions) { Fingerprint = 3 };
		Assert.True(request.Matches(new Dictionary<string, NativeRect>(regions)));
		Assert.False(request.Matches(new Dictionary<string, NativeRect> { ["A"] = Bounds with { Left = -31 } }));
		Assert.False(request.Matches(new Dictionary<string, NativeRect> { ["B"] = Bounds }));
		Assert.Equal(0UL, new WallpaperFrameService.RegionRequest(regions).Fingerprint);
	}

	[Fact]
	public void PlayerRegions_ClipAcrossScreensAndUseScaledStillForMissingPixels()
	{
		using var capture = new WindowBackdropCapture();
		var player = new WallpaperHostWindows([new(-32, 8, -8, 40), new(8, 8, 32, 40)],
			(screen, width, height, pixels, rowBytes) =>
			{
				byte gray = screen.Left < 0 ? (byte)0 : (byte)255;
				Fill(pixels, width, height, rowBytes, gray, gray, gray);
				return true;
			});
		using var surface = BackdropBlur.CreateSurface(32, 16);
		surface.Canvas.Clear(SKColors.Red);
		using var stillImage = surface.Snapshot();
		var still = new GlassBackdrop(stillImage, new SKPointI(-32, 8), 0.5f, 0.5f);
		var regions = new Dictionary<string, NativeRect>
		{
			["across"] = new() { Left = -16, Top = 16, Right = 16, Bottom = 32 },
			["too narrow"] = new() { Left = 0, Top = 8, Right = 1, Bottom = 40 }
		};
		ulong fingerprint = 0;

		var pictures = capture.CapturePlayerRegions(player, still, regions, 1f, 1f, ref fingerprint);
		Assert.NotNull(pictures);
		var across = Assert.Single(pictures).Value;
		using var image = across.Image;
		Assert.Equal(new SKPointI(-16, 16), across.Origin);
		Assert.Equal(0.25f + 0.5f * 0.2126f, across.Luminance, 5);
		using var output = image.PeekPixels();
		Assert.Equal(SKColors.Black, output.GetPixelColor(2, 8));
		Assert.Equal(SKColors.Red, output.GetPixelColor(16, 8));
		Assert.Equal(SKColors.White, output.GetPixelColor(29, 8));
	}

	[Fact]
	public void Blur_PreservesRoundedScaleAndSampleStepThroughMultipleReductions()
	{
		using var surface = BackdropBlur.CreateSurface(65, 33);
		surface.Canvas.Clear(SKColors.Blue);
		using var sharp = surface.Snapshot();
		var picture = BackdropBlur.Create(sharp, new SKPointI(10, -10), 0.0722f, 4f, 0.1f, 0.25f, sampleStep: 2);
		using var image = picture.Image;
		Assert.Equal((6, 3), (image.Width, image.Height));
		Assert.Equal(6f / 65 / 2, picture.Scale);
		Assert.Equal(0.25f, picture.BlackShare);
		using var output = image.PeekPixels();
		Assert.Equal(SKColors.Blue, output.GetPixelColor(3, 1));
	}

	[Fact]
	public void FrameSampling_IgnoresStridePaddingAndDistinguishesBlackShareFromLuminance()
	{
		using var buffer = GdiCaptureBuffer.Create(4, 2);
		Assert.NotNull(buffer);
		var frame = buffer.Frame with { Width = 2 };
		Fill(frame.Pixels, 4, 2, frame.RowBytes, 255, 255, 255);
		Fill(frame.Pixels, 2, 1, frame.RowBytes, 0, 0, 0);
		Fill(frame.Pixels + frame.RowBytes, 2, 1, frame.RowBytes, 0, 255, 0);
		ulong fingerprint = frame.ComputeSampledFrameFingerprint();
		Assert.Equal(0.5f, frame.MeasureBlackPixelRatio());
		Assert.Equal(0.7152f / 2, frame.MeasureAverageLuminance(), 5);
		Fill(frame.Pixels + 8, 2, 2, frame.RowBytes, 0, 0, 0);
		Assert.Equal(fingerprint, frame.ComputeSampledFrameFingerprint());
	}

	[Fact]
	public void MemoryDc_RestoresOriginalBitmapOnExceptionAndOnFailedDraw()
	{
		const int bitmapObject = 7;
		using var buffer = GdiCaptureBuffer.Create(8, 8);
		Assert.NotNull(buffer);
		nint dc = 0;
		nint dib = 0;
		Assert.Throws<InvalidOperationException>(() => buffer.TryDraw(memoryDc =>
		{
			dc = memoryDc;
			dib = GetCurrentObject(dc, bitmapObject);
			throw new InvalidOperationException();
		}));
		nint original = GetCurrentObject(dc, bitmapObject);
		Assert.NotEqual(0, dib);
		Assert.NotEqual(0, original);
		Assert.NotEqual(dib, original);
		Assert.False(buffer.TryDraw(_ => false));
		Assert.Equal(original, GetCurrentObject(dc, bitmapObject));
		Assert.True(buffer.TryDraw(memoryDc => GetCurrentObject(memoryDc, bitmapObject) == dib));
		Assert.Equal(original, GetCurrentObject(dc, bitmapObject));
		buffer.Dispose();
	}

	private static void Fill(nint pixels, int width, int height, int rowBytes, byte blue, byte green, byte red)
	{
		var row = new int[width];
		Array.Fill(row, blue | green << 8 | red << 16 | 255 << 24);
		for (int y = 0; y < height; y++)
		{
			Marshal.Copy(row, 0, pixels + y * rowBytes, width);
		}
	}

	[DllImport("gdi32.dll")]
	private static extern nint GetCurrentObject(nint hdc, int objectType);
}
