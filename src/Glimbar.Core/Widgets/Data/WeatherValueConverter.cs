using System;
using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public static class WeatherValueConverter
{
	private const double MinCelsius = 15.0;
	private const double MaxCelsius = 125.0;
	private const byte MissingByte = 128;

	public static double? FindOutdoorTemperature(IEnumerable<double> samples)
	{
		double? highest = null;
		foreach (double sample in samples)
		{
			double celsius = sample / 10.0 - 273.15;
			if (celsius < MinCelsius || celsius > MaxCelsius || Math.Abs(celsius - 27.85) < 0.2)
			{
				continue;
			}
			if (highest is null || celsius > highest)
			{
				highest = celsius;
			}
		}
		return highest;
	}

	public static bool IsValidSensorValue(byte value) => value != MissingByte;

	public static double? CelsiusFromTenthsKelvin(ulong raw)
	{
		double celsius = raw / 10.0;
		return celsius is >= MinCelsius and <= MaxCelsius ? celsius : null;
	}

	public static string FormatTemperature(double celsius, bool fahrenheit)
	{
		double degrees = fahrenheit ? celsius * 9.0 / 5.0 + 32.0 : celsius;
		return $"{Math.Round(degrees):0}°";
	}

	public static int GetHeatBand(double celsius) => celsius switch
	{
		>= 90 => 2,
		>= 80 => 1,
		_ => 0
	};
}
