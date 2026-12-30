using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TrayHighResolutionMatcherTests
{
	[Theory]
	[InlineData(SKColorType.Bgra8888, 96)]
	[InlineData(SKColorType.Bgra8888, 128)]
	[InlineData(SKColorType.Rgba8888, 96)]
	public void AlphaWeightedErrorAtTheLimitUsesTheSameCutoffForEveryStride(SKColorType type, int stride)
	{
		using var artwork = Draw(64, c => c.Clear(new SKColor(0, 0, 0, 128)));
		using var bitmap = new SKBitmap(new SKImageInfo(24, 24, type, SKAlphaType.Premul), stride);
		foreach (byte channel in new byte[] { 64, 66 })
		{
			bitmap.Erase(new SKColor(channel, 0, 0, 128));
			using var pixels = bitmap.PeekPixels();
			using var live = SKImage.FromPixels(pixels);
			Assert.Equal(channel == 64, TrayHighResolutionMatcher.Matches(artwork, live));
		}
	}

	[Fact]
	public void SameArtworkAtHigherResolutionReplacesLowResolutionTrayIcon()
	{
		using SKImage artwork = Draw(64, canvas => DrawBadge(canvas, new SKColor(40, 200, 100)));
		using SKImage live = Draw(24, canvas => DrawBadge(canvas, new SKColor(40, 200, 100)));

		Assert.True(TrayHighResolutionMatcher.Matches(artwork, live));
	}

	[Fact]
	public void LiveStatusOverlayIsNotReplacedByThePlainApplicationIcon()
	{
		using SKImage artwork = Draw(64, canvas => DrawBadge(canvas, new SKColor(40, 200, 100)));
		using SKImage live = Draw(24, canvas =>
		{
			using SKPaint paint = new() { Color = new SKColor(20, 210, 120), IsAntialias = true };
			canvas.DrawCircle(18f, 18f, 5f, paint);
		});

		Assert.False(TrayHighResolutionMatcher.Matches(artwork, live));
	}

	[Fact]
	public void DifferentColorOrBackgroundIsRejected()
	{
		using SKImage artwork = Draw(64, canvas => DrawBadge(canvas, new SKColor(240, 130, 20)));
		using SKImage live = Draw(24, canvas => DrawBadge(canvas, new SKColor(40, 200, 100)));

		Assert.False(TrayHighResolutionMatcher.Matches(artwork, live));
	}

	private static void DrawBadge(SKCanvas canvas, SKColor color)
	{
		using SKPaint background = new() { Color = new SKColor(20, 70, 180), IsAntialias = true };
		using SKPaint foreground = new() { Color = color, IsAntialias = true };
		canvas.DrawCircle(12f, 12f, 10f, background);
		canvas.DrawRoundRect(SKRect.Create(6f, 8f, 12f, 8f), 3f, 3f, foreground);
	}

	private static SKImage Draw(int size, Action<SKCanvas> draw)
	{
		using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
		using SKCanvas canvas = new(bitmap);
		canvas.Clear(SKColors.Transparent);
		canvas.Scale(size / 24f);
		draw(canvas);
		return SKImage.FromBitmap(bitmap);
	}
}
