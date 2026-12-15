using System;
using System.Globalization;

namespace Glimbar.Core.Formatting;

public static class HsvColorSpace
{
	public record struct HsvColorSpaceValue(double Hue, double Saturation, double Value);

	public static string ToHex(HsvColorSpaceValue hsv)
	{
		var (red, green, blue) = ToRgb(hsv);
		return string.Create(CultureInfo.InvariantCulture, $"#{red:X2}{green:X2}{blue:X2}");
	}

	public static (byte R, byte G, byte B) ToRgb(HsvColorSpaceValue hsv)
	{
		double hueSector = (hsv.Hue % 360.0 + 360.0) % 360.0 / 60.0;
		double saturation = Math.Clamp(hsv.Saturation, 0.0, 1.0);
		double brightness = Math.Clamp(hsv.Value, 0.0, 1.0);
		double chroma = brightness * saturation;
		double secondary = chroma * (1.0 - Math.Abs(hueSector % 2.0 - 1.0));
		var (red, green, blue) = ((int)hueSector) switch
		{
			0 => (chroma, secondary, 0.0),
			1 => (secondary, chroma, 0.0),
			2 => (0.0, chroma, secondary),
			3 => (0.0, secondary, chroma),
			4 => (secondary, 0.0, chroma),
			_ => (chroma, 0.0, secondary),
		};
		double offset = brightness - chroma;
		return (R: ToRgbByte(red + offset), G: ToRgbByte(green + offset), B: ToRgbByte(blue + offset));
	}

	public static HsvColorSpaceValue FromHexOrWhite(string? hex)
	{
		string digits = hex?.Trim().TrimStart('#') ?? "";
		if (digits.Length != 6 || !int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
		{
			return new HsvColorSpaceValue(0.0, 0.0, 1.0);
		}
		double red = (double)((rgb >> 16) & 0xFF) / 255.0;
		double green = (double)((rgb >> 8) & 0xFF) / 255.0;
		double blue = (double)(rgb & 0xFF) / 255.0;
		double brightness = Math.Max(red, Math.Max(green, blue));
		double chroma = brightness - Math.Min(red, Math.Min(green, blue));
		double hue;
		if (chroma == 0.0)
		{
			hue = 0.0;
		}
		else if (brightness == red)
		{
			hue = 60.0 * (((green - blue) / chroma + 6.0) % 6.0);
		}
		else
		{
			hue = ((brightness == green) ? (60.0 * ((blue - red) / chroma + 2.0)) : (60.0 * ((red - green) / chroma + 4.0)));
		}
		return new HsvColorSpaceValue(hue, (brightness == 0.0) ? 0.0 : (chroma / brightness), brightness);
	}

	public static (double Hue, double Saturation) PointToHueSaturation(double dx, double dy, double radius)
	{
		double degrees = Math.Atan2(dy, dx) * 180.0 / Math.PI;
		return (Hue: (degrees < 0.0) ? (degrees + 360.0) : degrees, Saturation: Math.Min(1.0, Math.Sqrt(dx * dx + dy * dy) / radius));
	}

	public static (double X, double Y) HueSaturationToPoint(double hue, double saturation, double radius)
	{
		double radians = hue * Math.PI / 180.0;
		return (X: Math.Cos(radians) * saturation * radius, Y: Math.Sin(radians) * saturation * radius);
	}

	private static byte ToRgbByte(double channel)
	{
		return (byte)Math.Round(Math.Clamp(channel, 0.0, 1.0) * 255.0);
	}
}
