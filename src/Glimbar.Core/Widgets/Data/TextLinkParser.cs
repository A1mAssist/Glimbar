using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Common;

namespace Glimbar.Core.Widgets.Data;

public static class TextLinkParser
{
	public const int MaxCurrencyTargets = 3;
	public const int MaxLinks = 3;
	public const int MaxCities = 3;

	public static (string Base, IReadOnlyList<string> Targets) ParsePair(string? text)
	{
		var codes = SplitTokens(text?.Replace(':', ','))
			.Select(token => token.ToUpperInvariant())
			.Where(IsValidCode)
			.ToList();
		if (codes.Count == 0)
		{
			return ("USD", Array.Empty<string>());
		}
		string baseCurrency = codes[0];
		var targets = codes.Skip(1).Where(code => code != baseCurrency).Distinct().Take(MaxCurrencyTargets);
		return (baseCurrency, targets.ToList().AsReadOnly());
	}

	public static string FormatPair(string baseCurrency, IReadOnlyList<string> targets) =>
		targets.Count == 0 ? baseCurrency : baseCurrency + ": " + string.Join(", ", targets);

	private static bool IsValidCode(string code) => code.Length == 3 && code.All(char.IsAsciiLetter);

	public static IReadOnlyList<Uri> FindLinks(string? text)
	{
		var links = new List<Uri>();
		foreach (string token in SplitTokens(text))
		{
			string address = token.Contains("://", StringComparison.Ordinal) ? token : "https://" + token;
			if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
				|| (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
				|| !uri.Host.Contains('.') || links.Contains(uri))
			{
				continue;
			}
			links.Add(uri);
			if (links.Count == MaxLinks)
			{
				break;
			}
		}
		return links;
	}

	public static string GetDisplayHost(Uri uri) =>
		uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

	public static IReadOnlyList<ClockCity> ResolveCities(IEnumerable<string?> names, TimeSpan fallbackOffset)
	{
		var cities = new List<ClockCity>();
		foreach (string? name in names)
		{
			if (string.IsNullOrWhiteSpace(name))
			{
				continue;
			}
			string requested = name.Trim();
			var city = TimeZoneCatalog.Cities.FirstOrDefault(entry => string.Equals(entry.City, requested, StringComparison.OrdinalIgnoreCase));
			if (city is null || cities.Contains(city))
			{
				continue;
			}
			cities.Add(city);
			if (cities.Count == MaxCities)
			{
				break;
			}
		}
		if (cities.Count == 0)
		{
			cities.Add(TimeZoneCatalog.GetDefaultCity(fallbackOffset));
		}
		return cities;
	}

	private static IEnumerable<string> SplitTokens(string? text) =>
		(text ?? "").Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
