using System.Globalization;
using System.Net;
using System.Net.Http;
using Glimbar.Rendering;
using Glimbar.Services;

namespace Glimbar.Tests;

[Collection(nameof(ServiceLogCollection))]
public sealed class WeatherServiceTests
{
	private const string Forecast = """
		{"current":{"temperature_2m":63.5,"weather_code":2,"is_day":0},
		 "daily":{"temperature_2m_max":[72],"temperature_2m_min":[57],
		          "sunrise":["2026-12-14T07:03"],"sunset":["2026-12-14T17:01"]},
		 "utc_offset_seconds":-28800}
		""";
	private const string UpdatedForecast = """
		{"current":{"temperature_2m":68,"weather_code":0,"is_day":1},
		 "daily":{"temperature_2m_max":[74],"temperature_2m_min":[60],"sunrise":[],"sunset":[null]}}
		""";
	private const string Air = """{"current":{"us_aqi":40.5,"pm2_5":8.75}}""";

	[Fact]
	public async Task ForecastAndAirUseTheSameInvariantCoordinatesAndParseLocalTimes()
	{
		CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
		var handler = new WeatherHandler(Forecast, Air);
		using var service = new WeatherService(handler);
		service.SetAirQualityEnabled(true);
		await ConfigureAsync(service, " Oakland, CA ", 37.80436, -122.27118, fahrenheit: true, guessed: true);

		Assert.Equal([
			"https://api.open-meteo.com/v1/forecast?latitude=37.8044&longitude=-122.2712&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min,sunrise,sunset&forecast_days=1&timezone=auto&temperature_unit=fahrenheit",
			"https://air-quality-api.open-meteo.com/v1/air-quality?latitude=37.8044&longitude=-122.2712&current=us_aqi,pm2_5&timezone=auto"
		], handler.Requests);
		WeatherSnapshot weather = service.WeatherSnapshot;
		Assert.Equal("Oakland", weather.Place);
		Assert.Equal(63.5, weather.Temperature);
		Assert.Equal(72, weather.High);
		Assert.Equal(57, weather.Low);
		Assert.True(weather.Fahrenheit);
		Assert.True(weather.Guessed);
		Assert.Equal(WeatherIcon.PartlyCloudyNight, weather.Icon);
		Assert.Equal(new DateTime(2026, 12, 14, 7, 3, 0), weather.Sunrise);
		Assert.Equal(new DateTime(2026, 12, 14, 17, 1, 0), weather.Sunset);
		Assert.Equal(TimeSpan.FromHours(-8), weather.UtcOffset);
		Assert.Equal(40, weather.UsAqi);
		Assert.Equal(8.75, weather.Pm25);
		Assert.Empty(service.GetLastError());
	}

	[Fact]
	public async Task FailedAirRequestKeepsPreviousReadingsButValidMissingValuesClearThem()
	{
		using var log = new ServiceLogCapture();
		var handler = new WeatherHandler(Forecast, Air, UpdatedForecast, null, UpdatedForecast, """{"current":{"us_aqi":null}}""");
		using var service = new WeatherService(handler);
		service.SetAirQualityEnabled(true);
		await ConfigureAsync(service, "Oakland", 37.8, -122.27);
		WeatherSnapshot first = service.WeatherSnapshot;

		await service.RefreshAsync();
		WeatherSnapshot next = service.WeatherSnapshot;
		Assert.Equal(63.5, first.Temperature);
		Assert.Equal(68, next.Temperature);
		Assert.Equal(WeatherIcon.Sun, next.Icon);
		Assert.Null(next.Sunrise);
		Assert.Null(next.Sunset);
		Assert.Equal(TimeSpan.Zero, next.UtcOffset);
		Assert.Equal(40, next.UsAqi);
		Assert.Equal(8.75, next.Pm25);
		Assert.Empty(service.GetLastError());
		Assert.StartsWith("Air quality refresh failed", Assert.Single(log.Messages));

		await service.RefreshAsync();
		Assert.Null(service.WeatherSnapshot.UsAqi);
		Assert.Null(service.WeatherSnapshot.Pm25);
		Assert.Empty(service.GetLastError());
	}

