using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Core.Common;

public static class TimeZoneCatalog
{
	public static readonly IReadOnlyList<ClockCity> Cities = Array.AsReadOnly<ClockCity>(new ClockCity[225]
	{
		new ClockCity("Pago Pago", "UTC-11"),
		new ClockCity("Honolulu", "Hawaiian Standard Time"),
		new ClockCity("Adak", "Aleutian Standard Time"),
		new ClockCity("Marquesas Islands", "Marquesas Standard Time"),
		new ClockCity("Anchorage", "Alaskan Standard Time"),
		new ClockCity("Gambier Islands", "UTC-09"),
		new ClockCity("Los Angeles", "Pacific Standard Time"),
		new ClockCity("San Francisco", "Pacific Standard Time"),
		new ClockCity("Seattle", "Pacific Standard Time"),
		new ClockCity("Tijuana", "Pacific Standard Time (Mexico)"),
		new ClockCity("Pitcairn Islands", "UTC-08"),
		new ClockCity("Vancouver", "British Columbia Standard Time", "US Mountain Standard Time"),
		new ClockCity("Whitehorse", "Yukon Standard Time", "US Mountain Standard Time"),
		new ClockCity("Denver", "Mountain Standard Time"),
		new ClockCity("Phoenix", "US Mountain Standard Time"),
		new ClockCity("Mazatlán", "Mountain Standard Time (Mexico)"),
		new ClockCity("Calgary", "Alberta Standard Time", "Canada Central Standard Time"),
		new ClockCity("Edmonton", "Alberta Standard Time", "Canada Central Standard Time"),
		new ClockCity("Chicago", "Central Standard Time"),
		new ClockCity("Dallas", "Central Standard Time"),
		new ClockCity("Houston", "Central Standard Time"),
		new ClockCity("Regina", "Canada Central Standard Time"),
		new ClockCity("Mexico City", "Central Standard Time (Mexico)"),
		new ClockCity("Guadalajara", "Central Standard Time (Mexico)"),
		new ClockCity("Monterrey", "Central Standard Time (Mexico)"),
		new ClockCity("Guatemala City", "Central America Standard Time"),
		new ClockCity("San Salvador", "Central America Standard Time"),
		new ClockCity("Easter Island", "Easter Island Standard Time"),
		new ClockCity("Winnipeg", "Manitoba Standard Time", "SA Pacific Standard Time"),
		new ClockCity("New York", "Eastern Standard Time"),
		new ClockCity("Washington, D.C.", "Eastern Standard Time"),
		new ClockCity("Boston", "Eastern Standard Time"),
		new ClockCity("Atlanta", "Eastern Standard Time"),
		new ClockCity("Miami", "Eastern Standard Time"),
		new ClockCity("Toronto", "Eastern Standard Time"),
		new ClockCity("Montreal", "Eastern Standard Time"),
		new ClockCity("Ottawa", "Eastern Standard Time"),
		new ClockCity("Indianapolis", "US Eastern Standard Time"),
		new ClockCity("Cancún", "Eastern Standard Time (Mexico)"),
		new ClockCity("Havana", "Cuba Standard Time"),
		new ClockCity("Port-au-Prince", "Haiti Standard Time"),
		new ClockCity("Grand Turk", "Turks And Caicos Standard Time"),
		new ClockCity("Bogotá", "SA Pacific Standard Time"),
		new ClockCity("Lima", "SA Pacific Standard Time"),
		new ClockCity("Quito", "SA Pacific Standard Time"),
		new ClockCity("Panama City", "SA Pacific Standard Time"),
		new ClockCity("Kingston", "SA Pacific Standard Time"),
		new ClockCity("Halifax", "Atlantic Standard Time"),
		new ClockCity("Bermuda", "Atlantic Standard Time"),
		new ClockCity("Caracas", "Venezuela Standard Time"),
		new ClockCity("Santo Domingo", "SA Western Standard Time"),
		new ClockCity("San Juan", "SA Western Standard Time"),
		new ClockCity("La Paz", "SA Western Standard Time"),
		new ClockCity("Manaus", "SA Western Standard Time"),
		new ClockCity("Georgetown", "SA Western Standard Time"),
		new ClockCity("Cuiabá", "Central Brazilian Standard Time"),
		new ClockCity("Santiago", "Pacific SA Standard Time"),
		new ClockCity("St. John's", "Newfoundland Standard Time"),
		new ClockCity("São Paulo", "E. South America Standard Time"),
		new ClockCity("Rio de Janeiro", "E. South America Standard Time"),
		new ClockCity("Brasília", "E. South America Standard Time"),
		new ClockCity("Salvador", "Bahia Standard Time"),
		new ClockCity("Palmas", "Tocantins Standard Time"),
		new ClockCity("Fortaleza", "SA Eastern Standard Time"),
		new ClockCity("Cayenne", "SA Eastern Standard Time"),
		new ClockCity("Buenos Aires", "Argentina Standard Time"),
		new ClockCity("Montevideo", "Montevideo Standard Time"),
		new ClockCity("Asunción", "Paraguay Standard Time"),
		new ClockCity("Punta Arenas", "Magallanes Standard Time"),
		new ClockCity("Saint-Pierre", "Saint Pierre Standard Time"),
		new ClockCity("South Georgia", "UTC-02"),
		new ClockCity("Nuuk", "Greenland Standard Time"),
		new ClockCity("Azores", "Azores Standard Time"),
		new ClockCity("Praia", "Cape Verde Standard Time"),
		new ClockCity("UTC", "UTC"),
		new ClockCity("London", "GMT Standard Time"),
		new ClockCity("Dublin", "GMT Standard Time"),
		new ClockCity("Edinburgh", "GMT Standard Time"),
		new ClockCity("Lisbon", "GMT Standard Time"),
		new ClockCity("Reykjavik", "Greenwich Standard Time"),
		new ClockCity("Accra", "Greenwich Standard Time"),
		new ClockCity("Dakar", "Greenwich Standard Time"),
		new ClockCity("Casablanca", "Morocco Standard Time"),
		new ClockCity("São Tomé", "Sao Tome Standard Time"),
		new ClockCity("Paris", "Romance Standard Time"),
		new ClockCity("Brussels", "Romance Standard Time"),
		new ClockCity("Copenhagen", "Romance Standard Time"),
		new ClockCity("Madrid", "Romance Standard Time"),
		new ClockCity("Berlin", "W. Europe Standard Time"),
		new ClockCity("Amsterdam", "W. Europe Standard Time"),
		new ClockCity("Rome", "W. Europe Standard Time"),
		new ClockCity("Vienna", "W. Europe Standard Time"),
		new ClockCity("Zurich", "W. Europe Standard Time"),
		new ClockCity("Stockholm", "W. Europe Standard Time"),
		new ClockCity("Oslo", "W. Europe Standard Time"),
		new ClockCity("Prague", "Central Europe Standard Time"),
		new ClockCity("Budapest", "Central Europe Standard Time"),
		new ClockCity("Belgrade", "Central Europe Standard Time"),
		new ClockCity("Warsaw", "Central European Standard Time"),
		new ClockCity("Zagreb", "Central European Standard Time"),
		new ClockCity("Lagos", "W. Central Africa Standard Time"),
		new ClockCity("Algiers", "W. Central Africa Standard Time"),
		new ClockCity("Tunis", "W. Central Africa Standard Time"),
		new ClockCity("Athens", "GTB Standard Time"),
		new ClockCity("Bucharest", "GTB Standard Time"),
		new ClockCity("Helsinki", "FLE Standard Time"),
		new ClockCity("Kyiv", "FLE Standard Time"),
		new ClockCity("Riga", "FLE Standard Time"),
		new ClockCity("Sofia", "FLE Standard Time"),
		new ClockCity("Tallinn", "FLE Standard Time"),
		new ClockCity("Vilnius", "FLE Standard Time"),
		new ClockCity("Chișinău", "E. Europe Standard Time"),
		new ClockCity("Kaliningrad", "Kaliningrad Standard Time"),
		new ClockCity("Beirut", "Middle East Standard Time"),
		new ClockCity("Jerusalem", "Israel Standard Time"),
		new ClockCity("Tel Aviv", "Israel Standard Time"),
		new ClockCity("Gaza", "West Bank Standard Time"),
		new ClockCity("Cairo", "Egypt Standard Time"),
		new ClockCity("Tripoli", "Libya Standard Time"),
		new ClockCity("Khartoum", "Sudan Standard Time"),
		new ClockCity("Juba", "South Sudan Standard Time"),
		new ClockCity("Johannesburg", "South Africa Standard Time"),
		new ClockCity("Cape Town", "South Africa Standard Time"),
		new ClockCity("Harare", "South Africa Standard Time"),
		new ClockCity("Lusaka", "South Africa Standard Time"),
		new ClockCity("Windhoek", "Namibia Standard Time"),
		new ClockCity("Istanbul", "Turkey Standard Time"),
		new ClockCity("Ankara", "Turkey Standard Time"),
		new ClockCity("Moscow", "Russian Standard Time"),
		new ClockCity("St Petersburg", "Russian Standard Time"),
		new ClockCity("Minsk", "Belarus Standard Time"),
		new ClockCity("Volgograd", "Volgograd Standard Time"),
		new ClockCity("Amman", "Jordan Standard Time"),
		new ClockCity("Damascus", "Syria Standard Time"),
		new ClockCity("Baghdad", "Arabic Standard Time"),
		new ClockCity("Riyadh", "Arab Standard Time"),
		new ClockCity("Kuwait City", "Arab Standard Time"),
		new ClockCity("Doha", "Arab Standard Time"),
		new ClockCity("Manama", "Arab Standard Time"),
		new ClockCity("Nairobi", "E. Africa Standard Time"),
		new ClockCity("Addis Ababa", "E. Africa Standard Time"),
		new ClockCity("Dar es Salaam", "E. Africa Standard Time"),
		new ClockCity("Tehran", "Iran Standard Time"),
		new ClockCity("Dubai", "Arabian Standard Time"),
		new ClockCity("Abu Dhabi", "Arabian Standard Time"),
		new ClockCity("Muscat", "Arabian Standard Time"),
		new ClockCity("Baku", "Azerbaijan Standard Time"),
		new ClockCity("Tbilisi", "Georgian Standard Time"),
		new ClockCity("Yerevan", "Caucasus Standard Time"),
		new ClockCity("Samara", "Russia Time Zone 3"),
		new ClockCity("Saratov", "Saratov Standard Time"),
		new ClockCity("Astrakhan", "Astrakhan Standard Time"),
		new ClockCity("Port Louis", "Mauritius Standard Time"),
		new ClockCity("Kabul", "Afghanistan Standard Time"),
		new ClockCity("Karachi", "Pakistan Standard Time"),
		new ClockCity("Islamabad", "Pakistan Standard Time"),
		new ClockCity("Tashkent", "West Asia Standard Time"),
		new ClockCity("Malé", "West Asia Standard Time"),
		new ClockCity("Astana", "Qyzylorda Standard Time"),
		new ClockCity("Yekaterinburg", "Ekaterinburg Standard Time"),
		new ClockCity("Mumbai", "India Standard Time"),
		new ClockCity("New Delhi", "India Standard Time"),
		new ClockCity("Kolkata", "India Standard Time"),
		new ClockCity("Chennai", "India Standard Time"),
		new ClockCity("Bengaluru", "India Standard Time"),
		new ClockCity("Colombo", "Sri Lanka Standard Time"),
		new ClockCity("Kathmandu", "Nepal Standard Time"),
		new ClockCity("Dhaka", "Bangladesh Standard Time"),
		new ClockCity("Bishkek", "Central Asia Standard Time"),
		new ClockCity("Omsk", "Omsk Standard Time"),
		new ClockCity("Yangon", "Myanmar Standard Time"),
		new ClockCity("Bangkok", "SE Asia Standard Time"),
		new ClockCity("Hanoi", "SE Asia Standard Time"),
		new ClockCity("Ho Chi Minh City", "SE Asia Standard Time"),
		new ClockCity("Jakarta", "SE Asia Standard Time"),
		new ClockCity("Novosibirsk", "N. Central Asia Standard Time"),
		new ClockCity("Krasnoyarsk", "North Asia Standard Time"),
		new ClockCity("Barnaul", "Altai Standard Time"),
		new ClockCity("Tomsk", "Tomsk Standard Time"),
		new ClockCity("Hovd", "W. Mongolia Standard Time"),
		new ClockCity("Hong Kong", "China Standard Time"),
		new ClockCity("Beijing", "China Standard Time"),
		new ClockCity("Shanghai", "China Standard Time"),
		new ClockCity("Taipei", "Taipei Standard Time"),
		new ClockCity("Singapore", "Singapore Standard Time"),
		new ClockCity("Kuala Lumpur", "Singapore Standard Time"),
		new ClockCity("Manila", "Singapore Standard Time"),
		new ClockCity("Perth", "W. Australia Standard Time"),
		new ClockCity("Irkutsk", "North Asia East Standard Time"),
		new ClockCity("Ulaanbaatar", "Ulaanbaatar Standard Time"),
		new ClockCity("Eucla", "Aus Central W. Standard Time"),
		new ClockCity("Tokyo", "Tokyo Standard Time"),
		new ClockCity("Osaka", "Tokyo Standard Time"),
		new ClockCity("Seoul", "Korea Standard Time"),
		new ClockCity("Pyongyang", "North Korea Standard Time"),
		new ClockCity("Yakutsk", "Yakutsk Standard Time"),
		new ClockCity("Chita", "Transbaikal Standard Time"),
		new ClockCity("Darwin", "AUS Central Standard Time"),
		new ClockCity("Adelaide", "Cen. Australia Standard Time"),
		new ClockCity("Brisbane", "E. Australia Standard Time"),
		new ClockCity("Sydney", "AUS Eastern Standard Time"),
		new ClockCity("Melbourne", "AUS Eastern Standard Time"),
		new ClockCity("Canberra", "AUS Eastern Standard Time"),
		new ClockCity("Hobart", "Tasmania Standard Time"),
		new ClockCity("Guam", "West Pacific Standard Time"),
		new ClockCity("Port Moresby", "West Pacific Standard Time"),
		new ClockCity("Vladivostok", "Vladivostok Standard Time"),
		new ClockCity("Lord Howe Island", "Lord Howe Standard Time"),
		new ClockCity("Bougainville", "Bougainville Standard Time"),
		new ClockCity("Magadan", "Magadan Standard Time"),
		new ClockCity("Yuzhno-Sakhalinsk", "Sakhalin Standard Time"),
		new ClockCity("Srednekolymsk", "Russia Time Zone 10"),
		new ClockCity("Norfolk Island", "Norfolk Standard Time"),
		new ClockCity("Nouméa", "Central Pacific Standard Time"),
		new ClockCity("Honiara", "Central Pacific Standard Time"),
		new ClockCity("Auckland", "New Zealand Standard Time"),
		new ClockCity("Wellington", "New Zealand Standard Time"),
		new ClockCity("Suva", "Fiji Standard Time"),
		new ClockCity("Majuro", "UTC+12"),
		new ClockCity("Petropavlovsk-Kamchatsky", "Russia Time Zone 11"),
		new ClockCity("Chatham Islands", "Chatham Islands Standard Time"),
		new ClockCity("Nuku'alofa", "Tonga Standard Time"),
		new ClockCity("Tokelau", "UTC+13"),
		new ClockCity("Apia", "Samoa Standard Time"),
		new ClockCity("Kiritimati", "Line Islands Standard Time")
	});

