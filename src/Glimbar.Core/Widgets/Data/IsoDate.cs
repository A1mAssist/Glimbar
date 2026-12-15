using System;
using System.Globalization;

namespace Glimbar.Core.Widgets.Data;

public static class IsoDate
{
	public static int DaysBetween(DateOnly start, DateOnly end)
	{
		return start.DayNumber - end.DayNumber;
	}

	public static DateOnly? TryParse(string? text)
	{
		if (!DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var result))
		{
			return null;
		}
		return result;
	}
}
