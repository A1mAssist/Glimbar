using System.IO;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class FontCatalogTests
{
	[Fact]
	public void FontOptions_KeepEverySettingsChoiceAndItsDisplayName()
	{
		Assert.Equal(
			new[]
			{
				("geist", "Geist", "Geist"),
				("inter", "Inter", "Inter"),
				("roboto", "Roboto", "Roboto"),
				("notosans", "Noto Sans", "NotoSans"),
				("manrope", "Manrope", "Manrope"),
				("nunito", "Nunito", "Nunito")
			},
			FontCatalog.FontOptions);
		Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts"), FontCatalog.FontsDirectory);
	}

	[Fact]
	public void SelectFont_ChoosesTheRequestedFamilyAndResetsUnknownKeysToGeist()
	{
		try
		{
			FontCatalog.SelectFont("inter");
			Assert.Equal("Inter", FontCatalog.SelectedFontName);

			FontCatalog.SelectFont("not-a-font");
			Assert.Equal("Geist", FontCatalog.SelectedFontName);

			FontCatalog.SelectFont(null);
			Assert.Equal("Geist", FontCatalog.SelectedFontName);
		}
		finally
		{
			FontCatalog.SelectFont("geist");
		}
	}

	[Fact]
	public void SelectedFonts_LoadAllBundledFamiliesAndFourTextWeights()
	{
		try
		{
			Assert.True(Directory.Exists(FontCatalog.FontsDirectory));
			foreach ((string key, string familyName, _) in FontCatalog.FontOptions)
			{
				FontCatalog.SelectFont(key);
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
					Assert.Equal(familyName, typeface.FamilyName);
				}
			}
		}
		finally
		{
			FontCatalog.SelectFont("geist");
		}
	}

	[Fact]
	public void SpecializedFontsAndLanguageAwareTypefaceKeepTheirFallbacks()
	{
		Assert.NotNull(FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Normal));
		Assert.NotNull(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal));
		Assert.NotNull(FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Normal));
		Assert.NotNull(FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium));
		Assert.NotNull(FontCatalog.GetPixelTypeface());
		Assert.NotNull(FontCatalog.GetRoundedBoldTypeface());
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
