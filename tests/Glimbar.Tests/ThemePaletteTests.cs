using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Core.Agents.Activity;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class ThemePaletteTests
{
	[Fact]
	public void SurfaceOptions_KeepEveryThemeAndOnlyOfferAcrylicWhenSupported()
	{
		var expectedKeys = new List<string>
		{
			"black", "pureblack", "purewhite", "graphite", "glass"
		};
		if (AcrylicWindowTarget.IsSupported())
		{
			expectedKeys.Add("acrylic");
		}
		expectedKeys.AddRange(["chroma", "chromablack", "rose", "lavender", "peach", "sakura", "candyglass", "christmas"]);

		Assert.Equal(expectedKeys, ThemePalette.SurfaceOptions.Select(option => option.Key));
		Assert.Equal(
			["rose", "lavender", "peach", "sakura", "candyglass", "christmas"],
			ThemePalette.SurfacesWithMatchingAccents.Select(option => option.Key));
	}

	[Fact]
	public void AccentOptions_KeepAllNamedAccents()
	{
		Assert.Equal(
			["white", "system", "blue", "purple", "pink", "orange", "green", "teal", "blush", "lilac", "peach", "sakura", "holly", "custom"],
			ThemePalette.AccentOptions.Select(option => option.Key));
	}

	[Theory]
	[InlineData("pureblack", 0, 0, 0, 255, false)]
	[InlineData("purewhite", 255, 255, 255, 255, false)]
	[InlineData("graphite", 28, 28, 30, 255, false)]
	[InlineData("glass", 20, 20, 22, 210, true)]
	[InlineData("chroma", 210, 214, 220, 255, false)]
	[InlineData("chromablack", 26, 28, 32, 255, false)]
	[InlineData("rose", 58, 23, 43, 255, false)]
	[InlineData("lavender", 39, 29, 64, 255, false)]
	[InlineData("peach", 58, 34, 28, 255, false)]
	[InlineData("sakura", 44, 21, 34, 255, false)]
	[InlineData("candyglass", 58, 22, 44, 200, true)]
	[InlineData("christmas", 20, 20, 22, 210, true)]
	public void Resolve_PreservesSurfaceColorsAndGlass(string surfaceKey, byte red, byte green, byte blue, byte alpha, bool glass)
	{
		ThemePalette theme = ThemePalette.Resolve(surfaceKey, "white");

		Assert.Equal(new SKColor(red, green, blue, alpha), theme.Pill);
		Assert.Equal(glass, theme.Glass);
		Assert.Equal(surfaceKey, theme.Name);
	}

	[Fact]
	public void Resolve_AcrylicKeepsItsPlatformAvailabilityBehavior()
	{
		ThemePalette theme = ThemePalette.Resolve("acrylic", "white");

		if (AcrylicWindowTarget.IsSupported())
		{
			Assert.Equal("acrylic", theme.Name);
			Assert.Equal(new SKColor(18, 18, 20, 158), theme.Pill);
			Assert.True(theme.Glass);
		}
		else
		{
			Assert.Equal("black", theme.Name);
			Assert.Equal(new SKColor(11, 11, 12), theme.Pill);
			Assert.False(theme.Glass);
		}
	}

	[Fact]
	public void Resolve_UsesDarkNeutralBackgroundForBrightAccentsOnLightSurfaces()
	{
		Assert.Equal(new SKColor(28, 28, 30), ThemePalette.Resolve("purewhite", "white").Accent);
		Assert.Equal(new SKColor(28, 28, 30), ThemePalette.Resolve("chroma", "white").Accent);
		Assert.Equal(SKColors.White, ThemePalette.Resolve("rose", "white").Accent);
	}

	[Fact]
	public void ResolveAccent_PreservesEveryBuiltInColorAndWhiteFallback()
	{
		var accents = new Dictionary<string, SKColor>
		{
			["blue"] = new(10, 132, 255),
			["purple"] = new(191, 90, 242),
			["pink"] = new(255, 55, 95),
			["orange"] = new(255, 159, 10),
			["green"] = new(48, 209, 88),
			["teal"] = new(100, 210, 255),
			["blush"] = new(255, 143, 177),
			["lilac"] = new(195, 166, 255),
			["peach"] = new(255, 179, 138),
			["sakura"] = new(255, 183, 197),
			["holly"] = new(229, 72, 77)
		};

		foreach ((string key, SKColor expected) in accents)
		{
			Assert.Equal(expected, ThemePalette.ResolveAccent(key));
		}
		Assert.Equal(SKColors.White, ThemePalette.ResolveAccent("white"));
		Assert.Equal(SKColors.White, ThemePalette.ResolveAccent("unknown"));
	}

	[Fact]
	public void ResolveAccent_CustomColourUsesItsValueAndFallsBackToLilac()
	{
		Assert.Equal(new SKColor(0x12, 0xAB, 0xEF), ThemePalette.ResolveAccent("custom", "#12abef"));
		Assert.Equal(new SKColor(195, 166, 255), ThemePalette.ResolveAccent("custom", null));
		Assert.Equal(new SKColor(195, 166, 255), ThemePalette.ResolveAccent("custom", "red"));
		Assert.Equal(new SKColor(195, 166, 255), ThemePalette.ResolveAccent("custom", "#12345"));
		Assert.Equal("#12ABEF", ThemePalette.NormalizeCustomAccent(" #12abef "));
		Assert.Equal("#C3A6FF", ThemePalette.NormalizeCustomAccent("nonsense"));
		Assert.Equal(new SKColor(0x12, 0xAB, 0xEF), ThemePalette.Resolve("black", "custom", "#12ABEF").Accent);
	}

	[Theory]
	[InlineData("rose", "blush")]
	[InlineData("candyglass", "blush")]
	[InlineData("lavender", "lilac")]
	[InlineData("peach", "peach")]
	[InlineData("sakura", "sakura")]
	[InlineData("christmas", "holly")]
	[InlineData("glass", null)]
	public void GetMatchingAccentKey_UsesTheSurfaceAccent(string surfaceKey, string? expectedAccentKey)
	{
		Assert.Equal(expectedAccentKey, ThemePalette.GetMatchingAccentKey(surfaceKey));
	}

	[Theory]
	[InlineData("glass", true)]
	[InlineData("candyglass", true)]
	[InlineData("christmas", true)]
	[InlineData("acrylic", false)]
	[InlineData("rose", false)]
	[InlineData("unknown", false)]
	public void UsesGlassBlur_KeepsAcrylicSeparateFromGlassThemes(string surfaceKey, bool expected)
	{
		Assert.Equal(expected, ThemePalette.UsesGlassBlur(surfaceKey));
	}

	[Fact]
	public void ColorConversions_PreserveRgbAndDiscardAlphaLikeTheOriginalRgbPalette()
	{
		RgbColor rgb = ThemePalette.ToRgb(new SKColor(35, 69, 144, 17));

		Assert.Equal(new RgbColor(35, 69, 144), rgb);
		Assert.Equal(new SKColor(35, 69, 144), ThemePalette.ToSkColor(rgb));
	}

	[Fact]
	public void LightSurface_RequiresAnOpaqueLightPill()
	{
		Assert.True(ThemePalette.Resolve("purewhite", "blue").LightSurface);
		Assert.False(ThemePalette.Resolve("glass", "blue").LightSurface);
		Assert.False(ThemePalette.Resolve("black", "blue").LightSurface);
	}
}
