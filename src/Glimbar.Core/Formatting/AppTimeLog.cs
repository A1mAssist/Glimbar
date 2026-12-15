using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Formatting;

public sealed record AppTimeLog
{
	public DateOnly Day { get; set; }

	public IReadOnlyList<AppTimeEntry> Entries { get; set; }

	public AppTimeLog(DateOnly day, IReadOnlyList<AppTimeEntry> entries)
	{
		this.Day = day;
		this.Entries = entries;

	}

	public static AppTimeLog CreateEmpty(DateOnly day)
	{
		return new AppTimeLog(day, Array.Empty<AppTimeEntry>());
	}

	public AppTimeLog AddUsage(DateOnly day, string appName, TimeSpan duration, bool isGame)
	{
		if (string.IsNullOrWhiteSpace(appName) || duration <= TimeSpan.Zero)
		{
			if (day <= Day)
			{
				return this;
			}
			return CreateEmpty(day);
		}
		if (day < Day)
		{
			return this;
		}
		IReadOnlyList<AppTimeEntry> entries = day > Day ? Array.Empty<AppTimeEntry>() : Entries;
		AppTimeEntry? existing = entries.FirstOrDefault(entry => string.Equals(entry.App, appName, StringComparison.OrdinalIgnoreCase));
		List<AppTimeEntry> updated;
		if (existing is null)
		{
			updated = new List<AppTimeEntry>(entries.Count + 1);
			updated.AddRange(entries);
			updated.Add(new AppTimeEntry(appName, duration, isGame));
		}
		else
		{
			updated = entries.Select(entry => ReferenceEquals(entry, existing)
				? entry with { Time = entry.Time + duration, Game = entry.Game | isGame }
				: entry).ToList();
		}
		return new AppTimeLog(day, updated);
	}

	public AppTimeLog AdvanceToDay(DateOnly day)
	{
		if (day <= Day)
		{
			return this;
		}
		return CreateEmpty(day);
	}

	public TimeSpan Total => Entries.Aggregate(TimeSpan.Zero, (TimeSpan total, AppTimeEntry timeEntry) => total + timeEntry.Time);

	public TimeSpan GameTotal => (from entry in Entries
								  where entry.Game
								  select entry).Aggregate(TimeSpan.Zero, (TimeSpan total, AppTimeEntry timeEntry) => total + timeEntry.Time);

	public IReadOnlyList<AppTimeEntry> GetTopAppsByTime(int count)
	{
		List<AppTimeEntry> top = new List<AppTimeEntry>();
		top.AddRange((from entry in Entries
					  orderby entry.Time descending
					  select entry).Take(count));
		return top.AsReadOnly();
	}

	public IReadOnlyList<AppTimeEntry> GetTopGamesByTime(int count)
	{
		List<AppTimeEntry> top = new List<AppTimeEntry>();
		top.AddRange((from entry in Entries
					  where entry.Game
					  orderby entry.Time descending
					  select entry).Take(count));
		return top.AsReadOnly();
	}

	public static string FormatDuration(TimeSpan duration)
	{
		if (!(duration.TotalHours >= 1.0))
		{
			return $"{(int)duration.TotalMinutes}m";
		}
		return $"{(int)duration.TotalHours}h {duration.Minutes:00}m";
	}

	public void Deconstruct(out DateOnly day, out IReadOnlyList<AppTimeEntry> entries)
	{
		day = Day;
		entries = Entries;
	}
}
