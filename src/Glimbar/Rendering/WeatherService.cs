using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Services;
using Glimbar.Windowing;
using Windows.Devices.Geolocation;

namespace Glimbar.Rendering;

internal sealed class WeatherService : IDisposable
{
	private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(20);
	private static readonly HttpClient LocationClient = CreateLocationClient();

	private readonly HttpClient _client;
	private readonly Timer _timer;
	private string _place = "";
	private double? _latitude;
	private double? _longitude;
	private bool _fahrenheit;
	private (double Lat, double Lon, string Name)? _location;
	private volatile WeatherSnapshot _snapshot = WeatherSnapshot.Empty;
	private volatile string _lastError = "";
	private volatile bool _includeAirQuality;
	private volatile bool _guessed;

	public event Action? WeatherChanged;
	public WeatherSnapshot WeatherSnapshot => _snapshot;

	public string GetLastError()
	{
		return _lastError;
	}

	public bool IsAirQualityEnabled()
	{
		return _includeAirQuality;
	}

	public void SetAirQualityEnabled(bool enabled)
	{
		if (_includeAirQuality != enabled)
		{
			_includeAirQuality = enabled;
			if (enabled && _place.Length > 0)
			{
				_timer.Change(TimeSpan.Zero, RefreshInterval);
			}
		}
	}

	public WeatherService() : this(new HttpClientHandler()) { }

