using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.Common;

public static class LanguageTag
{
	public record struct LanguageTagValue(string Language, string Region)
	{
		public string? InputMethod { get; init; }
		public bool IsInputModeKnown { get; init; } = true;
		public bool IsCompact => Region.Length == 0 && Language is "中" or "英";
	}

	public static LanguageTagValue FromLanguageId(long languageId)
	{
		// The low word identifies the language even for custom IMEs and sign-extended HKLs.
		int language = (int)(languageId & 0xFFFF);
		if (language is 0x0804 or 0x1004) // zh-CN, zh-SG
			return new LanguageTagValue("中", "");
		CultureInfo? culture = FindCulture(language);
		if (culture is null)
			return new LanguageTagValue("?", "");
		int layoutId = (int)((languageId >> 16) & 0xFFFF);
		bool customLayout = (layoutId & 0xF000) is 0xE000 or 0xF000;
		string? region = customLayout ? null : GetRegionCode(FindCulture(layoutId));
		return new LanguageTagValue(culture.ThreeLetterISOLanguageName.ToUpperInvariant(), region ?? GetRegionCode(culture) ?? "");
	}

	public static LanguageTagValue FromLanguageId(long languageId, bool? chineseInputMode)
		=> FromLanguageId(languageId, chineseInputMode, isMicrosoftPinyin: false);

	public static LanguageTagValue FromLanguageId(long languageId, bool? chineseInputMode, bool isMicrosoftPinyin)
	{
		LanguageTagValue value = FromLanguageId(languageId);
		if (value.Language != "中")
			return value;

		return value with
		{
			Language = chineseInputMode is { } isChinese && !isChinese ? "英" : "中",
			InputMethod = isMicrosoftPinyin ? "拼" : null,
			IsInputModeKnown = chineseInputMode.HasValue
		};
	}

	public static bool IsSimplifiedChineseLayout(long languageId) =>
		(languageId & 0xFFFF) is 0x0804 or 0x1004;

	// The region line only distinguishes layouts that share a language but name different regions.
	public static bool HasRegionDistinction(long languageId, IReadOnlyList<long> loadedLayoutIds)
	{
		LanguageTagValue current = FromLanguageId(languageId);
		if (current.Region.Length == 0)
			return false;
		for (int index = 0; index < loadedLayoutIds.Count; index++)
		{
			LanguageTagValue other = FromLanguageId(loadedLayoutIds[index]);
			if (other.Language == current.Language && other.Region != current.Region)
				return true;
		}
		return false;
	}

	public static bool IsValidLanguageId(int languageId)
	{
		return languageId > 1;
	}

	public static long NextId(IReadOnlyList<long> ids, long currentId)
	{
		if (ids.Count == 0)
		{
			return currentId;
		}
		for (int index = 0; index < ids.Count; index++)
		{
			if (ids[index] == currentId)
			{
				return ids[(index + 1) % ids.Count];
			}
		}
		return ids[0];
	}

	private static CultureInfo? FindCulture(int languageId)
	{
		if (languageId is 0 or 1024 or 2048 or 3072 or 4096)
		{
			return null;
		}
		try
		{
			return CultureInfo.GetCultureInfo(languageId);
		}
		catch (CultureNotFoundException)
		{
			return null;
		}
	}

	private static string? GetRegionCode(CultureInfo? culture)
	{
		if (culture == null || culture.IsNeutralCulture || culture.Name.Length == 0)
		{
			return null;
		}
		try
		{
			return new RegionInfo(culture.Name).TwoLetterISORegionName.ToUpperInvariant();
		}
		catch (ArgumentException)
		{
			return null;
		}
	}
}
