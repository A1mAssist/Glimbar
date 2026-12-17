using System;
using System.Collections.Generic;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Core.Media.Lyrics;

public record struct AlbumTint(RgbColor Text, RgbColor Strong)
{
	public const double TextLightness = 0.72;

	public const double StrongLightness = 0.66;

	private const double _minSaturation = 0.12;

	private const float _palettePrimaryChroma = 0.022f;

	private const float _paletteNeutralChroma = 0.006f;

	private const float _paletteStrongChromaMin = 0.045f;

	private const float _paletteStrongChromaMax = 0.14f;

	private const float _paletteTextChromaMin = 0.03f;

	private const float _paletteTextChromaMax = 0.10f;

	private const float _paletteStrongLightness = 0.72f;

	private const float _paletteNeutralStrongLightness = 0.78f;

	private const float _paletteTextLightness = 0.79f;

	private const float _paletteNeutralTextLightness = 0.84f;

	public static AlbumTint? FromColors(IReadOnlyList<RgbColor> colors)
	{
		double weightedRed = 0.0;
		double weightedGreen = 0.0;
		double weightedBlue = 0.0;
		double totalWeight = 0.0;
		foreach (RgbColor color in colors)
		{
			var (_, saturation, lightness) = RgbToHsl(color.R, color.G, color.B);
			double weight = saturation * saturation * (1.0 - Math.Abs(lightness - 0.55) * 1.6);
			if (!(weight <= 0.0))
			{
				weightedRed += color.R * weight;
				weightedGreen += color.G * weight;
				weightedBlue += color.B * weight;
				totalWeight += weight;
			}
		}
		if (totalWeight <= 0.0)
		{
			return null;
		}
		var (averageHue, averageSaturation, _) = RgbToHsl(weightedRed / totalWeight, weightedGreen / totalWeight, weightedBlue / totalWeight);
		if (averageSaturation < _minSaturation)
		{
			return null;
		}
		return new AlbumTint(
			HslToRgb(averageHue, Math.Min(1.0, averageSaturation * 1.1), TextLightness),
			HslToRgb(averageHue, Math.Min(1.0, averageSaturation * 1.2), StrongLightness));
	}

	// Photo-heavy, dark and monochrome covers often have no single saturated average,
	// even though their palette still carries a tint. Shape that tint instead of
	// dropping back to the theme accent. Near-neutral covers keep their silver/grey.
	public static AlbumTint FromPalette(MediaPalette palette)
	{
		OkLabColor source = palette.Primary;
		if (source.Chroma < _palettePrimaryChroma)
		{
			if (palette.Highlight.Chroma > source.Chroma)
			{
				source = palette.Highlight;
			}
			if (palette.Secondary.Chroma > source.Chroma)
			{
				source = palette.Secondary;
			}
		}
		bool neutral = source.Chroma < _paletteNeutralChroma;
		float strongChroma = neutral ? 0f : Math.Clamp(source.Chroma, _paletteStrongChromaMin, _paletteStrongChromaMax);
		float textChroma = neutral ? 0f : Math.Clamp(source.Chroma * 0.85f, _paletteTextChromaMin, _paletteTextChromaMax);
		RgbColor strong = source
			.WithLightness(neutral ? _paletteNeutralStrongLightness : _paletteStrongLightness)
			.WithChroma(strongChroma)
			.InGamut()
			.ToRgb();
		RgbColor text = source
			.WithLightness(neutral ? _paletteNeutralTextLightness : _paletteTextLightness)
			.WithChroma(textChroma)
			.InGamut()
			.ToRgb();
		return new AlbumTint(text, strong);
	}

	public static (double H, double S, double L) RgbToHsl(double red, double green, double blue)
	{
		red /= 255.0;
		green /= 255.0;
		blue /= 255.0;
		double maximum = Math.Max(red, Math.Max(green, blue));
		double minimum = Math.Min(red, Math.Min(green, blue));
		double lightness = (maximum + minimum) / 2.0;
		if (maximum - minimum < 1E-09)
		{
			return (H: 0.0, S: 0.0, L: lightness);
		}
		double chroma = maximum - minimum;
		double saturation = ((lightness > 0.5) ? (chroma / (2.0 - maximum - minimum)) : (chroma / (maximum + minimum)));
		double hueSector;
		if (maximum == red)
		{
			hueSector = (green - blue) / chroma + (double)((green < blue) ? 6 : 0);
		}
		else
		{
			hueSector = ((maximum != green) ? ((red - green) / chroma + 4.0) : ((blue - red) / chroma + 2.0));
		}
		return (H: hueSector * 60.0, S: saturation, L: lightness);
	}

	public static RgbColor HslToRgb(double hue, double saturation, double lightness)
	{
		double chroma = (1.0 - Math.Abs(2.0 * lightness - 1.0)) * saturation;
		double hueSector = (hue % 360.0 + 360.0) % 360.0 / 60.0;
		double secondary = chroma * (1.0 - Math.Abs(hueSector % 2.0 - 1.0));
		var (red, green, blue) = hueSector switch
		{
			< 1.0 => (chroma, secondary, 0.0),
			< 2.0 => (secondary, chroma, 0.0),
			< 3.0 => (0.0, chroma, secondary),
			< 4.0 => (0.0, secondary, chroma),
			< 5.0 => (secondary, 0.0, chroma),
			_ => (chroma, 0.0, secondary)
		};
		double offset = lightness - chroma / 2.0;
		return new RgbColor(UnitToByte(red + offset), UnitToByte(green + offset), UnitToByte(blue + offset));
	}

	private static byte UnitToByte(double value)
	{
		return (byte)Math.Clamp(Math.Round(value * 255.0), 0.0, 255.0);
	}
}
