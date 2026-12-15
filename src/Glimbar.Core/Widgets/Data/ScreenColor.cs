using System;

namespace Glimbar.Core.Widgets.Data;

public record struct ScreenColor(byte R, byte G, byte B)
{
	public string Hex => $"#{R:X2}{G:X2}{B:X2}";

	public string Rgb => $"{R}, {G}, {B}";

	public string Hsl
	{
		get
		{
			double red = R / 255.0;
			double green = G / 255.0;
			double blue = B / 255.0;
			double maximum = Math.Max(red, Math.Max(green, blue));
			double minimum = Math.Min(red, Math.Min(green, blue));
			double lightness = (maximum + minimum) / 2.0;
			double hue = 0;
			double saturation = 0;
			if (maximum > minimum)
			{
				double chroma = maximum - minimum;
				saturation = lightness > 0.5 ? chroma / (2.0 - maximum - minimum) : chroma / (maximum + minimum);
				if (maximum == red)
				{
					hue = (green - blue) / chroma + (green < blue ? 6.0 : 0.0);
				}
				else if (maximum == green)
				{
					hue = (blue - red) / chroma + 2.0;
				}
				else
				{
					hue = (red - green) / chroma + 4.0;
				}
				hue *= 60.0;
			}
			return $"hsl({Math.Round(hue)}, {Math.Round(saturation * 100)}%, {Math.Round(lightness * 100)}%)";
		}
	}

	public bool IsLight => 0.2126 * R + 0.7152 * G + 0.0722 * B > 140.0;

	public static ScreenColor FromPackedRgb(uint packed) =>
		new((byte)(packed & 0xFF), (byte)((packed >> 8) & 0xFF), (byte)((packed >> 16) & 0xFF));
}
