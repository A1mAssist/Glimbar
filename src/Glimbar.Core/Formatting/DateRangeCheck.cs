using System;

namespace Glimbar.Core.Formatting;

public static class DateRangeCheck
{
	public static bool IsWithinTimeOfDayRange(DateTime localTime, DateTime? start, DateTime? end, bool fallback)
	{
		if (start is null || end is null || start.Value.TimeOfDay == end.Value.TimeOfDay)
		{
			return fallback;
		}

		TimeSpan from = start.Value.TimeOfDay;
		TimeSpan to = end.Value.TimeOfDay;
		TimeSpan time = localTime.TimeOfDay;
		return from < to ? time >= from && time < to : time >= from || time < to;
	}

	public static DateTime GetLocalTimeAtOffset(DateTimeOffset timestamp, TimeSpan utcOffset)
	{
		return timestamp.UtcDateTime + utcOffset;
	}
}
