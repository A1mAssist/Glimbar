using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Media.Lyrics;

public static class AppDisplayNameMap
{
	public const string All = "all";

	public const string Only = "only";

	public const string Except = "except";

	private static readonly Dictionary<string, string> _displayNames = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["chrome"] = "Google Chrome",
		["msedge"] = "Microsoft Edge",
		["308046b0af4a39cb"] = "Firefox",
		["opera"] = "Opera",
		["brave"] = "Brave",
		["vlc"] = "VLC",
		["foobar2000"] = "foobar2000",
		["cloudmusic"] = "NetEase Cloud Music",
		["microsoft.zunemusic"] = "Media Player",
		["microsoft.zunevideo"] = "Movies & TV",
		["applemusic"] = "Apple Music"
	};

	public static string NormalizeFilterMode(string? value)
	{
		return value is Only or Except ? value : All;
	}

	public static bool MatchesFilter(string filterMode, IReadOnlyCollection<string> selectedApps, string appId)
	{
		bool selected = selectedApps.Any(app => NormalizeAppId(app) == NormalizeAppId(appId));
		return NormalizeFilterMode(filterMode) switch
		{
			Only => selectedApps.Count == 0 || selected,
			Except => !selected,
			_ => true
		};
	}

	public static string NormalizeAppId(string appId)
	{
		string normalized = appId.Trim().ToLowerInvariant();
		if (!normalized.EndsWith(".exe", StringComparison.Ordinal))
		{
			return normalized;
		}
		return normalized.Substring(0, normalized.Length - 4);
	}

	public static string GetDisplayName(string appId)
	{
		string normalized = NormalizeAppId(appId);
		if (normalized.Length == 0)
		{
			return "";
		}
		string key = normalized.Split('!')[0].Split('_')[0];
		if (_displayNames.TryGetValue(normalized, out string? value) || _displayNames.TryGetValue(key, out value))
		{
			return value;
		}
		string name = appId.Trim().Split('!')[0].Split('_')[0];
		if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return Capitalize(name.Substring(0, name.Length - 4));
		}
		int separator = name.LastIndexOf('.');
		return Capitalize((separator >= 0 && separator < name.Length - 1) ? name.Substring(separator + 1) : name);
	}

	private static string Capitalize(string text)
	{
		if (text.Length != 0)
		{
			return char.ToUpperInvariant(text[0]) + text.Substring(1);
		}
		return text;
	}
}
