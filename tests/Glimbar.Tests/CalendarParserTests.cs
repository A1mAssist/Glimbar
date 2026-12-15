using Glimbar.Core.Widgets.Data;
using Xunit.Abstractions;

namespace Glimbar.Tests;

public sealed class CalendarParserTests(ITestOutputHelper output)
{
	[Fact]
	public void UnfoldLines_RemovesOneContinuationCharacterAndPreservesBlankLines()
	{
		const string ics = "SUMMARY:Design\r\n  review\r\n\t (remote)\n\nEND:VEVENT\r\n";

		Assert.Equal(new[] { "SUMMARY:Design review (remote)", "", "END:VEVENT", "" },
			IcsCalendarParser.UnfoldLines(ics));
	}

	[Fact]
	public void UnfoldLines_PreservesOrdinaryLinesAndFlushesLastContinuationAtEof()
	{
		Assert.Equal(new[] { "" }, IcsCalendarParser.UnfoldLines(""));
		Assert.Equal(new[] { " first", "SUMMARY:会议\t室", "", "DESCRIPTION:ab c" },
			IcsCalendarParser.UnfoldLines(" first\nSUMMARY:会\r\n 议\r\n\t\t室\n\nDESCRIPTION:a\n\tb\n  c"));
	}

	[Fact]
	public void UnfoldLines_AllocationScalesWithDescriptionLength()
	{
		string segment = new('x', 72);
		long previous = 0;
		foreach (int count in new[] { 256, 512, 1024 })
		{
			string ics = "DESCRIPTION:a" + string.Concat(Enumerable.Repeat("\r\n " + segment, count));
			_ = IcsCalendarParser.UnfoldLines(ics);
			long before = GC.GetAllocatedBytesForCurrentThread();
			var lines = IcsCalendarParser.UnfoldLines(ics);
			long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			output.WriteLine($"{count} continuations, {ics.Length} chars, {allocated} bytes");
			Assert.Equal("DESCRIPTION:a" + new string('x', 72 * count), Assert.Single(lines));
			Assert.InRange(allocated, 1, 8L * ics.Length);
			if (previous != 0)
				Assert.True(allocated < previous * 2.5, $"{previous} -> {allocated} bytes");
			previous = allocated;
		}
	}

