using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Glimbar.Core.Widgets.Data;

public static class IcsCalendarParser
{
	private const int MaxOccurrencesPerSeries = 400;
	private const int MaxIterationsPerSeries = 20_000;

	private readonly record struct DateProperty(string Value, string? Parameters = null);

	private readonly record struct CalendarTime(DateTime Wall, TimeZoneInfo Zone, bool AllDay)
	{
		public DateTimeOffset Instant => ToLocalDateTimeOffset(Wall, Zone);
	}

	private sealed class EventBlock
	{
		public string? Uid;
		public string? Summary;
		public DateProperty? Start;
		public DateProperty? End;
		public string? Duration;
		public string? RecurrenceRule;
		public DateProperty? RecurrenceId;
		public List<DateProperty> ExclusionDates { get; } = [];
		public bool Cancelled;
		public string? ConferenceUrl;
		public string? Url;
		public string? Location;
		public string? Description;
	}

	private sealed class RecurrenceRule
	{
		public string Frequency = "";
		public int Interval = 1;
		public int? Count;
		public DateTimeOffset? Until;
		public DayOfWeek WeekStart = DayOfWeek.Monday;
		public HashSet<DayOfWeek> ByDay { get; } = [];
	}

	public static IReadOnlyList<CalendarEvent> Parse(string ics, DateTimeOffset from, DateTimeOffset end)
	{
		var blocks = ParseEventBlocks(UnfoldLines(ics));
		var zones = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);
		var overrides = IndexOverrides(blocks, zones);
		var events = new List<CalendarEvent>();

		foreach (var block in blocks)
		{
			if (block.Start is null || block.Cancelled)
			{
				continue;
			}

			var exclusions = ParseExclusions(block.ExclusionDates, zones);
			if (block.RecurrenceId is null && block.Uid is { } uid && overrides.TryGetValue(uid, out var replaced))
			{
				exclusions.UnionWith(replaced);
			}
			AddOccurrences(events, block, exclusions, zones, from, end);
		}