	internal WeatherService(HttpMessageHandler handler)
	{
		_client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
		_client.DefaultRequestHeaders.UserAgent.ParseAdd(AppHttpHeaders.UserAgent);
		_timer = new Timer(state => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
	}

	public void Configure(string place, double? latitude, double? longitude, bool fahrenheit, bool guessed = false)
	{
		place = place.Trim();
		_guessed = guessed;
		if (place == _place && latitude == _latitude && longitude == _longitude && fahrenheit == _fahrenheit)
		{
			return;
		}
		// A unit change keeps the geocoded location. A different location invalidates it.
		if (place != _place || latitude != _latitude || longitude != _longitude)
		{
			_location = latitude is double resolvedLatitude && longitude is double resolvedLongitude
				? (resolvedLatitude, resolvedLongitude, GetPlaceName(place)) : null;
		}
		_place = place;
		_latitude = latitude;
		_longitude = longitude;
		_fahrenheit = fahrenheit;
		_snapshot = place.Length == 0 ? WeatherSnapshot.Empty : WeatherSnapshot.Empty with { Note = "loading" };
		_lastError = "";
		if (place.Length == 0)
		{
			_timer.Change(Timeout.Infinite, Timeout.Infinite);
			WeatherChanged?.Invoke();
		}
		else
		{
			_timer.Change(TimeSpan.Zero, RefreshInterval);
		}
	}

	internal async Task RefreshAsync()
	{
		string place = _place;
		if (place.Length == 0)
		{
			return;
		}
		try
		{
			if (_location is null)
			{
				var resolved = await ResolveLocationAsync(place);
				if (place != _place)
				{
					return;
				}
				_location ??= resolved;
			}
			if (_location is not { } location)
			{
				_lastError = "Place not found";
				if (!_snapshot.HasData)
				{
					_snapshot = WeatherSnapshot.Empty with { Note = "notfound" };
				}
				WeatherChanged?.Invoke();
				return;
			}

			string unit = _fahrenheit ? "fahrenheit" : "celsius";
			string coordinates = string.Create(CultureInfo.InvariantCulture,
				$"latitude={location.Lat:0.####}&longitude={location.Lon:0.####}");
			string requestUri = $"https://api.open-meteo.com/v1/forecast?{coordinates}"
				+ "&current=temperature_2m,weather_code,is_day"
				+ "&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset"
				+ $"&forecast_days=1&timezone=auto&temperature_unit={unit}";
			using JsonDocument forecast = JsonDocument.Parse(await _client.GetStringAsync(requestUri));
			JsonElement current = forecast.RootElement.GetProperty("current");
			JsonElement daily = forecast.RootElement.GetProperty("daily");
			int code = current.GetProperty("weather_code").GetInt32();
			bool isDay = current.GetProperty("is_day").GetInt32() == 1;
			var previousAir = (_snapshot.UsAqi, _snapshot.Pm25);
			_snapshot = new WeatherSnapshot(
				location.Name,
				current.GetProperty("temperature_2m").GetDouble(),
				daily.GetProperty("temperature_2m_max")[0].GetDouble(),
				daily.GetProperty("temperature_2m_min")[0].GetDouble(),
				GetIconForCode(code, isDay), _fahrenheit, DateTimeOffset.Now, _guessed,
				code: code, isDay: isDay,
				sunrise: ReadDailyTime(daily, "sunrise"), sunset: ReadDailyTime(daily, "sunset"),
				utcOffset: forecast.RootElement.TryGetProperty("utc_offset_seconds", out var offset) && offset.TryGetInt32(out int seconds)
					? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero);
			if (_includeAirQuality)
			{
				_snapshot = await FetchAirQualityAsync(_snapshot, coordinates, previousAir);
			}
			_lastError = "";
		}
		catch (Exception exception)
		{
			_lastError = exception.Message;
			AppLogger.Log("Weather refresh failed: " + exception.Message);
			if (!_snapshot.HasData)
			{
				_snapshot = WeatherSnapshot.Empty with { Note = "offline" };
			}
		}
		WeatherChanged?.Invoke();
	}

	private async Task<WeatherSnapshot> FetchAirQualityAsync(WeatherSnapshot weather, string coordinates, (int? UsAqi, double? Pm25) previousAir)
	{
		try
		{
			string requestUri = $"https://air-quality-api.open-meteo.com/v1/air-quality?{coordinates}&current=us_aqi,pm2_5&timezone=auto";
			using JsonDocument air = JsonDocument.Parse(await _client.GetStringAsync(requestUri));
			JsonElement current = air.RootElement.GetProperty("current");
			return weather with
			{
				UsAqi = current.TryGetProperty("us_aqi", out var aqi) && aqi.ValueKind == JsonValueKind.Number
					? (int)Math.Round(aqi.GetDouble()) : null,
				Pm25 = current.TryGetProperty("pm2_5", out var pm25) && pm25.ValueKind == JsonValueKind.Number
					? pm25.GetDouble() : null
			};
		}
		catch (Exception exception)
		{
			AppLogger.Log("Air quality refresh failed: " + exception.Message);
			return weather with { UsAqi = previousAir.UsAqi, Pm25 = previousAir.Pm25 };
		}
	}

	private static DateTime? ReadDailyTime(JsonElement daily, string propertyName)
	{
		if (!daily.TryGetProperty(propertyName, out var times) || times.ValueKind != JsonValueKind.Array
			|| times.GetArrayLength() == 0 || times[0].ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return DateTime.TryParse(times[0].GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
			? time : null;
	}

	private static string GetPlaceName(string place) => place.Split(',')[0].Trim();

	private async Task<(double Lat, double Lon, string Name)?> ResolveLocationAsync(string place)
	{
		string[] parts = place.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length == 0)
		{
			return null;
		}
		var results = await SearchPlacesAsync(_client, parts[0], 10);
		if (results.Count == 0)
		{
			return null;
		}
		string[] qualifiers = parts[1..];
		WeatherPlace match = results.FirstOrDefault(candidate => qualifiers.All(qualifier =>
			candidate.Region.Contains(qualifier, StringComparison.OrdinalIgnoreCase)
			|| candidate.Country.Contains(qualifier, StringComparison.OrdinalIgnoreCase))) ?? results[0];
		return (match.Latitude, match.Longitude, match.Name);
	}

	private static HttpClient CreateLocationClient()
	{
		var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
		client.DefaultRequestHeaders.UserAgent.ParseAdd(AppHttpHeaders.UserAgent);
		return client;
	}

	public static async Task<IReadOnlyList<WeatherPlace>> SearchLocationsAsync(string query, CancellationToken cancellationToken = default)
	{
		query = GetPlaceName(query);
		if (query.Length < 2)
		{
			return Array.Empty<WeatherPlace>();
		}
		try
		{
			return await SearchPlacesAsync(LocationClient, query, 8, cancellationToken);
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			AppLogger.Log("Place search failed: " + exception.Message);
			return Array.Empty<WeatherPlace>();
		}
	}

	private static string ReadString(JsonElement element, string propertyName)
	{
		return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString() ?? "" : "";
	}

	private static async Task<IReadOnlyList<WeatherPlace>> SearchPlacesAsync(HttpClient client, string name, int count, CancellationToken cancellationToken = default)
	{
		string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
		string requestUri = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(name)}&count={count}&language={language}&format=json";
		using JsonDocument response = JsonDocument.Parse(await client.GetStringAsync(requestUri, cancellationToken));
		if (!response.RootElement.TryGetProperty("results", out var results))
		{
			return Array.Empty<WeatherPlace>();
		}
		var places = new List<WeatherPlace>();
		foreach (JsonElement item in results.EnumerateArray())
		{
			places.Add(new WeatherPlace(ReadString(item, "name"), ReadString(item, "admin1"), ReadString(item, "country"),
				item.GetProperty("latitude").GetDouble(), item.GetProperty("longitude").GetDouble()));
		}
		return places;
	}

	public static async Task<(WeatherPlace? Place, string Why)> LocateAsync()
	{
		try
		{
			if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed)
			{
				return (Place: null, Why: GlimbarLocalization.Translate("Location is off for apps in Windows settings."));
			}
			Geoposition geoposition = await new Geolocator
			{
				DesiredAccuracy = PositionAccuracy.Default
			}.GetGeopositionAsync(TimeSpan.FromMinutes(30L), TimeSpan.FromSeconds(10L));
			double latitude = geoposition.Coordinate.Point.Position.Latitude;
			double longitude = geoposition.Coordinate.Point.Position.Longitude;
			var (name, region, country) = await ReverseGeocodeAsync(LocationClient, latitude, longitude);
			string label = name.Length > 0 ? name : GlimbarLocalization.Translate("Your location");
			return (Place: new WeatherPlace(label, region, country, Math.Round(latitude, 3), Math.Round(longitude, 3)), Why: "");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Locate failed: " + exception.Message);
			return (Place: null, Why: GlimbarLocalization.Translate("Windows could not find this PC's location."));
		}
	}

