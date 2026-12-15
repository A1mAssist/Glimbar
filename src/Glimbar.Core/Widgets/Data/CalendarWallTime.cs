using System;

namespace Glimbar.Core.Widgets.Data;

internal static class CalendarWallTime
{
	public static DateTimeOffset Resolve(DateTime wall, TimeZoneInfo zone)
	{
		wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
		if (zone.IsInvalidTime(wall))
		{
			// RFC 5545 §3.3.5 uses the offset before a gap, whatever its length.
			DateTime before = wall;
			do
			{
				before = before.AddHours(-1);
			}
			while (zone.IsInvalidTime(before));
			return TimeZoneInfo.ConvertTime(new DateTimeOffset(wall, zone.GetUtcOffset(before)), zone);
		}
		if (zone.IsAmbiguousTime(wall))
		{
			// The larger offset gives the first occurrence of a repeated clock time.
			TimeSpan[] offsets = zone.GetAmbiguousTimeOffsets(wall);
			return new DateTimeOffset(wall, offsets[0] > offsets[1] ? offsets[0] : offsets[1]);
		}
		return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
	}
}
