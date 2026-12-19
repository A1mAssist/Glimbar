namespace Glimbar.Core.Agents.Activity;

public record struct AccentPalette(RgbColor Fill, RgbColor Text, RgbColor HoverFill, RgbColor HoverText, RgbColor AsText)
{
	public static readonly RgbColor Black = new RgbColor(0, 0, 0);

	public static readonly RgbColor White = new RgbColor(byte.MaxValue, byte.MaxValue, byte.MaxValue);

	private const double _shadeStep = 0.18;

	private const double _minContrast = 4.5;

	public static AccentPalette FromColors(RgbColor baseColor, RgbColor textColor)
	{
		RgbColor foreground = GetContrastTextColor(baseColor);
		RgbColor hoverFill = ColorMath.Blend(baseColor, (foreground == Black) ? White : Black, 0.18);
		if (hoverFill == baseColor)
		{
			hoverFill = ColorMath.Blend(baseColor, foreground, 0.18);
		}
		return new AccentPalette(baseColor, foreground, hoverFill, GetContrastTextColor(hoverFill), EnsureContrast(baseColor, textColor));
	}

	public static RgbColor GetContrastTextColor(RgbColor color)
	{
		if (!(ColorMath.GetContrastRatio(color, Black) >= ColorMath.GetContrastRatio(color, White)))
		{
			return White;
		}
		return Black;
	}

	private static RgbColor EnsureContrast(RgbColor color, RgbColor background)
	{
		RgbColor candidate = color;
		int step = 1;
		// Move away from the background towards the ink that reads well on it: white on a
		// dark surface, black on a light one. Blending toward white unconditionally turned
		// every accent into white on the light themes, where it had no contrast at all.
		RgbColor ink = GetContrastTextColor(background);
		while (ColorMath.GetContrastRatio(candidate, background) < _minContrast && step <= 20)
		{
			candidate = ColorMath.Blend(color, ink, (double)step * 0.05);
			step++;
		}
		return candidate;
	}
}