	internal static async Task<(string Name, string Region, string Country)> ReverseGeocodeAsync(HttpClient client, double latitude, double longitude)
	{
		try
		{
			string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
			string requestUri = string.Create(CultureInfo.InvariantCulture,
				$"https://nominatim.openstreetmap.org/reverse?lat={latitude:0.###}&lon={longitude:0.###}&zoom=10&format=json&accept-language={language}");
			using JsonDocument response = JsonDocument.Parse(await client.GetStringAsync(requestUri));
			if (!response.RootElement.TryGetProperty("address", out var address))
			{
				return (Name: "", Region: "", Country: "");
			}
			string[] localityKeys = ["city", "town", "village", "municipality", "county"];
			string name = localityKeys.Select(key => ReadString(address, key)).FirstOrDefault(value => value.Length > 0) ?? "";
			return (name, ReadString(address, "state"), ReadString(address, "country"));
		}
		catch (Exception exception)
		{
			AppLogger.Log("Reverse geocode failed: " + exception.Message);
			return (Name: "", Region: "", Country: "");
		}
	}

	public static WeatherIcon GetIconForCode(int code, bool isDay)
	{
		if (code <= 77)
		{
			if (code <= 67)
			{
				if (code >= 51)
				{
					return WeatherIcon.Rain;
				}
				switch (code)
				{
					case 0:
						return (!isDay) ? WeatherIcon.Moon : WeatherIcon.Sun;
					case 1:
					case 2:
						return isDay ? WeatherIcon.PartlyCloudy : WeatherIcon.PartlyCloudyNight;
					case 3:
						return WeatherIcon.Cloud;
					case 45:
					case 48:
						return WeatherIcon.Fog;
				}
			}
			else if (code >= 71)
			{
				return WeatherIcon.Snow;
			}
		}
		else if (code <= 82)
		{
			if (code >= 80)
			{
				return WeatherIcon.Rain;
			}
		}
		else
		{
			if (code >= 95)
			{
				return WeatherIcon.Storm;
			}
			if ((uint)(code - 85) <= 1u)
			{
				return WeatherIcon.Snow;
			}
		}
		return WeatherIcon.Cloud;
	}

	public void Dispose()
	{
		_timer.Dispose();
		_client.Dispose();
	}
}
