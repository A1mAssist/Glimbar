using System.IO;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class FontCatalogTests
{
	[Fact]
	public void BundledFontsUseTheSingleGlimbarTypeSystem()
	{
		Assert.Equal("Sora", FontCatalog.SelectedFontName);
		Assert.Equal("Sora", FontCatalog.SelectedFontFile);
		Assert.Equal(
			new[] { "Microsoft YaHei UI", "Microsoft YaHei" },
			FontCatalog.SimplifiedChineseFamilies);
		Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts"), FontCatalog.FontsDirectory);
	}

	[Fact]
	public void BundledFonts_LoadFourSoraWeightsAndIBMPlexMono()
	{
		Assert.True(Directory.Exists(FontCatalog.FontsDirectory));
		foreach (SKFontStyleWeight weight in new[]
		{
			SKFontStyleWeight.Normal,
			SKFontStyleWeight.Medium,
			SKFontStyleWeight.SemiBold,
			SKFontStyleWeight.Bold
		})
		{
			SKTypeface? typeface = FontCatalog.GetSelectedTypeface(weight);
			Assert.NotNull(typeface);
			Assert.Equal("Sora", typeface.FamilyName);
			Assert.Equal((int)weight, typeface.FontWeight);
		}
		SKTypeface? regular = FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Normal);
		SKTypeface? medium = FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium);
		Assert.NotNull(regular);
		Assert.NotNull(medium);
		Assert.Equal("IBM Plex Mono", regular.FamilyName);
		Assert.Equal("IBM Plex Mono", medium.FamilyName);
	}

	[Fact]
	public void ChineseFallback_UsesTheNativeWindowsChineseFace()
	{
		foreach (SKFontStyleWeight weight in new[]
		{
			SKFontStyleWeight.Normal,
			SKFontStyleWeight.Medium,
			SKFontStyleWeight.SemiBold,
			SKFontStyleWeight.Bold
		})
		{
			SKTypeface? fallback = FontCatalog.MatchFallbackTypeface("Sora", weight, '中');
			Assert.NotNull(fallback);
			Assert.Contains(fallback.FamilyName, new[]
			{
				"Microsoft YaHei UI", "Microsoft YaHei", "Microsoft JhengHei UI", "Microsoft JhengHei"
			});
			Assert.True(FontCatalog.ContainsGlyph(fallback, '中'));
			Assert.True(FontCatalog.ContainsGlyph(fallback, '，'));
		}
	}

	[Fact]
	public void SpecializedFontsAndLanguageAwareTypefaceKeepTheirFallbacks()
	{
		Assert.NotNull(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal));
		Assert.NotNull(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal));
		Assert.Equal("Sora", FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal)?.FamilyName);
		Assert.NotNull(FontCatalog.GetIconTypeface());
	}

	[Fact]
	public void Hinting_DisablesHintingForCatalogFontsOnly()
	{
		SKTypeface? bundledTypeface = FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal);

		Assert.NotNull(bundledTypeface);
		Assert.Equal(SKFontHinting.None, FontCatalog.GetHintingMode(bundledTypeface));
		Assert.Equal(SKFontHinting.Normal, FontCatalog.GetHintingMode(SKTypeface.Default));
		Assert.Equal(SKFontHinting.Normal, FontCatalog.GetHintingMode(null));
	}
}
