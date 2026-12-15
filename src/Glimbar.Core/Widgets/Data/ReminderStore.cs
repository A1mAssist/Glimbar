using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public sealed class ReminderStore
{
	public const int MaxReminders = 16;

	private readonly List<Reminder> _reminders = new();

	public Reminder? NextReminder => _reminders.Count == 0 ? null : _reminders[0];

	public IReadOnlyList<Reminder> Reminders => _reminders;

	public int GetCount() => _reminders.Count;

	public bool IsFull => _reminders.Count >= MaxReminders;

	private void SortByDueTime() => _reminders.Sort(static (left, right) =>
	{
		int order = left.EffectiveDue.CompareTo(right.EffectiveDue);
		return order != 0 ? order : StringComparer.Ordinal.Compare(left.Id, right.Id);
	});

	public Reminder? AddReminder(string text, DateTimeOffset due, ReminderRepeat repeat = ReminderRepeat.None) =>
		AddReminder(Reminder.Create(text, due, repeat));

	public Reminder? AddReminder(Reminder reminder)
	{
		if (IsFull)
		{
			return null;
		}
		Reminder added = reminder with
		{
			Id = string.IsNullOrWhiteSpace(reminder.Id) ? Reminder.NewId() : reminder.Id,
			Text = reminder.Text.Trim()
		};
		_reminders.Add(added);
		SortByDueTime();
		return added;
	}

	public void ReplaceAll(IEnumerable<Reminder> reminders)
	{
		// Existing settings may predate the limit. Never evict them on reload or self-replacement.
		Reminder[] replacement = reminders.ToArray();
		_reminders.Clear();
		_reminders.AddRange(replacement);
		SortByDueTime();
	}

	public bool RemoveById(string reminderId)
	{
		int index = _reminders.FindIndex(item => item.Id == reminderId);
		if (index < 0)
			return false;
		Reminder reminder = _reminders[index];
		if (reminder.Repeat != ReminderRepeat.None && reminder.SnoozedUntil is not null)
		{
			// The panel's check mark completes the pending snooze, leaving the series in place.
			_reminders[index] = reminder with { SnoozedUntil = null };
			SortByDueTime();
		}
		else
		{
			_reminders.RemoveAt(index);
		}
		return true;
	}

	public void Clear() => _reminders.Clear();

	public IReadOnlyList<Reminder> TakeDue(DateTimeOffset now, TimeZoneInfo? zone = null)
	{
		if (_reminders.Count == 0 || _reminders[0].EffectiveDue > now)
		{
			return Array.Empty<Reminder>();
		}
		int count = 1;
		while (count < _reminders.Count && _reminders[count].EffectiveDue <= now) count++;
		var due = new Reminder[count];
		_reminders.CopyTo(0, due, 0, count);
		_reminders.RemoveRange(0, due.Length);
		for (int index = 0; index < due.Length; index++)
		{
			Reminder reminder = due[index];
			if (reminder.Repeat == ReminderRepeat.None)
				continue;

			// Coalesce a collision into one notification, advancing only the clocks that are due.
			Reminder next = reminder.Due <= now ? AdvanceOccurrence(reminder, now, zone) : reminder;
			if (next.SnoozedUntil <= now)
				next = next with { SnoozedUntil = null };
			_reminders.Add(next);
			due[index] = reminder with { Due = reminder.EffectiveDue, SnoozedUntil = null };
		}
		SortByDueTime();
		return due;
	}

	public Reminder? ScheduleAfter(Reminder reminder, TimeSpan delay, DateTimeOffset now)
	{
		DateTimeOffset due = now + delay;
		int index = _reminders.FindIndex(candidate => candidate.Id == reminder.Id);
		if (index < 0)
		{
			return AddReminder(reminder with
			{
				Due = due,
				Repeat = ReminderRepeat.None,
				RepeatAtLocalTime = null,
				TimeZoneId = null,
				SnoozedUntil = null
			});
		}
		Reminder current = _reminders[index];
		Reminder scheduled = current.Repeat == ReminderRepeat.None
			? current with { Due = due }
			: current with { SnoozedUntil = due };
		_reminders[index] = scheduled;
		SortByDueTime();
		return scheduled;
	}

	public static DateTimeOffset AdvanceOccurrence(DateTimeOffset from, ReminderRepeat repeat, DateTimeOffset after, TimeZoneInfo? zone = null)
	{
		if (repeat == ReminderRepeat.None)
		{
			return from;
		}
		zone = ResolveTimeZone(from, zone);
		return AdvanceOccurrence(TimeZoneInfo.ConvertTime(from, zone).DateTime, repeat, after, zone);
	}

	private static Reminder AdvanceOccurrence(Reminder reminder, DateTimeOffset after, TimeZoneInfo? zone)
	{
		zone = ResolveTimeZone(reminder.Due, zone, reminder.TimeZoneId);
		DateTime local = TimeZoneInfo.ConvertTime(reminder.Due, zone).DateTime;
		TimeOnly time = reminder.RepeatAtLocalTime ?? TimeOnly.FromDateTime(local);
		return reminder with
		{
			Due = AdvanceOccurrence(local.Date + time.ToTimeSpan(), reminder.Repeat, after, zone),
			RepeatAtLocalTime = time,
			TimeZoneId = zone.Id == "fixed" ? reminder.TimeZoneId : zone.Id
		};
	}

	private static DateTimeOffset AdvanceOccurrence(DateTime wallTime, ReminderRepeat repeat, DateTimeOffset after, TimeZoneInfo zone)
	{
		int stepDays = repeat == ReminderRepeat.Weekly ? 7 : 1;
		DateTime afterLocalDate = TimeZoneInfo.ConvertTime(after, zone).Date;
		int elapsedPeriods = (afterLocalDate - wallTime.Date).Days / stepDays;
		wallTime = wallTime.AddDays(Math.Max(0, elapsedPeriods - 1) * stepDays);
		DateTimeOffset next;
		do
		{
			wallTime = wallTime.AddDays(stepDays);
			if (repeat == ReminderRepeat.Weekdays)
			{
				while (wallTime.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
				{
					wallTime = wallTime.AddDays(1);
				}
			}
			next = ToDateTimeOffset(wallTime, zone);
		}
		while (next <= after);
		return next;
	}

	public static DateTimeOffset NextMorning(DateTimeOffset now, int hour, TimeZoneInfo? zone = null)
	{
		zone = ResolveTimeZone(now, zone);
		DateTime tomorrow = TimeZoneInfo.ConvertTime(now, zone).Date.AddDays(1);
		return ToDateTimeOffset(tomorrow.AddHours(hour), zone);
	}

	public static DateTimeOffset ToDateTimeOffset(DateTime wallTime, TimeZoneInfo zone) =>
		CalendarWallTime.Resolve(wallTime, zone);

	private static TimeZoneInfo ResolveTimeZone(DateTimeOffset at, TimeZoneInfo? zone, string? timeZoneId = null)
	{
		if (zone is not null)
		{
			return zone;
		}
		if (!string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? storedZone))
		{
			return storedZone;
		}
		TimeZoneInfo local = TimeZoneInfo.Local;
		return local.GetUtcOffset(at) == at.Offset
			? local
			: TimeZoneInfo.CreateCustomTimeZone("fixed", at.Offset, "fixed", "fixed");
	}

	public static Reminder? ParseReminder(string line, DateTimeOffset now) => ParseReminder(line, now, "en");

	public static Reminder? ParseReminder(string line, DateTimeOffset now, TimeZoneInfo? zone) =>
		ParseReminder(line, now, "en", zone);

	public static Reminder? ParseReminder(string line, DateTimeOffset now, string language, TimeZoneInfo? zone = null)
		=> ParseReminder(line, now, language, out _, zone);

	public static Reminder? ParseReminder(string line, DateTimeOffset now, string language, out bool requiresTimeConfirmation,
		TimeZoneInfo? zone = null)
	{
		requiresTimeConfirmation = false;
		string original = line.Trim();
		if (original.Length == 0)
		{
			return null;
		}

		string remaining = original;
		bool tomorrow = ConsumeTomorrow(ref remaining, language);
		bool hadIn = ConsumePrefix(ref remaining, "in");
		if (hadIn && !tomorrow)
			tomorrow = ConsumeTomorrow(ref remaining, language);

		zone = ResolveTimeZone(now, zone);
		DateTimeOffset due = tomorrow ? NextMorning(now, 9, zone) : now.AddHours(1);
		string token = FirstToken(remaining);
		if (ParseClockTime(token, now, tomorrow, zone) is { } clockTime)
		{
			due = clockTime;
			remaining = remaining[token.Length..].TrimStart();
		}
		else if (token.Length > 0 && char.IsAsciiDigit(token[0]))
		{
			if (TryParseDuration(ref remaining, now, out TimeSpan delay))
				due = TimeZoneInfo.ConvertTime(now + delay, zone);
			else
			{
				requiresTimeConfirmation = true;
				remaining = original;
			}
		}
		else if (hadIn && !tomorrow)
			remaining = original;

		return Reminder.Create(remaining.Length > 0 ? remaining : "Reminder", due);
	}

	private static bool ConsumeTomorrow(ref string remaining, string language) =>
		ConsumePrefix(ref remaining, "tomorrow") ||
		(string.Equals(language, "zh-Hans", StringComparison.OrdinalIgnoreCase) && ConsumePrefix(ref remaining, "明天", allowClock: true));

	private static bool ConsumePrefix(ref string remaining, string prefix, bool allowClock = false)
	{
		if (!remaining.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			return false;
		string rest = remaining[prefix.Length..];
		if (rest.Length > 0 && !char.IsWhiteSpace(rest[0]) && !(allowClock && char.IsAsciiDigit(rest[0]) && FirstToken(rest).Contains(':')))
			return false;
		remaining = rest.TrimStart();
		return true;
	}

	private static string FirstToken(string remaining)
	{
		int end = 0;
		while (end < remaining.Length && !char.IsWhiteSpace(remaining[end]))
			end++;
		return remaining[..end];
	}

	private static DateTimeOffset? ParseClockTime(string time, DateTimeOffset now, bool tomorrow, TimeZoneInfo zone)
	{
		if (!time.Contains(':') || !TimeSpan.TryParseExact(time, [@"h\:mm", @"hh\:mm"], CultureInfo.InvariantCulture, out var clock))
		{
			return null;
		}
		DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
		DateTimeOffset due = ToDateTimeOffset((tomorrow ? today.AddDays(1) : today) + clock, zone);
		return !tomorrow && due <= now ? ToDateTimeOffset(today.AddDays(1) + clock, zone) : due;
	}

	private static bool TryParseDuration(ref string text, DateTimeOffset now, out TimeSpan delay)
	{
		delay = default;
		int digitCount = 0;
		while (digitCount < text.Length && char.IsAsciiDigit(text[digitCount]))
			digitCount++;
		if (!int.TryParse(text.AsSpan(0, digitCount), NumberStyles.None, CultureInfo.InvariantCulture, out int amount)
			|| amount <= 0)
			return false;

		string afterNumber = text[digitCount..].TrimStart();
		string unit = FirstToken(afterNumber);
		long ticks = unit.ToLowerInvariant() switch
		{
			"s" or "sec" or "secs" or "second" or "seconds" => TimeSpan.TicksPerSecond,
			"m" or "min" or "mins" or "minute" or "minutes" => TimeSpan.TicksPerMinute,
			"h" or "hr" or "hrs" or "hour" or "hours" => TimeSpan.TicksPerHour,
			_ => 0
		};
		long availableTicks = DateTime.MaxValue.Ticks - Math.Max(now.Ticks, now.UtcTicks);
		if (ticks == 0 || amount > availableTicks / ticks)
			return false;
		delay = TimeSpan.FromTicks(ticks * amount);
		text = afterNumber[unit.Length..].TrimStart();
		return true;
	}

	public static string FormatDuration(TimeSpan span) => span.TotalSeconds switch
	{
		< 60 => "now",
		<= 3600 => $"{Math.Ceiling(span.TotalMinutes):0}m",
		<= 86400 => $"{Math.Ceiling(span.TotalHours):0}h",
		_ => $"{Math.Ceiling(span.TotalDays):0}d"
	};
}
