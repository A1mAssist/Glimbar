using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;
using Glimbar.Services;
using Glimbar.Windowing;
using Windows.Devices.Geolocation;
using Windows.Services.Maps;

namespace Glimbar.Rendering;

internal sealed class WeatherService : IDisposable
{
	private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(20);
	private static readonly TimeSpan AirQualityRefreshInterval = TimeSpan.FromMinutes(45);
	private static readonly TimeSpan ReverseGeocodeBudget = TimeSpan.FromSeconds(4);
	private static readonly TimeSpan ReverseGeocodeAttemptTimeout = TimeSpan.FromMilliseconds(1400);
	private static readonly TimeSpan WindowsReverseGeocodeTimeout = TimeSpan.FromMilliseconds(700);
	private static readonly HttpClient LocationClient = CreateLocationClient();
	private static readonly ConcurrentDictionary<string, (string Name, string Region, string Country)> ReverseGeocodeCache = new(StringComparer.Ordinal);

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
	private bool _automatic;
	private long _configurationVersion;
	private readonly SemaphoreSlim _autoLocateLock = new SemaphoreSlim(1, 1);
	private long _lastAirQualityTick;
	private string _lastAirQualityCoordinates = "";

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
		_client.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
		_timer = new Timer(state => _ = RefreshAsync(), null, Timeout.Infinite, Timeout.Infinite);
	}

	public void Configure(string place, double? latitude, double? longitude, bool fahrenheit, bool guessed = false)
	{
		place = place.Trim();
		if (!_automatic && place == _place && latitude == _latitude && longitude == _longitude && fahrenheit == _fahrenheit && guessed == _guessed)
		{
			return;
		}
		_automatic = false;
		_configurationVersion++;
		// Refining the display name for the same coordinates keeps the current reading.
		if (place.Length > 0 && place != _place && latitude == _latitude && longitude == _longitude
			&& latitude.HasValue && longitude.HasValue && fahrenheit == _fahrenheit && _location is { } existing)
		{
			_place = place;
			_guessed = guessed;
			_location = (existing.Lat, existing.Lon, GetPlaceName(place));
			if (_snapshot.HasData)
			{
				_snapshot = _snapshot with { Place = GetPlaceName(place) };
			}
			else
			{
				_timer.Change(TimeSpan.Zero, RefreshInterval);
			}
			WeatherChanged?.Invoke();
			return;
		}
		bool locationChanged = place != _place || latitude != _latitude || longitude != _longitude;
		(int? UsAqi, double? Pm25, int? ChinaAqi) previousAir = locationChanged
			? (UsAqi: null, Pm25: null, ChinaAqi: null)
			: (_snapshot.UsAqi, _snapshot.Pm25, _snapshot.ChinaAqi);
		_guessed = guessed;
		// A unit change keeps the geocoded location. A different location invalidates it.
		if (locationChanged)
		{
			_location = latitude is double resolvedLatitude && longitude is double resolvedLongitude
				? (resolvedLatitude, resolvedLongitude, GetPlaceName(place)) : null;
			_lastAirQualityCoordinates = "";
			_lastAirQualityTick = 0L;
		}
		_place = place;
		_latitude = latitude;
		_longitude = longitude;
		_fahrenheit = fahrenheit;
		_snapshot = place.Length == 0 ? WeatherSnapshot.Empty
			: new WeatherSnapshot("", 0d, 0d, 0d, WeatherIcon.Cloud, _fahrenheit, default, guessed, "loading",
				usAqi: previousAir.UsAqi, pm25: previousAir.Pm25, chinaAqi: previousAir.ChinaAqi);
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

	public void ConfigureAutomatic(bool fahrenheit)
	{
		if (_automatic)
		{
			if (_fahrenheit == fahrenheit)
			{
				return;
			}
			_fahrenheit = fahrenheit;
			_configurationVersion++;
			_lastError = "";
			if (_location is not null)
			{
				_snapshot = new WeatherSnapshot("", 0d, 0d, 0d, WeatherIcon.Cloud, _fahrenheit, default, false, "loading");
				_timer.Change(TimeSpan.Zero, RefreshInterval);
			}
			else if (_snapshot.HasData)
			{
				_snapshot = _snapshot with { Fahrenheit = _fahrenheit };
			}
			else
			{
				_snapshot = WeatherSnapshot.Empty with { Fahrenheit = _fahrenheit, Note = "loading" };
				_timer.Change(TimeSpan.Zero, RefreshInterval);
			}
			WeatherChanged?.Invoke();
			return;
		}
		_automatic = true;
		_configurationVersion++;
		_place = "";
		_latitude = null;
		_longitude = null;
		_fahrenheit = fahrenheit;
		_location = null;
		_guessed = false;
		_lastError = "";
		_lastAirQualityCoordinates = "";
		_lastAirQualityTick = 0L;
		_snapshot = WeatherSnapshot.Empty with { Fahrenheit = fahrenheit, Note = "loading" };
		_timer.Change(TimeSpan.Zero, RefreshInterval);
		WeatherChanged?.Invoke();
	}

	internal async Task RefreshAsync()
	{
		long version = _configurationVersion;
		bool automatic = _automatic;
		string place = _place;
		if (!automatic && place.Length == 0)
		{
			return;
		}
		try
		{
			if (automatic && _location is null)
			{
				await _autoLocateLock.WaitAsync();
				try
				{
					if (version != _configurationVersion || !_automatic)
					{
						return;
					}
					if (_location is null)
					{
						var (located, why) = await LocateForWeatherAsync();
						if (version != _configurationVersion || !_automatic)
						{
							return;
						}
						if (located is null)
						{
							_lastError = why;
							AppLogger.Log("Weather: automatic location unavailable" + (why.Length > 0 ? ": " + why : ""));
							if (!_snapshot.HasData)
							{
								_snapshot = WeatherSnapshot.Empty with { Fahrenheit = _fahrenheit, Note = "nolocation" };
							}
							WeatherChanged?.Invoke();
							return;
						}
						_location = (located.Latitude, located.Longitude, located.Name);
						_place = located.Label;
						_latitude = located.Latitude;
						_longitude = located.Longitude;
						AppLogger.Log("Weather: automatic location resolved");
					}
				}
				finally
				{
					_autoLocateLock.Release();
				}
			}
			else if (!automatic && _location is null)
			{
				var resolved = await ResolveLocationAsync(place);
				if (version != _configurationVersion)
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
			if (version != _configurationVersion)
			{
				return;
			}
			JsonElement current = forecast.RootElement.GetProperty("current");
			JsonElement daily = forecast.RootElement.GetProperty("daily");
			int code = current.GetProperty("weather_code").GetInt32();
			bool isDay = current.GetProperty("is_day").GetInt32() == 1;
			var previousAir = (_snapshot.UsAqi, _snapshot.Pm25, _snapshot.ChinaAqi);
			_snapshot = new WeatherSnapshot(
				location.Name,
				current.GetProperty("temperature_2m").GetDouble(),
				daily.GetProperty("temperature_2m_max")[0].GetDouble(),
				daily.GetProperty("temperature_2m_min")[0].GetDouble(),
				GetIconForCode(code, isDay), _fahrenheit, DateTimeOffset.Now, _guessed,
				code: code, isDay: isDay,
				sunrise: ReadDailyTime(daily, "sunrise"), sunset: ReadDailyTime(daily, "sunset"),
				utcOffset: forecast.RootElement.TryGetProperty("utc_offset_seconds", out var offset) && offset.TryGetInt32(out int seconds)
					? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero,
				usAqi: previousAir.UsAqi, pm25: previousAir.Pm25, chinaAqi: previousAir.ChinaAqi);
			if (_includeAirQuality)
			{
				long nowTick = Environment.TickCount64;
				bool sameLocation = string.Equals(_lastAirQualityCoordinates, coordinates, StringComparison.Ordinal);
				bool airDue = !sameLocation || _lastAirQualityTick == 0L
					|| nowTick - _lastAirQualityTick >= (long)AirQualityRefreshInterval.TotalMilliseconds;
				if (airDue)
				{
					var air = await FetchAirQualityAsync(_snapshot, coordinates, previousAir);
					if (version != _configurationVersion)
					{
						return;
					}
					_snapshot = air.Weather;
					if (air.Success)
					{
						_lastAirQualityCoordinates = coordinates;
						_lastAirQualityTick = nowTick;
					}
				}
			}
			_lastError = "";
		}
		catch (Exception exception)
		{
			if (version != _configurationVersion)
			{
				return;
			}
			_lastError = exception.Message;
			AppLogger.Log("Weather refresh failed: " + exception.Message);
			if (!_snapshot.HasData)
			{
				_snapshot = WeatherSnapshot.Empty with { Note = "offline" };
			}
		}
		WeatherChanged?.Invoke();
	}

	private async Task<(WeatherSnapshot Weather, bool Success)> FetchAirQualityAsync(WeatherSnapshot weather, string coordinates, (int? UsAqi, double? Pm25, int? ChinaAqi) previousAir)
	{
		try
		{
			string requestUri = $"https://air-quality-api.open-meteo.com/v1/air-quality?{coordinates}&current=us_aqi,pm2_5,pm10,ozone,nitrogen_dioxide,sulphur_dioxide,carbon_monoxide&timezone=auto";
			using JsonDocument air = JsonDocument.Parse(await _client.GetStringAsync(requestUri));
			JsonElement current = air.RootElement.GetProperty("current");
			double? pm25 = ReadNumber(current, "pm2_5");
			double? pm10 = ReadNumber(current, "pm10");
			double? ozone = ReadNumber(current, "ozone");
			double? nitrogenDioxide = ReadNumber(current, "nitrogen_dioxide");
			double? sulphurDioxide = ReadNumber(current, "sulphur_dioxide");
			double? carbonMonoxide = ReadNumber(current, "carbon_monoxide");
			int? usAqi = ReadNumber(current, "us_aqi") is double us ? (int)Math.Round(us, MidpointRounding.AwayFromZero) : null;
			int? chinaAqi = ChinaAirQuality.CalculateAqi(pm25, pm10, ozone, nitrogenDioxide, sulphurDioxide,
				carbonMonoxide is double coMicrograms ? coMicrograms / 1000d : null);
			return (weather with
			{
				UsAqi = usAqi,
				Pm25 = pm25,
				ChinaAqi = chinaAqi
			}, true);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Air quality refresh failed: " + exception.Message);
			return (weather with { UsAqi = previousAir.UsAqi, Pm25 = previousAir.Pm25, ChinaAqi = previousAir.ChinaAqi }, false);
		}
	}

	private static double? ReadNumber(JsonElement element, string propertyName)
	{
		return element.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.Number
			? value.GetDouble() : null;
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
		client.DefaultRequestHeaders.UserAgent.ParseAdd(PlatformHttpHeaders.UserAgent);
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

	public static async Task<(WeatherPlace? Place, string Why)> LocateAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed)
			{
				return (Place: null, Why: GlimbarLocalization.Translate("Location is off for apps in Windows settings."));
			}
			cancellationToken.ThrowIfCancellationRequested();
			Geoposition geoposition = await new Geolocator
			{
				DesiredAccuracy = PositionAccuracy.Default
			}.GetGeopositionAsync(TimeSpan.FromMinutes(30L), TimeSpan.FromSeconds(10L)).AsTask().WaitAsync(cancellationToken);
			double latitude = Math.Round(geoposition.Coordinate.Point.Position.Latitude, 3);
			double longitude = Math.Round(geoposition.Coordinate.Point.Position.Longitude, 3);
			return (Place: new WeatherPlace(GlimbarLocalization.Translate("Current location"), "", "", latitude, longitude), Why: "");
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Locate failed: " + exception.Message);
			return (Place: null, Why: GlimbarLocalization.Translate("Windows could not find this PC's location."));
		}
	}

	private static async Task<(WeatherPlace? Place, string Why)> LocateForWeatherAsync()
	{
		try
		{
			return await await UiDispatcher.Dispatcher.InvokeAsync(async () =>
			{
				var (located, why) = await LocateAsync();
				if (located is null)
				{
					return (Place: located, Why: why);
				}
				WeatherPlace? named = await ResolvePlaceNameAsync(located);
				return (Place: named ?? located, Why: "");
			});
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			AppLogger.Log("Automatic weather location failed: " + exception.Message);
			return (Place: null, Why: GlimbarLocalization.Translate("Windows could not find this PC's location."));
		}
	}

	public static Task<WeatherPlace?> ResolvePlaceNameAsync(WeatherPlace place, CancellationToken cancellationToken = default)
	{
		return ResolvePlaceNameAsync(LocationClient, place, cancellationToken);
	}

	internal static async Task<WeatherPlace?> ResolvePlaceNameAsync(HttpClient client, WeatherPlace place, CancellationToken cancellationToken)
	{
		string language = ReverseGeocodeLanguage();
		string cacheKey = ReverseGeocodeCacheKey(place.Latitude, place.Longitude, language);
		if (ReverseGeocodeCache.TryGetValue(cacheKey, out var cached))
		{
			return new WeatherPlace(cached.Name, cached.Region, cached.Country, place.Latitude, place.Longitude);
		}
		using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		budget.CancelAfter(ReverseGeocodeBudget);
		try
		{
			var windows = await TryWindowsReverseGeocodeAsync(place.Latitude, place.Longitude, budget.Token);
			if (windows is { } resolvedWindows && resolvedWindows.Name.Length > 0)
			{
				return CachePlace(cacheKey, place, resolvedWindows);
			}
			budget.Token.ThrowIfCancellationRequested();
			var cloud = await TryBigDataCloudReverseGeocodeAsync(client, place.Latitude, place.Longitude, language, budget.Token);
			if (cloud is { } resolvedCloud && resolvedCloud.Name.Length > 0)
			{
				return CachePlace(cacheKey, place, resolvedCloud);
			}
			budget.Token.ThrowIfCancellationRequested();
			var osm = await TryNominatimReverseGeocodeAsync(client, place.Latitude, place.Longitude, language, budget.Token);
			if (osm is { } resolvedOsm && resolvedOsm.Name.Length > 0)
			{
				return CachePlace(cacheKey, place, resolvedOsm);
			}
			return null;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (OperationCanceledException)
		{
			return null;
		}
	}

	private static WeatherPlace CachePlace(string cacheKey, WeatherPlace located, (string Name, string Region, string Country) resolved)
	{
		var clean = (Name: resolved.Name.Trim(), Region: resolved.Region.Trim(), Country: resolved.Country.Trim());
		ReverseGeocodeCache[cacheKey] = clean;
		return new WeatherPlace(clean.Name, clean.Region, clean.Country, located.Latitude, located.Longitude);
	}

	private static string ReverseGeocodeLanguage()
	{
		return GlimbarLocalization.CurrentLanguage.Code == "zh-Hans" ? "zh" : "en";
	}

	private static string ReverseGeocodeCacheKey(double latitude, double longitude, string language)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(latitude, 2):0.00},{Math.Round(longitude, 2):0.00},{language}");
	}

	private static async Task<(string Name, string Region, string Country)?> TryWindowsReverseGeocodeAsync(double latitude, double longitude, CancellationToken token)
	{
		try
		{
			using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
			attempt.CancelAfter(WindowsReverseGeocodeTimeout);
			Geopoint point = new Geopoint(new BasicGeoposition { Latitude = latitude, Longitude = longitude });
			MapLocationFinderResult result = await MapLocationFinder.FindLocationsAtAsync(point).AsTask().WaitAsync(attempt.Token);
			if (result.Status == MapLocationFinderStatus.Success && result.Locations.Count > 0 && result.Locations[0].Address is { } address)
			{
				string name = FirstNonEmpty(address.Town, address.District, address.Neighborhood, address.Region);
				if (name.Length > 0)
				{
					return (name, address.Region ?? "", address.Country ?? "");
				}
			}
		}
		catch (OperationCanceledException) when (!token.IsCancellationRequested)
		{
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
		{
			AppLogger.Log("Windows reverse geocode failed: " + exception.Message);
		}
		return null;
	}

	private static async Task<(string Name, string Region, string Country)?> TryBigDataCloudReverseGeocodeAsync(HttpClient client, double latitude, double longitude, string language, CancellationToken token)
	{
		try
		{
			using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
			attempt.CancelAfter(ReverseGeocodeAttemptTimeout);
			string requestUri = string.Create(CultureInfo.InvariantCulture,
				$"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={latitude:0.####}&longitude={longitude:0.####}&localityLanguage={Uri.EscapeDataString(language)}");
			using JsonDocument response = JsonDocument.Parse(await client.GetStringAsync(requestUri, attempt.Token));
			JsonElement root = response.RootElement;
			string region = ReadString(root, "principalSubdivision");
			string name = FirstNonEmpty(ReadString(root, "city"), ReadString(root, "locality"), region);
			if (name.Length > 0)
			{
				return (name, region, ReadString(root, "countryName"));
			}
		}
		catch (OperationCanceledException) when (!token.IsCancellationRequested)
		{
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
		{
			AppLogger.Log("BigDataCloud reverse geocode failed: " + exception.Message);
		}
		return null;
	}

	private static async Task<(string Name, string Region, string Country)?> TryNominatimReverseGeocodeAsync(HttpClient client, double latitude, double longitude, string language, CancellationToken token)
	{
		try
		{
			using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(token);
			attempt.CancelAfter(ReverseGeocodeAttemptTimeout);
			string requestUri = string.Create(CultureInfo.InvariantCulture,
				$"https://nominatim.openstreetmap.org/reverse?lat={latitude:0.####}&lon={longitude:0.####}&zoom=10&format=json&accept-language={Uri.EscapeDataString(language)}");
			using JsonDocument response = JsonDocument.Parse(await client.GetStringAsync(requestUri, attempt.Token));
			if (response.RootElement.TryGetProperty("address", out JsonElement address))
			{
				string[] localityKeys = ["city", "town", "village", "municipality", "county"];
				string name = localityKeys.Select(key => ReadString(address, key)).FirstOrDefault(value => value.Length > 0) ?? "";
				if (name.Length > 0)
				{
					return (name, ReadString(address, "state"), ReadString(address, "country"));
				}
			}
		}
		catch (OperationCanceledException) when (!token.IsCancellationRequested)
		{
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !token.IsCancellationRequested)
		{
			AppLogger.Log("Nominatim reverse geocode failed: " + exception.Message);
		}
		return null;
	}

	private static string FirstNonEmpty(params string?[] candidates)
	{
		foreach (string? candidate in candidates)
		{
			string trimmed = candidate?.Trim() ?? "";
			if (trimmed.Length > 0)
			{
				return trimmed;
			}
		}
		return "";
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