	[Fact]
	public void Parse_OrdersOverlappingEventsAndIgnoresAlarmProperties()
	{
		const string ics = """
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            DTSTART:20240108T114500Z
            DESCRIPTION:Join\nhttps://us02web.zoom.us/j/81234567890.
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20240108T090000Z
            DTEND:20240108T100000Z
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20240108T120000Z
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20240108T093000Z
            DTEND:20240108T103000Z
            SUMMARY;LANGUAGE=en:Design\, research\;\nRoom 2
            URL:https://teams.microsoft.com/meet/123456
            X-GOOGLE-CONFERENCE:https://meet.google.com/abc-
             defg-hij
            BEGIN:VALARM
            ACTION:DISPLAY
            TRIGGER:-PT15M
            SUMMARY:Reminder
            STATUS:CANCELLED
            END:VALARM
            END:VEVENT
            END:VCALENDAR
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 8, 10), Utc(1, 8, 12));

		Assert.Equal(new[]
		{
			new CalendarEvent("Design, research; Room 2", Utc(1, 8, 9, 30), Utc(1, 8, 10, 30),
				false, "https://meet.google.com/abc-defg-hij"),
			new CalendarEvent("(no title)", Utc(1, 8, 11, 45), Utc(1, 8, 12, 45),
				false, "https://us02web.zoom.us/j/81234567890")
		}, events);
	}

	[Fact]
	public void Parse_CombinesExclusionsWithMovedAndCancelledInstancesByUidAndInstant()
	{
		const string ics = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:standup@example.com
            DTSTART;TZID=America/New_York:20240101T090000
            DTEND;TZID=America/New_York:20240101T091500
            SUMMARY:Standup
            RRULE:FREQ=DAILY;COUNT=7
            EXDATE;TZID=America/New_York:20240102T090000,invalid, 20240103T090000
            EXDATE:20240105T140000Z
            END:VEVENT
            BEGIN:VEVENT
            UID:standup@example.com
            RECURRENCE-ID:20240104T140000Z
            STATUS:cancelled
            END:VEVENT
            BEGIN:VEVENT
            UID:standup@example.com
            RECURRENCE-ID:20240106T140000Z
            DTSTART:20240106T163000Z
            SUMMARY:Moved standup
            RRULE:FREQ=DAILY;COUNT=3
            END:VEVENT
            BEGIN:VEVENT
            UID:Standup@example.com
            DTSTART:20240104T140000Z
            SUMMARY:Other team
            RRULE:FREQ=DAILY;COUNT=1
            END:VEVENT
            END:VCALENDAR
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 1), Utc(1, 12));

		Assert.Equal(new[]
		{
			("Standup", Utc(1, 1, 14)),
			("Other team", Utc(1, 4, 14)),
			("Moved standup", Utc(1, 6, 16, 30)),
			("Standup", Utc(1, 7, 14))
		}, events.Select(item => (item.Title, item.Start)));
	}

	[Fact]
	public void Parse_CountIncludesEarlierWeeksWhenWindowStartsMidSeries()
	{
		const string ics = """
            BEGIN:VEVENT
            DTSTART:20240101T093000Z
            SUMMARY:Planning
            RRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=3
            END:VEVENT
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 15, 10), Utc(3, 1));

		Assert.Equal(new[] { Utc(1, 15, 9, 30), Utc(1, 29, 9, 30) }, events.Select(item => item.Start));
	}

	[Fact]
	public void Parse_WeeklyRuleUsesSelectedDaysInActiveWeeksThroughInclusiveUntil()
	{
		const string ics = """
            BEGIN:VEVENT
            DTSTART:20240101T090000Z
            RRULE:freq=weekly;INTERVAL=2;BYDAY=mo,WE;UNTIL=20240117T090000Z
            END:VEVENT
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 1), Utc(2, 1));

		Assert.Equal(new[] { Utc(1, 1, 9), Utc(1, 3, 9), Utc(1, 15, 9), Utc(1, 17, 9) },
			events.Select(item => item.Start));
	}

	[Theory]
	[InlineData("DAILY;BYDAY=MO,TU,WE,TH,FR;COUNT=3", 5, 8, 9)]
	[InlineData("DAILY;INTERVAL=2;BYDAY=MO,WE,FR;COUNT=3", 5, 15, 17)]
	[InlineData("WEEKLY;INTERVAL=2;BYDAY=MO,FR;WKST=MO;COUNT=4", 5, 15, 19, 29)]
	[InlineData("WEEKLY;INTERVAL=2;BYDAY=MO,FR;COUNT=4", 5, 15, 19, 29)]
	public void Parse_FiltersCandidatesBeforeCountingFromPartialFirstWeek(string rule, params int[] days)
	{
		string ics = $"BEGIN:VEVENT\nDTSTART:20240105T090000Z\nRRULE:FREQ={rule}\nEND:VEVENT";
		var events = IcsCalendarParser.Parse(ics, Utc(1, 1), Utc(2, 10));
		Assert.Equal(days.Select(day => Utc(1, day, 9)), events.Select(item => item.Start));
	}

	[Fact]
	public void Parse_SundayWeeksAcrossYearBoundaryCountExclusionsAndOverrides()
	{
		const string ics = """
			BEGIN:VEVENT
			UID:biweekly
			DTSTART:20231229T090000Z
			RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=SU,FR;WKST=SU;COUNT=5
			EXDATE:20240112T090000Z
			END:VEVENT
			BEGIN:VEVENT
			UID:biweekly
			RECURRENCE-ID:20240121T090000Z
			STATUS:CANCELLED
			END:VEVENT
			""";
		var events = IcsCalendarParser.Parse(ics, Utc(1, 1).AddDays(-5), Utc(2, 20));
		Assert.Equal(new[] { Utc(1, 1, 9).AddDays(-3), Utc(1, 7, 9), Utc(1, 26, 9) }, events.Select(item => item.Start));
	}

	[Fact]
	public void Parse_UnboundedSeriesUsesLocalWeekdayAndRetainsWeekAlignmentAfterSkippingYears()
	{
		const string ics = """
			BEGIN:VEVENT
			DTSTART;TZID=America/New_York:19680105T230000
			RRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,FR;WKST=MO
			END:VEVENT
			""";
		var events = IcsCalendarParser.Parse(ics, Utc(1, 1), Utc(2, 1));
		Assert.Equal(new[] { Utc(1, 2, 4), Utc(1, 6, 4), Utc(1, 16, 4), Utc(1, 20, 4), Utc(1, 30, 4) },
			events.Select(item => item.Start));
	}

	[Theory]
	[InlineData("DTEND;TZID=America/New_York:20240309T033000")]
	[InlineData("DTEND:20240309T083000Z")]
	public void Parse_SpringTransitionKeepsElapsedDurationForExplicitEnd(string endProperty)
	{
		string ics = $"""
            BEGIN:VEVENT
            DTSTART;TZID=America/New_York:20240309T013000
            {endProperty}
            RRULE:FREQ=DAILY;COUNT=3
            END:VEVENT
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(3, 9), Utc(3, 12));

		Assert.Equal(new[] { Utc(3, 9, 6, 30), Utc(3, 10, 6, 30), Utc(3, 11, 5, 30) },
			events.Select(item => item.Start));
		Assert.Equal(new[] { Utc(3, 9, 8, 30), Utc(3, 10, 8, 30), Utc(3, 11, 7, 30) },
			events.Select(item => item.End));
	}

	[Fact]
	public void Parse_GapOccurrenceWithExplicitEndKeepsOneHourAndRestoresStartTime()
	{
		const string ics = """
			BEGIN:VEVENT
			DTSTART;TZID=America/New_York:20240309T023000
			DTEND;TZID=America/New_York:20240309T033000
			RRULE:FREQ=DAILY;COUNT=3
			END:VEVENT
			""";
		var events = IcsCalendarParser.Parse(ics, Utc(3, 9), Utc(3, 12));
		Assert.Equal(new[] { Utc(3, 9, 7, 30), Utc(3, 10, 7, 30), Utc(3, 11, 6, 30) }, events.Select(item => item.Start));
		Assert.All(events, item => Assert.Equal(TimeSpan.FromHours(1), item.End - item.Start));
	}

	[Theory]
	[InlineData("P1D", 23)]
	[InlineData("PT24H", 24)]
	[InlineData("P1DT1H30M", 24.5)]
	[InlineData("P1W", 167)]
	[InlineData("invalid", 1)]
	[InlineData("P999999999D", 1)]
	public void Parse_NominalDurationAppliesCalendarDaysThenElapsedTime(string duration, double hours)
	{
		string ics = $"BEGIN:VEVENT\nDTSTART;TZID=America/New_York:20240309T090000\nDURATION:{duration}\nRRULE:FREQ=DAILY;COUNT=2\nEND:VEVENT";
		var events = IcsCalendarParser.Parse(ics, Utc(3, 9), Utc(3, 12));
		Assert.Equal(2, events.Count);
		Assert.Equal(TimeSpan.FromHours(hours), events[0].End - events[0].Start);
		Assert.Equal(TimeSpan.FromHours(duration.StartsWith("P1", StringComparison.Ordinal) ? hours + 1 : hours),
			events[1].End - events[1].Start);
	}

	[Fact]
	public void Parse_OldUnboundedSeriesIncludesOvernightOverlapAndLimitsResults()
	{
		const string ics = """
            BEGIN:VEVENT
            DTSTART:19500101T233000Z
            DTEND:19500102T023000Z
            RRULE:FREQ=DAILY
            END:VEVENT
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 2), Utc(1, 2).AddYears(2));

		Assert.Equal(400, events.Count);
		Assert.Equal(Utc(1, 1, 23, 30), events[0].Start);
		Assert.Equal(Utc(1, 2, 2, 30), events[0].End);
		Assert.Equal(events[0].Start.AddDays(399), events[^1].Start);
	}

	[Fact]
	public void Parse_RecoversAfterBadBlocksAndDefaultsMissingOrInvalidEnds()
	{
		const string ics = """
            BEGIN:VEVENT
            DTSTART:20240101T090000Z
            BEGIN:VEVENT
            DTSTART:20240230T090000Z
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20240102T090000Z
            RRULE:FREQ=MONTHLY
            END:VEVENT
            begin:vevent
            malformed line
            dtstart:20240103T090000Z
            DTEND:bad
            RRULE:FREQ=DAILY;INTERVAL=0;COUNT=2;UNTIL=bad
            end:vevent
            BEGIN:VEVENT
            DTSTART;VALUE=DATE:20240106
            SUMMARY:Day off
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20240107T090000Z
            """;

		var events = IcsCalendarParser.Parse(ics, Utc(1, 1), Utc(1, 9));

		var midnight = new DateTimeOffset(new DateTime(2024, 1, 6));
		Assert.Equal(new[]
		{
			new CalendarEvent("(no title)", Utc(1, 3, 9), Utc(1, 3, 10), false),
			new CalendarEvent("(no title)", Utc(1, 4, 9), Utc(1, 4, 10), false),
			new CalendarEvent("Day off", midnight, new DateTimeOffset(new DateTime(2024, 1, 7)), true)
		}, events);
	}

	[Theory]
	[InlineData("20240310T023000", "TZID=\"/vendor/America/New_York\"", 3, 10, 7)]
	[InlineData("20241103T013000", "TZID=America/New_York", 11, 3, 5)]
	[InlineData("20241006T021500", "TZID=Australia/Lord_Howe", 10, 5, 15, 45)]
	[InlineData("20241103T013000Z", "TZID=America/New_York;VALUE=DATE-TIME", 11, 3, 1)]
	public void TryParseDateTime_ResolvesZoneAndReturnsLocalOffset(
		string value, string parameters, int month, int day, int hourUtc, int minuteUtc = 30)
	{
		Assert.True(IcsCalendarParser.TryParseDateTime(value, parameters, out var instant, out bool allDay));

		Assert.False(allDay);
		Assert.True(instant.EqualsExact(Utc(month, day, hourUtc, minuteUtc).ToLocalTime()));
	}

	[Fact]
	public void TryParseDateTime_UnknownZoneUsesLocalTimeAndInvalidInputClearsOutputs()
	{
		Assert.True(IcsCalendarParser.TryParseDateTime("20240105T083000", "TZID=Unknown/Zone",
			out var instant, out bool allDay));
		Assert.Equal(new DateTimeOffset(new DateTime(2024, 1, 5, 8, 30, 0)), instant);
		Assert.False(allDay);

		Assert.False(IcsCalendarParser.TryParseDateTime("20240230", "VALUE=DATE", out instant, out allDay));
		Assert.Equal(default, instant);
		Assert.False(allDay);
	}

	private static DateTimeOffset Utc(int month, int day, int hour = 0, int minute = 0) =>
		new(2024, month, day, hour, minute, 0, TimeSpan.Zero);
}
