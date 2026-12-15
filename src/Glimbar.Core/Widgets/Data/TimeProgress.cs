using System;

namespace Glimbar.Core.Widgets.Data;

public record struct TimeProgress(double Day, double Week, double Month, double Year)
{
	public static TimeProgress FromDateTime(DateTime time, DayOfWeek firstDayOfWeek = DayOfWeek.Monday)
	{
		double day = time.TimeOfDay.TotalDays;
		int daysSinceWeekStart = (time.DayOfWeek - firstDayOfWeek + 7) % 7;
		double week = (daysSinceWeekStart + day) / 7.0;
		double month = (time.Day - 1 + day) / DateTime.DaysInMonth(time.Year, time.Month);
		double year = (time.DayOfYear - 1 + day) / (DateTime.IsLeapYear(time.Year) ? 366 : 365);
		return new TimeProgress(day, week, month, year);
	}
}
