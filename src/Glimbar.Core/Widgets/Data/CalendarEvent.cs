using System;

namespace Glimbar.Core.Widgets.Data;

public sealed record CalendarEvent
{
	public string Title { get; set; }

	public DateTimeOffset Start { get; set; }

	public DateTimeOffset End { get; set; }

	public bool AllDay { get; set; }

	public string Link { get; set; }

	public CalendarEvent(string title, DateTimeOffset start, DateTimeOffset end, bool allDay, string link = "")
	{
		Title = title;
		Start = start;
		End = end;
		AllDay = allDay;
		Link = link;
	}

	public void Deconstruct(out string title, out DateTimeOffset start, out DateTimeOffset end, out bool allDay, out string link)
	{
		title = Title;
		start = Start;
		end = End;
		allDay = AllDay;
		link = Link;
	}
}
