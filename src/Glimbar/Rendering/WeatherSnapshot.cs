using System;
using Glimbar.Services;
using Glimbar.Core.Formatting;

namespace Glimbar.Rendering;

public sealed record WeatherSnapshot
{
	public string Place { get; set; }

	public double Temperature { get; set; }

	public double High { get; set; }

	public double Low { get; set; }

	public WeatherIcon Icon { get; set; }

	public bool Fahrenheit { get; set; }

	public DateTimeOffset At { get; set; }

	public bool Guessed { get; set; }

	public string Note { get; set; }

	public int Code { get; set; }

	public bool IsDay { get; set; }

	public DateTime? Sunrise { get; set; }

	public DateTime? Sunset { get; set; }

	public TimeSpan UtcOffset { get; set; }

	public int? UsAqi { get; set; }

	public double? Pm25 { get; set; }

	public int? ChinaAqi { get; set; }

	public static readonly WeatherSnapshot Empty = new WeatherSnapshot("", 0.0, 0.0, 0.0, WeatherIcon.Cloud, false, default, false, "");

	public WeatherSnapshot(string place, double temperature, double high, double low, WeatherIcon icon, bool fahrenheit, DateTimeOffset at, bool guessed = false, string note = "", int code = -1, bool isDay = true, DateTime? sunrise = null, DateTime? sunset = null, TimeSpan utcOffset = default(TimeSpan), int? usAqi = null, double? pm25 = null, int? chinaAqi = null)
	{
		this.Place = place;
		this.Temperature = temperature;
		this.High = high;
		this.Low = low;
		this.Icon = icon;
		this.Fahrenheit = fahrenheit;
		this.At = at;
		this.Guessed = guessed;
		this.Note = note;
		this.Code = code;
		this.IsDay = isDay;
		this.Sunrise = sunrise;
		this.Sunset = sunset;
		this.UtcOffset = utcOffset;
		this.UsAqi = usAqi;
		this.Pm25 = pm25;
		this.ChinaAqi = chinaAqi;
	}

	public bool HasData => Place.Length > 0;

	public WeatherIcon GetIconAt(DateTimeOffset now)
	{
		if (Code >= 0)
		{
			return WeatherService.GetIconForCode(Code, DateRangeCheck.IsWithinTimeOfDayRange(DateRangeCheck.GetLocalTimeAtOffset(now, UtcOffset), Sunrise, Sunset, IsDay));
		}
		return Icon;
	}

	public void Deconstruct(
		out string place,
		out double temperature,
		out double high,
		out double low,
		out WeatherIcon icon,
		out bool fahrenheit,
		out DateTimeOffset at,
		out bool guessed,
		out string note,
		out int code,
		out bool isDay,
		out DateTime? sunrise,
		out DateTime? sunset,
		out TimeSpan utcOffset,
		out int? usAqi,
		out double? pm25)
	{
		place = Place;
		temperature = Temperature;
		high = High;
		low = Low;
		icon = Icon;
		fahrenheit = Fahrenheit;
		at = At;
		guessed = Guessed;
		note = Note;
		code = Code;
		isDay = IsDay;
		sunrise = Sunrise;
		sunset = Sunset;
		utcOffset = UtcOffset;
		usAqi = UsAqi;
		pm25 = Pm25;
	}
}
