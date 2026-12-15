using System;

namespace Glimbar.Core.Widgets.Data;

public static class MoonPhaseCalculator
{
	public const double SynodicMonthDays = 29.530588853;

	private static readonly DateTimeOffset ReferenceNewMoon = new(2000, 1, 6, 18, 14, 0, TimeSpan.Zero);

	public static MoonState Compute(DateTimeOffset date)
	{
		double age = (date - ReferenceNewMoon).TotalDays / SynodicMonthDays % 1.0;
		if (age < 0)
		{
			age += 1.0;
		}
		double illuminated = (1.0 - Math.Cos(Math.PI * 2.0 * age)) / 2.0;
		return new MoonState(age, illuminated, GetPhaseName(age));
	}

	private static string GetPhaseName(double age)
	{
		int phase = (int)Math.Floor((age * 8.0 + 0.5) % 8.0);
		return phase switch
		{
			0 => "New moon",
			1 => "Waxing crescent",
			2 => "First quarter",
			3 => "Waxing gibbous",
			4 => "Full moon",
			5 => "Waning gibbous",
			6 => "Last quarter",
			_ => "Waning crescent"
		};
	}
}
