using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Formatting;

public static class TimezoneAliases
{
	private static readonly Dictionary<string, string> CityAliases = new(StringComparer.OrdinalIgnoreCase)
	{
		["Calcutta"] = "Kolkata",
		["Saigon"] = "Ho Chi Minh City",
		["Katmandu"] = "Kathmandu",
		["Rangoon"] = "Yangon",
		["Kiev"] = "Kyiv",
		["Ulan Bator"] = "Ulaanbaatar",
		["Godthab"] = "Nuuk",
		["Asmera"] = "Asmara",
		["Dacca"] = "Dhaka"
	};

	public static string? GetCityLabel(string? zoneId, string? region)
	{
		if (string.IsNullOrWhiteSpace(zoneId))
			return null;

		// These case-sensitive legacy prefixes identify time rules rather than cities.
		int separator = zoneId.IndexOf('/');
		if (separator < 0 || zoneId.AsSpan(0, separator) is "Etc" or "SystemV" or "US" or "Canada" or "Mexico" or "Brazil" or "Chile")
			return null;

		string city = zoneId[(zoneId.LastIndexOf('/') + 1)..].Replace('_', ' ').Trim();
		if (city.Length == 0 || city.Any(char.IsDigit))
			return null;

		city = CityAliases.GetValueOrDefault(city, city);
		return string.IsNullOrWhiteSpace(region) ? city : $"{city}, {region.Trim()}";
	}
}
