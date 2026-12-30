using System;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal static class TrayHighResolutionMatcher
{
	// A different icon (or a status badge) changes the picture; resampling the same artwork only
	// moves a few edge pixels. Keep the threshold strict so a live unread/mute/status state wins.
	private const double MaxMeanChannelError = 8.0;
	private const double MaxStronglyDifferentShare = 0.30;
	private const int StrongChannelDifference = 48;

	internal static bool Matches(SKImage candidate, SKImage live)
	{
		if (candidate.Width != candidate.Height || live.Width != live.Height
			|| live.Width <= 0 || candidate.Width <= live.Width)
		{
			return false;
		}
		var info = new SKImageInfo(live.Width, live.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var actual = live.PeekPixels();
		using var copy = actual is { ColorType: SKColorType.Bgra8888, AlphaType: SKAlphaType.Premul }
			&& actual.RowBytes == info.RowBytes ? null : new SKBitmap(info);
		if (copy != null && !live.ReadPixels(info, copy.GetPixels(), copy.RowBytes)) return false;
		using SKBitmap scaled = new(info);
		using (SKCanvas canvas = new(scaled))
		{
			canvas.Clear(SKColors.Transparent);
			canvas.DrawImage(candidate, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
		}
		// Premultiplied channels already include the alpha weighting used by the match thresholds.
		ReadOnlySpan<byte> expected = copy != null ? copy.GetPixelSpan() : actual!.GetPixelSpan();
		ReadOnlySpan<byte> sampled = scaled.GetPixelSpan();
		long sum = 0;
		int stronglyDifferent = 0;
		int pixels = info.Width * info.Height;
		double limit = MaxMeanChannelError * 4 * pixels;
		for (int i = 0; i < pixels * 4; i += 4)
		{
			int blue = Math.Abs(expected[i] - sampled[i]);
			int green = Math.Abs(expected[i + 1] - sampled[i + 1]);
			int red = Math.Abs(expected[i + 2] - sampled[i + 2]);
			int alpha = Math.Abs(expected[i + 3] - sampled[i + 3]);
			sum += red + green + blue + alpha;
			if (sum > limit) return false;
			if (Math.Max(Math.Max(red, green), Math.Max(blue, alpha)) >= StrongChannelDifference)
				stronglyDifferent++;
		}
		return (double)stronglyDifferent / pixels <= MaxStronglyDifferentShare;
	}
}
