using System;

namespace Glimbar.Core.Agents.Activity;

public static class RemainingTimeFormatter
{
	public static string Format(int seconds)
	{
		if (seconds < 0)
		{
			return "";
		}
		int totalMinutes = Math.Max(1, (int)Math.Round((double)seconds / 60.0));
		if (totalMinutes < 60)
		{
			return $"{totalMinutes} min left";
		}
		int hours = totalMinutes / 60;
		int minutes = totalMinutes % 60;
		if (minutes != 0)
		{
			return $"{hours} h {minutes} min left";
		}
		return $"{hours} h left";
	}
}
