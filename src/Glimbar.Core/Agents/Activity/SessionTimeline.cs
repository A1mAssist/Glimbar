using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Core.Agents.Activity;

public static class SessionTimeline
{
	public static CalendarEvent? GetCurrentEvent(IReadOnlyList<CalendarEvent> events, DateTimeOffset now)
	{
		CalendarEvent? currentEvent = null;
		foreach (CalendarEvent candidate in events)
		{
			if (!candidate.AllDay && !(candidate.Start > now) && !(candidate.End <= now) && (currentEvent == null || candidate.End < currentEvent.End))
			{
				currentEvent = candidate;
			}
		}
		return currentEvent;
	}

	public static string FormatRemaining(TimeSpan remaining)
	{
		if (remaining <= TimeSpan.Zero)
		{
			return "over";
		}
		int totalMinutes = (int)Math.Ceiling(remaining.TotalMinutes);
		if (totalMinutes < 60)
		{
			return $"ends in {Math.Max(1, totalMinutes)} min";
		}
		int hours = totalMinutes / 60;
		int minutes = totalMinutes % 60;
		if (minutes != 0)
		{
			return $"ends in {hours} h {minutes} min";
		}
		return $"ends in {hours} h";
	}
}
