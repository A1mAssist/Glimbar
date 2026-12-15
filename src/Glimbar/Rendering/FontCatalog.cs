using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.App;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class FontCatalog
{
	private static readonly Dictionary<(string Family, string StyleFile), SKTypeface?> TypefaceCache = new();
	private static readonly object CacheLock = new();
	private static volatile string _selectedFontFile = "Geist";
	internal static string SelectedFontFile => _selectedFontFile;
	internal static readonly IReadOnlyList<string> SimplifiedChineseFamilies =
		["Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans SC"];
	private static readonly Lazy<string?> ChineseFamily = new(() => SimplifiedChineseFamilies.FirstOrDefault(
		family => ContainsGlyph(SKFontManager.Default.MatchFamily(family), '中')));
	private static readonly string[] ChineseLanguages = ["zh-Hans"];

	public static readonly IReadOnlyList<(string Key, string Label, string File)> FontOptions =
	[
		("geist", "Geist", "Geist"),
		("inter", "Inter", "Inter"),
		("roboto", "Roboto", "Roboto"),
		("notosans", "Noto Sans", "NotoSans"),
		("manrope", "Manrope", "Manrope"),
		("nunito", "Nunito", "Nunito")
	];

	public static string SelectedFontName =>
		FontOptions.FirstOrDefault(font => font.File == _selectedFontFile).Label ?? "Geist";

	public static string FontsDirectory => Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");

	public static void SelectFont(string? fontKey)
	{
		_selectedFontFile = FontOptions.FirstOrDefault(font => font.Key == fontKey).File ?? "Geist";
	}

	public static SKTypeface? GetDefaultTypeface(SKFontStyleWeight weight) => GetTypeface("Geist", GetStyleFile(weight));

	public static SKTypeface? GetSelectedTypeface(SKFontStyleWeight weight)
	{
		SKTypeface? selectedTypeface = GetTypeface(_selectedFontFile, GetStyleFile(weight));
		return selectedTypeface ?? GetDefaultTypeface(weight);
	}

	internal static bool ContainsGlyph(SKTypeface? face, int codePoint)
	{
		if (face is null) return false;
		using var font = face.ToFont();
		return font.ContainsGlyph(codePoint);
	}

	// This is the base face of a mixed line. Resolve missing glyphs per run so a Chinese
	// UI doesn't replace the user's choice for Latin text, numbers and shortcuts.
	public static SKTypeface? GetTypefaceForCurrentLanguage(SKFontStyleWeight weight) => GetSelectedTypeface(weight);

	internal static SKTypeface? MatchFallbackTypeface(string family, SKFontStyleWeight weight, int codePoint)
	{
		// Keep Han, CJK punctuation and full-width forms together even on non-Chinese Windows.
		bool chinese = codePoint is >= 0x3000 and <= 0x303F or >= 0x3400 and <= 0x4DBF
			or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFF01 and <= 0xFF60
			or >= 0xFFE0 and <= 0xFFE6 or >= 0x20000 and <= 0x2FA1F or >= 0x30000 and <= 0x323AF;
		var match = SKFontManager.Default.MatchCharacter(chinese ? ChineseFamily.Value ?? family : family,
			weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, chinese ? ChineseLanguages : null, codePoint);
		return ContainsGlyph(match, codePoint) ? match : null;
	}

	public static SKTypeface? GetMonospacedTypeface(SKFontStyleWeight weight) =>
		GetTypeface("GeistMono", weight >= SKFontStyleWeight.Medium ? "Medium.ttf" : "Regular.ttf");

	public static SKTypeface? GetPixelTypeface() => GetTypeface("GeistPixel", "Square.ttf");

	public static SKTypeface? GetRoundedBoldTypeface() => GetTypeface("Quicksand", "Bold.otf");

	public static SKFontHinting GetHintingMode(SKTypeface? typeface)
	{
		if (typeface is null)
		{
			return SKFontHinting.Normal;
		}

		lock (CacheLock)
		{
			return TypefaceCache.ContainsValue(typeface)
				? SKFontHinting.None
				: SKFontHinting.Normal;
		}
	}

	private static string GetStyleFile(SKFontStyleWeight weight)
	{
		if (weight >= SKFontStyleWeight.SemiBold)
		{
			return weight < SKFontStyleWeight.Bold ? "SemiBold.ttf" : "Bold.ttf";
		}

		return weight < SKFontStyleWeight.Medium ? "Regular.ttf" : "Medium.ttf";
	}

	private static SKTypeface? GetTypeface(string family, string styleFile)
	{
		lock (CacheLock)
		{
			// Faces are shared by all windows. Only the catalog owns the loaded files.
			if (TypefaceCache.TryGetValue((family, styleFile), out SKTypeface? cachedTypeface))
			{
				return cachedTypeface;
			}

			string fileName = $"{family}-{styleFile}";
			string path = Path.Combine(FontsDirectory, fileName);
			try
			{
				cachedTypeface = File.Exists(path) ? SKTypeface.FromFile(path) : null;
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Font {fileName}: {exception.Message}");
			}

			if (cachedTypeface is null)
			{
				AppLogger.Log($"Font {fileName} is missing; the system font stands in.");
			}
			TypefaceCache[(family, styleFile)] = cachedTypeface;
			return cachedTypeface;
		}
	}
}