		events.Sort(static (left, right) => left.Start.CompareTo(right.Start));
		return events;
	}

	// Moved and cancelled instances suppress the original time, even without a DTSTART.
	private static Dictionary<string, HashSet<DateTime>> IndexOverrides(
		List<EventBlock> blocks, Dictionary<string, TimeZoneInfo> zones)
	{
		var overrides = new Dictionary<string, HashSet<DateTime>>(StringComparer.Ordinal);
		foreach (var block in blocks)
		{
			if (block.Uid is not { } uid || ParseTime(block.RecurrenceId, zones) is not { } original)
			{
				continue;
			}
			if (!overrides.TryGetValue(uid, out var instants))
			{
				instants = [];
				overrides.Add(uid, instants);
			}
			instants.Add(original.Instant.UtcDateTime);
		}
		return overrides;
	}

	private static HashSet<DateTime> ParseExclusions(List<DateProperty> dates, Dictionary<string, TimeZoneInfo> zones)
	{
		var exclusions = new HashSet<DateTime>();
		foreach (var date in dates)
		{
			foreach (string value in date.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
			{
				if (ParseTime(new DateProperty(value, date.Parameters), zones) is { } excluded)
				{
					exclusions.Add(excluded.Instant.UtcDateTime);
				}
			}
		}
		return exclusions;
	}

	private static List<EventBlock> ParseEventBlocks(List<string> lines)
	{
		var blocks = new List<EventBlock>();
		EventBlock? current = null;
		int nestedDepth = 0;
		foreach (string line in lines)
		{
			if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
			{
				current = new EventBlock();
				nestedDepth = 0;
			}
			else if (current is null)
			{
				continue;
			}
			else if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
			{
				blocks.Add(current);
				current = null;
			}
			else if (line.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase))
			{
				nestedDepth++;
			}
			else if (line.StartsWith("END:", StringComparison.OrdinalIgnoreCase))
			{
				nestedDepth = Math.Max(0, nestedDepth - 1);
			}
			else if (nestedDepth == 0)
			{
				ReadProperty(current, line);
			}
		}
		return blocks;
	}

	private static void ReadProperty(EventBlock block, string line)
	{
		int colon = line.IndexOf(':');
		if (colon < 0)
		{
			return;
		}

		string header = line[..colon];
		string value = line[(colon + 1)..];
		int separator = header.IndexOf(';');
		string name = separator < 0 ? header : header[..separator];
		string? parameters = separator < 0 ? null : header[(separator + 1)..];
		switch (name.ToUpperInvariant())
		{
			case "UID": block.Uid = value.Trim(); break;
			case "SUMMARY": block.Summary = UnescapeText(value); break;
			case "DTSTART": block.Start = new DateProperty(value, parameters); break;
			case "DTEND": block.End = new DateProperty(value, parameters); break;
			case "DURATION": block.Duration = value; break;
			case "RRULE": block.RecurrenceRule = value; break;
			case "RECURRENCE-ID": block.RecurrenceId = new DateProperty(value, parameters); break;
			case "EXDATE": block.ExclusionDates.Add(new DateProperty(value, parameters)); break;
			case "STATUS": block.Cancelled = value.Trim().Equals("CANCELLED", StringComparison.OrdinalIgnoreCase); break;
			case "X-GOOGLE-CONFERENCE": block.ConferenceUrl = value; break;
			case "URL": block.Url = value; break;
			case "LOCATION": block.Location = UnescapeText(value); break;
			case "DESCRIPTION": block.Description = UnescapeText(value); break;
		}
	}

	private static void AddOccurrences(List<CalendarEvent> events, EventBlock block, HashSet<DateTime> exclusions,
		Dictionary<string, TimeZoneInfo> zones, DateTimeOffset from, DateTimeOffset end)
	{
		if (ParseTime(block.Start, zones) is not { } start)
		{
			return;
		}

		string title = block.Summary ?? "(no title)";
		string link = MeetingLinkDetector.FindMeetingLink(block.ConferenceUrl, block.Url, block.Location, block.Description);
		var (days, elapsed) = GetDuration(start, ParseTime(block.End, zones), block.Duration);

		bool AddIfOverlapping(DateTime wall, DateTimeOffset instant)
		{
			if (days > (DateTime.MaxValue - wall).Days)
			{
				return false;
			}
			var finish = days == 0 ? instant : ToLocalDateTimeOffset(wall.AddDays(days), start.Zone);
			if (elapsed > DateTimeOffset.MaxValue - finish || elapsed > DateTime.MaxValue - finish.DateTime)
			{
				return false;
			}
			finish = (finish + elapsed).ToLocalTime();
			if (finish <= from || instant >= end)
			{
				return false;
			}
			events.Add(new CalendarEvent(title, instant, finish, start.AllDay, link));
			return true;
		}

		if (block.RecurrenceId is not null || block.RecurrenceRule is null)
		{
			AddIfOverlapping(start.Wall, start.Instant);
			return;
		}

		var rule = ParseRecurrenceRule(block.RecurrenceRule, zones);
		int added = 0;
		foreach (var (wall, instant) in EnumerateStarts(start, TimeSpan.FromDays(days) + elapsed, rule, from, end))
		{
			if (exclusions.Contains(instant.UtcDateTime) || !AddIfOverlapping(wall, instant))
			{
				continue;
			}
			if (++added == MaxOccurrencesPerSeries)
			{
				break;
			}
		}
	}

	private static (int Days, TimeSpan Elapsed) GetDuration(CalendarTime start, CalendarTime? end, string? duration)
	{
		if (end is { } finish)
		{
			// DTEND fixes the elapsed length of a timed series. Dates span whole calendar days.
			return start.AllDay && finish.AllDay
				? ((finish.Wall - start.Wall).Days, TimeSpan.Zero)
				: (0, finish.Instant - start.Instant);
		}
		if (duration is not null && ParseDuration(duration.AsSpan().Trim()) is { } parsed
			&& (!start.AllDay || parsed.Elapsed == TimeSpan.Zero))
		{
			return parsed;
		}
		return start.AllDay ? (1, TimeSpan.Zero) : (0, TimeSpan.FromHours(1));
	}

	// DURATION applies nominal weeks/days first, then exact hours, minutes and seconds.
	private static (int Days, TimeSpan Elapsed)? ParseDuration(ReadOnlySpan<char> value)
	{
		if (value.StartsWith('+'))
		{
			value = value[1..];
		}
		if (value.IsEmpty || char.ToUpperInvariant(value[0]) != 'P')
		{
			return null;
		}
		value = value[1..];
		int weeks = ReadPart(ref value, 'W');
		if (weeks > 0)
		{
			return value.IsEmpty && weeks <= DateTime.MaxValue.Ticks / TimeSpan.TicksPerDay / 7
				? (weeks * 7, TimeSpan.Zero) : null;
		}
		int days = ReadPart(ref value, 'D');
		long seconds = 0;
		if (!value.IsEmpty && char.ToUpperInvariant(value[0]) == 'T')
		{
			value = value[1..];
			if (value.IsEmpty)
			{
				return null;
			}
			seconds = ReadPart(ref value, 'H') * 3600L + ReadPart(ref value, 'M') * 60L + ReadPart(ref value, 'S');
		}
		long totalSeconds = days * 86400L + seconds;
		return value.IsEmpty && totalSeconds > 0 && totalSeconds <= DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond
			? (days, TimeSpan.FromSeconds(seconds)) : null;

		static int ReadPart(ref ReadOnlySpan<char> remaining, char unit)
		{
			int digits = remaining.IndexOfAnyExceptInRange('0', '9');
			if (digits <= 0 || char.ToUpperInvariant(remaining[digits]) != unit
				|| !int.TryParse(remaining[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out int amount))
			{
				return 0;
			}
			remaining = remaining[(digits + 1)..];
			return amount;
		}
	}

	private static IEnumerable<(DateTime Wall, DateTimeOffset Instant)> EnumerateStarts(
		CalendarTime start, TimeSpan elapsed, RecurrenceRule rule, DateTimeOffset from, DateTimeOffset end)
	{
		if (rule.Frequency is not ("DAILY" or "WEEKLY"))
		{
			yield break;
		}

		bool weekly = rule.Frequency == "WEEKLY";
		long periodDays = weekly ? 7L * rule.Interval : rule.Interval;
		long stepDays = weekly && rule.ByDay.Count > 0 ? 1 : periodDays;
		int firstDayOffset = ((int)start.Wall.DayOfWeek - (int)rule.WeekStart + 7) % 7;
		DateTime wall = rule.Count.HasValue ? start.Wall : FirstCandidate(start, elapsed, periodDays, from);
		int matched = 0;
		for (int attempt = 0; attempt < MaxIterationsPerSeries; attempt++)
		{
			if (attempt > 0)
			{
				if (stepDays > (DateTime.MaxValue - wall).Days)
				{
					yield break;
				}
				wall = wall.AddDays(stepDays);
			}
			var instant = ToLocalDateTimeOffset(wall, start.Zone);
			if (instant >= end || instant > rule.Until || matched >= rule.Count)
			{
				yield break;
			}
			if (rule.ByDay.Count > 0 && !rule.ByDay.Contains(wall.DayOfWeek))
			{
				continue;
			}
			if (weekly && ((wall.Date - start.Wall.Date).Days + firstDayOffset) / 7 % rule.Interval != 0)
			{
				continue;
			}

			// COUNT includes occurrences excluded by EXDATE or replaced by RECURRENCE-ID.
			matched++;
			yield return (wall, instant);
		}
	}

	private static DateTime FirstCandidate(CalendarTime start, TimeSpan elapsed, long periodDays, DateTimeOffset from)
	{
		// Keep one full period of overlap when skipping old occurrences of an uncounted series.
		double days = (from - start.Instant - elapsed).TotalDays;
		double periods = Math.Floor(days / periodDays) - 1;
		return periods > 0 ? start.Wall.AddDays(periods * periodDays) : start.Wall;
	}

	private static RecurrenceRule ParseRecurrenceRule(string text, Dictionary<string, TimeZoneInfo> zones)
	{
		var rule = new RecurrenceRule();
		foreach (string part in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
		{
			int separator = part.IndexOf('=');
			if (separator < 0)
			{
				continue;
			}
			string value = part[(separator + 1)..];
			switch (part[..separator].ToUpperInvariant())
			{
				case "FREQ":
					rule.Frequency = value.ToUpperInvariant();
					break;
				case "INTERVAL" when int.TryParse(value, out int interval) && interval > 0:
					rule.Interval = interval;
					break;
				case "COUNT" when int.TryParse(value, out int count):
					rule.Count = count;
					break;
				case "UNTIL" when ParseTime(new DateProperty(value), zones) is { } until:
					rule.Until = until.Instant;
					break;
				case "WKST" when ParseWeekday(value) is { } weekStart:
					rule.WeekStart = weekStart;
					break;
				case "BYDAY":
					foreach (string token in value.Split(','))
					{
						if (ParseWeekday(token) is { } weekday)
						{
							rule.ByDay.Add(weekday);
						}
					}
					break;
			}
		}
		return rule;
	}

	private static DayOfWeek? ParseWeekday(string token) => token.Length < 2 ? null : token[^2..].ToUpperInvariant() switch
	{
		"MO" => DayOfWeek.Monday,
		"TU" => DayOfWeek.Tuesday,
		"WE" => DayOfWeek.Wednesday,
		"TH" => DayOfWeek.Thursday,
		"FR" => DayOfWeek.Friday,
		"SA" => DayOfWeek.Saturday,
		"SU" => DayOfWeek.Sunday,
		_ => null
	};

	public static bool TryParseDateTime(string value, string? parameters, out DateTimeOffset instant, out bool allDay)
	{
		var time = ParseTime(new DateProperty(value, parameters), null);
		instant = time?.Instant ?? default;
		allDay = time?.AllDay ?? false;
		return time.HasValue;
	}

	private static CalendarTime? ParseTime(DateProperty? property, Dictionary<string, TimeZoneInfo>? zones)
	{
		if (property is not { } date)
		{
			return null;
		}

		string value = date.Value.Trim();
		bool allDay = value.Length == 8 || (date.Parameters is { } parameters
			&& parameters.Contains("VALUE=DATE", StringComparison.OrdinalIgnoreCase)
			&& !parameters.Contains("VALUE=DATE-TIME", StringComparison.OrdinalIgnoreCase));
		if (allDay)
		{
			string day = value.Length > 8 ? value[..8] : value;
			return DateTime.TryParseExact(day, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var midnight)
				? new CalendarTime(midnight, TimeZoneInfo.Local, true) : null;
		}

		bool utc = value.EndsWith('Z');
		string timestamp = utc ? value[..^1] : value;
		if (!DateTime.TryParseExact(timestamp, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall))
		{
			return null;
		}
		return new CalendarTime(wall, utc ? TimeZoneInfo.Utc : ResolveTimeZone(date.Parameters, zones), false);
	}

	private static DateTimeOffset ToLocalDateTimeOffset(DateTime wall, TimeZoneInfo zone) =>
		CalendarWallTime.Resolve(wall, zone).ToLocalTime();

	private static TimeZoneInfo ResolveTimeZone(string? parameters, Dictionary<string, TimeZoneInfo>? zones)
	{
		string? id = GetTimeZoneId(parameters);
		if (id is null)
		{
			return TimeZoneInfo.Local;
		}
		if (zones is not null && zones.TryGetValue(id, out var cached))
		{
			return cached;
		}

		var zone = TimeZoneInfo.Local;
		string candidate = id;
		while (candidate.Length > 0)
		{
			if (TimeZoneInfo.TryFindSystemTimeZoneById(candidate, out var found))
			{
				zone = found;
				break;
			}
			// Strip vendor prefixes while keeping the final region/city pair intact.
			int slash = candidate.IndexOf('/');
			if (slash < 0 || candidate.IndexOf('/', slash + 1) < 0)
			{
				break;
			}
			candidate = candidate[(slash + 1)..];
		}
		if (zones is not null)
		{
			zones[id] = zone;
		}
		return zone;
	}

	private static string? GetTimeZoneId(string? parameters)
	{
		if (parameters is null)
		{
			return null;
		}
		foreach (string parameter in parameters.Split(';'))
		{
			int separator = parameter.IndexOf('=');
			if (separator >= 0 && parameter[..separator].Trim().Equals("TZID", StringComparison.OrdinalIgnoreCase))
			{
				string id = parameter[(separator + 1)..].Trim().Trim('"').Trim();
				return id.Length == 0 ? null : id;
			}
		}
		return null;
	}

	public static List<string> UnfoldLines(string ics)
	{
		var lines = new List<string>();
		ReadOnlySpan<char> text = ics.AsSpan();
		StringBuilder? folded = null;
		foreach (Range range in text.Split('\n'))
		{
			ReadOnlySpan<char> line = text[range].TrimEnd('\r');
			if (lines.Count > 0 && line.Length > 0 && line[0] is ' ' or '\t')
			{
				folded ??= new StringBuilder(lines[^1]);
				folded.Append(line[1..]);
			}
			else
			{
				if (folded is not null)
				{
					lines[^1] = folded.ToString();
					folded = null;
				}
				lines.Add(line.ToString());
			}
		}
		if (folded is not null)
		{
			lines[^1] = folded.ToString();
		}
		return lines;
	}

	private static string UnescapeText(string value) => value
		.Replace("\\n", " ").Replace("\\N", " ")
		.Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
}
