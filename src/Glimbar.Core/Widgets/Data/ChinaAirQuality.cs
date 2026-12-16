using System;

namespace Glimbar.Core.Widgets.Data;

/// <summary>
/// Estimates China's AQI (HJ 633-2012) from pollutant concentrations.
/// PM2.5, PM10, O3, NO2 and SO2 are in µg/m³; CO is in mg/m³.
/// </summary>
public static class ChinaAirQuality
{
	private static readonly double[] IaQi = [0, 50, 100, 150, 200, 300, 400, 500];
	private static readonly double[] Pm25 = [0, 35, 75, 115, 150, 250, 350, 500];
	private static readonly double[] Pm10 = [0, 50, 150, 250, 350, 420, 500, 600];
	private static readonly double[] Ozone = [0, 160, 200, 300, 400, 800, 1000, 1200];
	private static readonly double[] NitrogenDioxide = [0, 40, 80, 180, 280, 565, 750, 940];
	private static readonly double[] SulphurDioxide = [0, 50, 150, 475, 800, 1600, 2100, 2620];
	private static readonly double[] CarbonMonoxide = [0, 2, 4, 14, 24, 36, 48, 60];

	public static int? CalculateAqi(
		double? pm25,
		double? pm10,
		double? ozone,
		double? nitrogenDioxide,
		double? sulphurDioxide,
		double? carbonMonoxideMilligramsPerCubicMetre)
	{
		double? maximum = null;
		maximum = Larger(maximum, IndividualAqi(pm25, Pm25));
		maximum = Larger(maximum, IndividualAqi(pm10, Pm10));
		maximum = Larger(maximum, IndividualAqi(ozone, Ozone));
		maximum = Larger(maximum, IndividualAqi(nitrogenDioxide, NitrogenDioxide));
		maximum = Larger(maximum, IndividualAqi(sulphurDioxide, SulphurDioxide));
		maximum = Larger(maximum, IndividualAqi(carbonMonoxideMilligramsPerCubicMetre, CarbonMonoxide));
		return maximum is double value ? (int)Math.Round(value, MidpointRounding.AwayFromZero) : null;
	}

	private static double? Larger(double? first, double? second)
	{
		if (first is null)
		{
			return second;
		}
		if (second is null)
		{
			return first;
		}
		return Math.Max(first.Value, second.Value);
	}

	private static double? IndividualAqi(double? concentration, double[] breakpoints)
	{
		if (concentration is not double value || double.IsNaN(value) || double.IsInfinity(value) || value < 0d)
		{
			return null;
		}
		if (value >= breakpoints[breakpoints.Length - 1])
		{
			return IaQi[IaQi.Length - 1];
		}
		for (int index = 1; index < breakpoints.Length; index++)
		{
			if (value <= breakpoints[index])
			{
				double low = breakpoints[index - 1];
				double high = breakpoints[index];
				if (high <= low)
				{
					return IaQi[index];
				}
				return IaQi[index - 1] + (IaQi[index] - IaQi[index - 1]) * (value - low) / (high - low);
			}
		}
		return IaQi[IaQi.Length - 1];
	}
}
