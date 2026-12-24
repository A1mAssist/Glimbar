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
		using SKBitmap? source = SKBitmap.FromImage(candidate);
		using SKBitmap? actual = SKBitmap.FromImage(live);
		if (source == null || actual == null)
		{
			return false;
		}
		using SKBitmap scaled = new(new SKImageInfo(live.Width, live.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKImage small = SKImage.FromBitmap(source))
		using (SKCanvas canvas = new(scaled))
		{
			canvas.Clear(SKColors.Transparent);
			canvas.DrawImage(small, new SKRect(0f, 0f, live.Width, live.Height), new SKSamplingOptions(SKCubicResampler.Mitchell));
		}
		double sum = 0;
		int stronglyDifferent = 0;
		int pixels = live.Width * live.Height;
		for (int y = 0; y < live.Height; y++)
		{
			for (int x = 0; x < live.Width; x++)
			{
				SKColor expected = actual.GetPixel(x, y);
				SKColor sampled = scaled.GetPixel(x, y);
				int red = Math.Abs(Weighted(expected.Red, expected.Alpha) - Weighted(sampled.Red, sampled.Alpha));
				int green = Math.Abs(Weighted(expected.Green, expected.Alpha) - Weighted(sampled.Green, sampled.Alpha));
				int blue = Math.Abs(Weighted(expected.Blue, expected.Alpha) - Weighted(sampled.Blue, sampled.Alpha));
				int alpha = Math.Abs(expected.Alpha - sampled.Alpha);
				sum += (red + green + blue + alpha) / 4.0;
				if (Math.Max(Math.Max(red, green), Math.Max(blue, alpha)) >= StrongChannelDifference)
				{
					stronglyDifferent++;
				}
			}
		}
		return sum / pixels <= MaxMeanChannelError && (double)stronglyDifferent / pixels <= MaxStronglyDifferentShare;
	}

	private static int Weighted(byte channel, byte alpha) => (channel * alpha + 127) / 255;
}
