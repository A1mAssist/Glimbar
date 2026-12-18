using System;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	public record struct BulbPlace(int Index, SKPoint At, float Slope);

	public const string ChristmasThemeName = "christmas";

	private static readonly SKColor[] BulbColors = new SKColor[4]
	{
		new SKColor(byte.MaxValue, 69, 58),
		new SKColor(byte.MaxValue, 196, 69),
		new SKColor(59, 217, 107),
		new SKColor(76, 158, byte.MaxValue)
	};

	private static readonly SKColor SocketColor = new SKColor(30, 59, 42);

	private static readonly SKColor WireColor = new SKColor(20, 42, 29);

	private static readonly SKColor SnowHighlight = new SKColor(250, 252, byte.MaxValue);

	private static readonly SKColor SnowShadow = new SKColor(200, 214, 230);

	private static readonly SKColor LeafShadow = new SKColor(15, 74, 38);

	private static readonly SKColor LeafHighlight = new SKColor(46, 138, 74);

	private static readonly SKColor BerryColor = new SKColor(216, 31, 46);

	[ThreadStatic]
	private static SKColor[][]? _gradientColors;

	[ThreadStatic]
	private static float[][]? _gradientStops;

	private static SKPaint CreatePaint() => new SKPaint { IsAntialias = true };

	private static SKColor[] GradientColors(int count)
	{
		SKColor[][] cache = _gradientColors ??= new SKColor[5][];
		return cache[count] ??= new SKColor[count];
	}

	private static float[] GradientStops(int count)
	{
		float[][] cache = _gradientStops ??= new float[5][];
		return cache[count] ??= new float[count];
	}

	public static bool IsChristmasTheme(ThemePalette theme)
	{
		return theme.Name == ChristmasThemeName;
	}

	public static SKColor GetBulbColor(int index)
	{
		return BulbColors[(index % BulbColors.Length + BulbColors.Length) % BulbColors.Length];
	}

	public static float HashToUnitFloat(int seed)
	{
		int hash = seed * -1640531535;
		int mixed = (hash ^ (hash >>> 15)) * -2048144777;
		return (float)(uint)((mixed ^ (mixed >>> 13)) & 0xFFFFFF) / 16777216f;
	}

	public static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);

	private static SKColor LerpColor(SKColor fromColor, SKColor toColor, float amount)
	{
		amount = Clamp01(amount);
		return new SKColor(
			(byte)(fromColor.Red + (toColor.Red - fromColor.Red) * amount),
			(byte)(fromColor.Green + (toColor.Green - fromColor.Green) * amount),
			(byte)(fromColor.Blue + (toColor.Blue - fromColor.Blue) * amount),
			(byte)(fromColor.Alpha + (toColor.Alpha - fromColor.Alpha) * amount));
	}
}
