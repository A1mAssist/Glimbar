using System;
using System.Globalization;

namespace Glimbar.Core.Formatting;

public static class ClockDigits
{
	public static (float Hour, float Minute) GetHandAngles(DateTimeOffset value)
	{
		int minute = value.Minute;
		return (Hour: ((float)(value.Hour % 12) + (float)minute / 60f) * 30f, Minute: (float)minute * 6f);
	}

	public static string GetMinuteKey(DateTimeOffset value)
	{
		return value.ToString("HH:mm", CultureInfo.InvariantCulture);
	}
}
