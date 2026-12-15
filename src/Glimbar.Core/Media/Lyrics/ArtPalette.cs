using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Core.Media.Lyrics;

public record struct ArtPalette(RgbColor Background, RgbColor Accent)
{
	public static readonly ArtPalette Default = new ArtPalette(new RgbColor(22, 22, 26), new RgbColor(245, 245, 247));

	private const int _hueBucketCount = 12;

	private const double _minSaturation = 0.25;

	private const double _minValue = 0.18;

	public static ArtPalette FromColors(IReadOnlyList<RgbColor> colors)
	{
		if (colors.Count == 0)
		{
			return Default;
		}
		double[] weights = new double[_hueBucketCount];
		double[] weightedRed = new double[_hueBucketCount];
		double[] weightedGreen = new double[_hueBucketCount];
		double[] weightedBlue = new double[_hueBucketCount];
		double redSum = 0.0;
		double greenSum = 0.0;
		double blueSum = 0.0;
		foreach (RgbColor pixel in colors)
		{
			redSum += pixel.R;
			greenSum += pixel.G;
			blueSum += pixel.B;
			var (hue, saturation, value) = ToHsv(pixel);
			if (!(saturation < _minSaturation) && !(value < 0.2))
			{
				double weight = saturation * saturation * value;
				int bucket = (int)(hue / 360.0 * _hueBucketCount) % _hueBucketCount;
				weights[bucket] += weight;
				weightedRed[bucket] += pixel.R * weight;
				weightedGreen[bucket] += pixel.G * weight;
				weightedBlue[bucket] += pixel.B * weight;
			}
		}
		int count = colors.Count;
		RgbColor average = new RgbColor((byte)(redSum / (double)count), (byte)(greenSum / (double)count), (byte)(blueSum / (double)count));
		int dominantBucket = Array.IndexOf(weights, weights.Max());
		bool hasAccent = weights[dominantBucket] > (double)count * 0.02;
		RgbColor accent = hasAccent
			? new RgbColor((byte)(weightedRed[dominantBucket] / weights[dominantBucket]),
				(byte)(weightedGreen[dominantBucket] / weights[dominantBucket]),
				(byte)(weightedBlue[dominantBucket] / weights[dominantBucket]))
			: new RgbColor(232, 232, 236);
		RgbColor background = hasAccent ? Blend(average, accent, 0.35) : average;
		return new ArtPalette(Scale(background, _minValue / Math.Max(GetHsvValue(background), _minValue)), EnsureMinimumValue(accent, 0.72));
	}

	private static (double H, double S, double V) ToHsv(RgbColor color)
	{
		double red = color.R / 255.0;
		double green = color.G / 255.0;
		double blue = color.B / 255.0;
		double maximum = Math.Max(red, Math.Max(green, blue));
		double minimum = Math.Min(red, Math.Min(green, blue));
		double chroma = maximum - minimum;
		double saturation = ((maximum <= 0.0) ? 0.0 : (chroma / maximum));
		double hue = 0.0;
		if (chroma > 0.0)
		{
			if (maximum == red)
			{
				hue = 60.0 * ((green - blue) / chroma % 6.0);
			}
			else
			{
				hue = ((maximum != green) ? (60.0 * ((red - green) / chroma + 4.0)) : (60.0 * ((blue - red) / chroma + 2.0)));
			}
		}
		if (hue < 0.0)
		{
			hue += 360.0;
		}
		return (H: hue, S: saturation, V: maximum);
	}

	private static double GetHsvValue(RgbColor color)
	{
		return (double)(int)Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0;
	}

	private static RgbColor Scale(RgbColor color, double factor)
	{
		return new RgbColor((byte)Math.Clamp(color.R * factor, 0.0, 255.0), (byte)Math.Clamp(color.G * factor, 0.0, 255.0), (byte)Math.Clamp(color.B * factor, 0.0, 255.0));
	}

	private static RgbColor Blend(RgbColor from, RgbColor targetColor, double amount)
	{
		return new RgbColor((byte)((double)(int)from.R + (double)(targetColor.R - from.R) * amount), (byte)((double)(int)from.G + (double)(targetColor.G - from.G) * amount), (byte)((double)(int)from.B + (double)(targetColor.B - from.B) * amount));
	}

	private static RgbColor EnsureMinimumValue(RgbColor color, double minValue)
	{
		double currentValue = GetHsvValue(color);
		if (currentValue >= minValue)
		{
			return color;
		}
		if (currentValue <= 0.0)
		{
			return new RgbColor((byte)(minValue * 255.0), (byte)(minValue * 255.0), (byte)(minValue * 255.0));
		}
		return Blend(Scale(color, minValue / currentValue), new RgbColor(byte.MaxValue, byte.MaxValue, byte.MaxValue), 0.25);
	}
}
