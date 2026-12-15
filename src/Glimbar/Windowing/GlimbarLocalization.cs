using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static class GlimbarLocalization
{
	public sealed record Language
	{
		public string Code { get; set; }

		public string Name { get; set; }

		public bool Shaped { get; set; }

		public bool RightToLeft { get; set; }

		public Language(string code, string name, bool shaped = false, bool rightToLeft = false)
		{
			Code = code;
			Name = name;
			Shaped = shaped;
			RightToLeft = rightToLeft;
		}

		public void Deconstruct(out string code, out string name, out bool shaped, out bool rightToLeft) =>
			(code, name, shaped, rightToLeft) = (Code, Name, Shaped, RightToLeft);
	}

	public static readonly IReadOnlyList<Language> SupportedLanguages =
	[
		new Language("en", "English"),
		new Language("zh-Hans", "简体中文")
	];

	public static IReadOnlyList<(string Code, string Label)> GetLanguageOptions() =>
	[
		("auto", Translate("Same as Windows")),
		.. SupportedLanguages.Select(language => (language.Code, language.Name))
	];

	private static readonly IReadOnlyDictionary<string, string> NoTranslations = new Dictionary<string, string>(StringComparer.Ordinal);
	private static IReadOnlyDictionary<string, string> _translations = NoTranslations;
	private static bool _initialized;

	public static Language CurrentLanguage { get; private set; } = SupportedLanguages[0];

	public static event Action? LanguageChanged;

	public const int DefaultFontProbeCodePoint = 'A';

	public static int FontProbeCodePoint => CurrentLanguage.Code switch
	{
		"zh-Hans" => '中',
		_ => DefaultFontProbeCodePoint
	};

	public static void SetLanguage(string? languageCode)
	{
		string code = ResolveLanguageCode(languageCode);
		Language language = SupportedLanguages.FirstOrDefault(candidate =>
			string.Equals(candidate.Code, code, StringComparison.OrdinalIgnoreCase)) ?? SupportedLanguages[0];
		if (_initialized && language.Code == CurrentLanguage.Code)
		{
			return;
		}

		_translations = language.Code == "en" ? NoTranslations : LoadTranslations(language.Code);
		CurrentLanguage = language;
		_initialized = true;
		LanguageChanged?.Invoke();
	}

	public static string Translate(string key) =>
		_translations.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value) ? value : key;

	public static string TranslateFormat(string key, params object[] args)
	{
		try
		{
			return string.Format(CultureInfo.CurrentCulture, Translate(key), args);
		}
		catch (FormatException)
		{
			return string.Format(CultureInfo.CurrentCulture, key, args);
		}
	}

	internal static bool RefreshSystemLanguage(string preference)
	{
		if (preference != "auto")
			return false;

		string previous = CurrentLanguage.Code;
		SetLanguage(preference);
		return previous != CurrentLanguage.Code;
	}

	internal static string NormalizeLanguagePreference(string? languageCode)
	{
		if (string.IsNullOrWhiteSpace(languageCode))
		{
			return "auto";
		}

		string code = languageCode.Trim();
		if (string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase))
		{
			return "auto";
		}

		return IsChineseLanguageCode(code) ? "zh-Hans" : "en";
	}

	private static string ResolveLanguageCode(string? languageCode)
	{
		string preference = NormalizeLanguagePreference(languageCode);
		if (preference != "auto")
			return preference;

		return IsChineseLanguageCode(CultureInfo.CurrentUICulture.Name) ? "zh-Hans" : "en";
	}

	private static bool IsChineseLanguageCode(string code) =>
		code.Equals("zh", StringComparison.OrdinalIgnoreCase)
		|| code.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
		|| code.StartsWith("zh_", StringComparison.OrdinalIgnoreCase);

	private static IReadOnlyDictionary<string, string> LoadTranslations(string languageCode)
	{
		string resourceName = $"Glimbar.Localization.strings.{languageCode}.json";
		try
		{
			using var stream = typeof(GlimbarLocalization).Assembly.GetManifestResourceStream(resourceName);
			if (stream is null)
			{
				AppLogger.Log($"Language file missing: {languageCode}");
				return NoTranslations;
			}

			var translations = JsonSerializer.Deserialize(stream, LocalizationDictionaryJsonContext.Default.Translations);
			return translations is null ? NoTranslations : new Dictionary<string, string>(translations, StringComparer.Ordinal);
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Language file unreadable ({languageCode}): {exception.Message}");
			return NoTranslations;
		}
	}
}