	[Fact]
	public async Task ForecastFailureShowsOfflineOnlyUntilAValidSnapshotExists()
	{
		using var log = new ServiceLogCapture();
		var handler = new WeatherHandler(null, Forecast, "{}");
		using var service = new WeatherService(handler);
		int notifications = 0;
		service.WeatherChanged += () => notifications++;
		await ConfigureAsync(service, "Oakland", 37.8, -122.27);
		Assert.Equal("offline", service.WeatherSnapshot.Note);
		Assert.False(service.WeatherSnapshot.HasData);
		Assert.NotEmpty(service.GetLastError());
		await service.RefreshAsync();
		WeatherSnapshot valid = service.WeatherSnapshot;
		Assert.True(valid.HasData);
		Assert.Empty(service.GetLastError());
		await service.RefreshAsync();
		Assert.Same(valid, service.WeatherSnapshot);
		Assert.NotEmpty(service.GetLastError());
		Assert.Equal(3, notifications);
		Assert.Equal(2, log.Messages.Count);

		service.Configure("", null, null, false);
		await service.RefreshAsync();
		Assert.Same(WeatherSnapshot.Empty, service.WeatherSnapshot);
		Assert.Empty(service.GetLastError());
		Assert.Equal(4, notifications);
		Assert.Equal(3, handler.Requests.Count);
	}

	[Fact]
	public async Task GeocodingMatchesRegionAndCountryAndUnitChangesReuseCoordinates()
	{
		CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
		const string places = """
			{"results":[{"name":"Other","latitude":0,"longitude":1},
			            {"name":"San Jose","admin1":"California","country":"United States","latitude":37.34,"longitude":-121.89}]}
			""";
		var handler = new WeatherHandler(places, Forecast, UpdatedForecast);
		using var service = new WeatherService(handler);
		const string place = "San Jose, california, United States";
		await ConfigureAsync(service, place);
		Assert.Equal("San Jose", service.WeatherSnapshot.Place);
		await ConfigureAsync(service, place, fahrenheit: true);
		Assert.Collection(handler.Requests,
			request => Assert.Equal("https://geocoding-api.open-meteo.com/v1/search?name=San%20Jose&count=10&language=fr&format=json", request),
			request =>
			{
				Assert.Contains("latitude=37.34&longitude=-121.89&", request);
				Assert.EndsWith("temperature_unit=celsius", request);
			},
			request => Assert.EndsWith("temperature_unit=fahrenheit", request));
	}

	[Fact]
	public async Task UnknownLocationStopsBeforeForecastAndNotifiesOnce()
	{
		var handler = new WeatherHandler("""{"results":[]}""");
		using var service = new WeatherService(handler);
		int notifications = 0;
		service.WeatherChanged += () => notifications++;
		await ConfigureAsync(service, "Unknown");
		Assert.Equal("notfound", service.WeatherSnapshot.Note);
		Assert.Equal("Place not found", service.GetLastError());
		Assert.Single(handler.Requests);
		Assert.Equal(1, notifications);
	}

	[Fact]
	public async Task ReverseGeocodingUsesThreeDecimalsAndFallsBackToUnnamedCoordinates()
	{
		using var log = new ServiceLogCapture();
		CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
		CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
		var handler = new WeatherHandler("""{"address":{"city":"","town":"Albany","county":"Alameda","state":"CA","country":"US"}}""", "{}", null);
		using var client = new HttpClient(handler);
		var address = await WeatherService.ReverseGeocodeAsync(client, 37.88679, -122.29774);
		Assert.Equal(("Albany", "CA", "US"), address);
		Assert.Equal("https://nominatim.openstreetmap.org/reverse?lat=37.887&lon=-122.298&zoom=10&format=json&accept-language=fr",
			Assert.Single(handler.Requests));
		Assert.Equal(("", "", ""), await WeatherService.ReverseGeocodeAsync(client, 1, 2));
		Assert.Equal(("", "", ""), await WeatherService.ReverseGeocodeAsync(client, 1, 2));
		Assert.StartsWith("Reverse geocode failed", Assert.Single(log.Messages));
	}

	[Fact]
	public async Task ShortSearchReturnsEmptyAndCallerCancellationPropagates()
	{
		var cancelled = new CancellationToken(canceled: true);
		Assert.Empty(await WeatherService.SearchLocationsAsync(" A, California ", cancelled));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WeatherService.SearchLocationsAsync("Albany", cancelled));
	}

	private static async Task ConfigureAsync(WeatherService service, string place, double? latitude = null,
		double? longitude = null, bool fahrenheit = false, bool guessed = false)
	{
		var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		void OnChange() => changed.TrySetResult();
		service.WeatherChanged += OnChange;
		try
		{
			service.Configure(place, latitude, longitude, fahrenheit, guessed);
			await changed.Task.WaitAsync(TimeSpan.FromSeconds(5));
		}
		finally
		{
			service.WeatherChanged -= OnChange;
		}
	}

	private sealed class WeatherHandler(params string?[] responses) : HttpMessageHandler
	{
		internal List<string> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add(request.RequestUri?.AbsoluteUri ?? "");
			string? body = responses[Requests.Count - 1];
			return Task.FromResult(body is null
				? new HttpResponseMessage(HttpStatusCode.BadGateway)
				: new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
		}
	}
}
