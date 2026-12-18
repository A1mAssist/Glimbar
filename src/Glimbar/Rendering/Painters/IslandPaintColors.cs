using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal static class IslandPaintColors
{
	internal static readonly SKColor SubtleWhite = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, 20);
	internal static readonly SKColor TranslucentWhite = new(byte.MaxValue, byte.MaxValue, byte.MaxValue, 31);
	internal static readonly SKColor NightLightOrange = new(byte.MaxValue, 159, 10);
	internal static readonly SKColor WaitingAmber = new(byte.MaxValue, 179, 64);
	internal static readonly SKColor WorkingCyan = new(100, 210, byte.MaxValue);

	internal static int PaletteSeed(string text)
	{
		int hash = 17;
		foreach (char character in text)
			hash = hash * 31 + character;
		return hash;
	}

	internal static SKColor Blend(SKColor fromColor, SKColor toColor, float amount) =>
		new((byte)((float)(int)fromColor.Red + (float)(toColor.Red - fromColor.Red) * amount),
			(byte)((float)(int)fromColor.Green + (float)(toColor.Green - fromColor.Green) * amount),
			(byte)((float)(int)fromColor.Blue + (float)(toColor.Blue - fromColor.Blue) * amount), fromColor.Alpha);
}
