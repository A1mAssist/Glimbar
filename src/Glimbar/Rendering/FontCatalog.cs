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
	internal const string SelectedFontFile = "Sora";
	internal const string SelectedFontName = "Sora";
	internal static readonly IReadOnlyList<string> SimplifiedChineseFamilies =
		["Noto Sans SC", "Microsoft YaHei UI", "Microsoft YaHei"];
	private static readonly string[] ChineseLanguages = ["zh-Hans"];
	private static readonly Lazy<SKTypeface?> IconTypeface = new(() => GetTypeface("RemixIcon", "Regular.ttf"));

	public static string FontsDirectory => Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts");

	public static SKTypeface? GetDefaultTypeface(SKFontStyleWeight weight) => GetTypeface("Sora", GetStyleFile(weight));

	public static SKTypeface? GetSelectedTypeface(SKFontStyleWeight weight) => GetDefaultTypeface(weight);

	internal static SKTypeface? GetIconTypeface() => IconTypeface.Value;

	internal static bool ContainsGlyph(SKTypeface? face, int codePoint)
	{
		if (face is null) return false;
		using var font = face.ToFont();
		return font.ContainsGlyph(codePoint);
	}

	// The bundled Latin face is the base of mixed lines. Resolve missing glyphs per run
	// so Chinese uses Noto Sans SC and rarely used symbols fall back to system fonts.
	public static SKTypeface? GetTypefaceForCurrentLanguage(SKFontStyleWeight weight) => GetSelectedTypeface(weight);

	internal static SKTypeface? MatchFallbackTypeface(string family, SKFontStyleWeight weight, int codePoint)
	{
		// Keep Han, CJK punctuation and full-width forms together even on non-Chinese Windows.
		bool chinese = codePoint is >= 0x3000 and <= 0x303F or >= 0x3400 and <= 0x4DBF
			or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0xFF01 and <= 0xFF60
			or >= 0xFFE0 and <= 0xFFE6 or >= 0x20000 and <= 0x2FA1F or >= 0x30000 and <= 0x323AF;
		if (chinese)
		{
			SKTypeface? bundled = GetTypeface("NotoSansSC", GetStyleFile(weight));
			if (ContainsGlyph(bundled, codePoint))
			{
				return bundled;
			}
			foreach (string chineseFamily in SimplifiedChineseFamilies.Skip(1))
			{
				SKTypeface? system = SKFontManager.Default.MatchCharacter(chineseFamily, weight,
					SKFontStyleWidth.Normal, SKFontStyleSlant.Upright, ChineseLanguages, codePoint);
				if (ContainsGlyph(system, codePoint))
				{
					return system;
				}
			}
		}
		SKTypeface? match = SKFontManager.Default.MatchCharacter(family, weight, SKFontStyleWidth.Normal,
			SKFontStyleSlant.Upright, chinese ? ChineseLanguages : null, codePoint);
		return ContainsGlyph(match, codePoint) ? match : null;
	}

	public static SKTypeface? GetMonospacedTypeface(SKFontStyleWeight weight)
	{
		string style = weight >= SKFontStyleWeight.Bold ? "Bold.ttf"
			: weight >= SKFontStyleWeight.SemiBold ? "SemiBold.ttf"
			: weight >= SKFontStyleWeight.Medium ? "Medium.ttf"
			: "Regular.ttf";
		return GetTypeface("IBMPlexMono", style) ?? GetTypeface("IBMPlexMono", "Regular.ttf");
	}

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
