using Glimbar.Core.Agents.Activity;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class AccentPaletteContrastTests
{
	private static readonly RgbColor White = new(byte.MaxValue, byte.MaxValue, byte.MaxValue);
	private static readonly RgbColor NearWhite = new(210, 214, 220);
	private static readonly RgbColor Dark = new(11, 11, 12);

	[Theory]
	[InlineData(10, 132, 255)]
	[InlineData(195, 166, 255)]
	[InlineData(255, 159, 10)]
	public void AccentTextStaysReadableOnLightSurfaces(int red, int green, int blue)
	{
		RgbColor accent = new((byte)red, (byte)green, (byte)blue);
		Assert.True(ColorMath.GetContrastRatio(AccentPalette.FromColors(accent, White).AsText, White) >= 4.5);
		Assert.True(ColorMath.GetContrastRatio(AccentPalette.FromColors(accent, NearWhite).AsText, NearWhite) >= 4.5);
	}

	[Fact]
	public void AccentTextStaysReadableOnDarkSurfaces()
	{
		AccentPalette palette = AccentPalette.FromColors(new RgbColor(10, 132, 255), Dark);
		Assert.True(ColorMath.GetContrastRatio(palette.AsText, Dark) >= 4.5);
	}
}