	public static IReadOnlyList<ClockCity> SortedCities { get; }

	public static ClockCity GetDefaultCity(TimeSpan offset)
	{
		return Cities.First((ClockCity candidate) => candidate.City == ((offset <= TimeSpan.FromHours(-3)) ? "London" : "New York"));
	}

	public static ClockCity FindCity(string? city, TimeSpan fallbackOffset)
	{
		return Cities.FirstOrDefault((ClockCity candidate) => string.Equals(candidate.City, city, StringComparison.OrdinalIgnoreCase)) ?? GetDefaultCity(fallbackOffset);
	}

	public static DateTimeOffset ConvertToCityTime(ClockCity city, DateTimeOffset instant)
	{
		TimeZoneInfo? timeZoneInfo = FindTimeZone(city);
		if (timeZoneInfo == null)
		{
			return instant;
		}
		return TimeZoneInfo.ConvertTime(instant, timeZoneInfo);
	}

	public static TimeZoneInfo? FindTimeZone(ClockCity city) => ResolveZone(city.ZoneId) ?? ResolveZone(city.Fallback);

	private static TimeZoneInfo? ResolveZone(string? zoneId)
	{
		if (zoneId is null)
			return null;
		try
		{
			return TimeZoneInfo.FindSystemTimeZoneById(zoneId);
		}
		catch (Exception error) when (error is TimeZoneNotFoundException or InvalidTimeZoneException)
		{
			return null;
		}
	}

	static TimeZoneCatalog()
	{
		List<ClockCity> list = new List<ClockCity>();
		list.AddRange(Cities.OrderBy((ClockCity city) => city.City, StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)));
		SortedCities = list.AsReadOnly();
	}
}
