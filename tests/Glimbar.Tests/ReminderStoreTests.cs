using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Tests;

public sealed class ReminderStoreTests
{
	private static readonly DateTimeOffset Now = new(2026, 12, 14, 8, 30, 0, TimeSpan.Zero);
	private static readonly TimeSpan Snooze = TimeSpan.FromMinutes(10);

	[Fact]
	public void AddReminder_RejectsEarlierEqualAndLaterAtCapacityAndCopiesSelfReplacement()
	{
		var store = new ReminderStore();
		for (int i = 0; i < ReminderStore.MaxReminders; i++)
			Assert.NotNull(store.AddReminder(new Reminder($"id-{i:D2}", " test ", Now)));
		var original = store.Reminders.ToArray();
		Assert.All(original, item => Assert.Equal("test", item.Text));
		Assert.Null(store.AddReminder("earlier", Now.AddHours(-1)));
		Assert.Null(store.AddReminder("same", Now));
		Assert.Null(store.AddReminder("later", Now.AddHours(1)));
		Assert.Null(store.ScheduleAfter(new Reminder("expired", "old", Now), Snooze, Now));
		store.ReplaceAll(store.Reminders);
		Assert.Equal(original, store.Reminders);
		store.ReplaceAll(store.Reminders.Reverse());
		Assert.Equal(original, store.TakeDue(Now));
		Assert.Empty(store.Reminders);
	}

	[Fact]
	public void TakeDue_EqualTimesFireAllAndRepeatedSnoozeKeepsTheSameIds()
	{
		var store = new ReminderStore();
		store.AddReminder(new Reminder("b", "daily", Now, ReminderRepeat.Daily));
		store.AddReminder(new Reminder("a", "once", Now));
		var fired = store.TakeDue(Now, TimeZoneInfo.Utc);
		Assert.Equal(new[] { "a", "b" }, fired.Select(item => item.Id));
		foreach (var item in fired)
		{
			Assert.NotNull(store.ScheduleAfter(item, Snooze, Now));
			Assert.NotNull(store.ScheduleAfter(item, Snooze, Now.AddMinutes(1)));
		}
		Assert.Equal(2, store.GetCount());
		Assert.Empty(store.TakeDue(Now + Snooze));
		var repeated = store.TakeDue(Now.AddMinutes(11));
		Assert.Equal(new[] { "a", "b" }, repeated.Select(item => item.Id));
		Assert.All(repeated, item => Assert.Equal(Now.AddMinutes(11), item.Due));
		Assert.Equal(Now.AddDays(1), Assert.Single(store.Reminders).Due);
	}

	[Fact]
	public void TakeDue_RegularOccurrenceBeforeSnoozeKeepsTheLaterSnoozeAndCoalescesTies()
	{
		var store = new ReminderStore();
		var daily = new Reminder("daily", "daily", Now, ReminderRepeat.Daily);
		store.ReplaceAll([daily with { SnoozedUntil = Now + Snooze }]);
		Assert.Equal(Now, store.NextReminder!.EffectiveDue);
		Assert.Equal(Now, Assert.Single(store.TakeDue(Now, TimeZoneInfo.Utc)).Due);
		Assert.Equal(Now + Snooze, store.NextReminder.EffectiveDue);
		Assert.Equal(Now + Snooze, Assert.Single(store.TakeDue(Now + Snooze)).Due);
		Assert.Equal(Now.AddDays(1), store.NextReminder.EffectiveDue);
		store.ScheduleAfter(daily, TimeSpan.FromDays(1), Now);
		Assert.Single(store.TakeDue(Now.AddDays(1)));
		Assert.Empty(store.TakeDue(Now.AddDays(1)));
		Assert.Equal(Now.AddDays(2), store.NextReminder.EffectiveDue);
		Assert.Null(store.NextReminder.SnoozedUntil);
	}

	[Fact]
	public void RemoveById_CompletingPendingSnoozeLeavesNextWeekInPlace()
	{
		var store = new ReminderStore();
		var added = Assert.IsType<Reminder>(store.AddReminder(new Reminder("", "weekly", Now, ReminderRepeat.Weekly)));
		Assert.NotEmpty(added.Id);
		var fired = Assert.Single(store.TakeDue(Now, TimeZoneInfo.Utc));
		store.ScheduleAfter(fired, Snooze, Now);
		Assert.True(store.RemoveById(added.Id));
		Assert.Equal(Now.AddDays(7), Assert.Single(store.Reminders).EffectiveDue);
		Assert.True(store.RemoveById(added.Id));
		Assert.Empty(store.Reminders);
	}

	[Theory]
	[InlineData(ReminderRepeat.Daily, 0, 1)]
	[InlineData(ReminderRepeat.Daily, 3650, 3651)]
	[InlineData(ReminderRepeat.Weekly, 6, 7)]
	[InlineData(ReminderRepeat.Weekly, 7, 14)]
	[InlineData(ReminderRepeat.Weekdays, 4, 7)]
	[InlineData(ReminderRepeat.Weekdays, 6, 7)]
	public void AdvanceOccurrence_UsesFirstFutureCalendarSlot(ReminderRepeat repeat, int daysLate, int expectedDay)
	{
		Assert.Equal(Now.AddDays(expectedDay), ReminderStore.AdvanceOccurrence(Now, repeat, Now.AddDays(daysLate), TimeZoneInfo.Utc));
	}

	[Fact]
	public void AdvanceOccurrence_LateWakeBeforeTodaysSlotStillFiresToday()
	{
		var before = Now.AddDays(30).AddMinutes(-1);
		Assert.Equal(Now.AddDays(30), ReminderStore.AdvanceOccurrence(Now, ReminderRepeat.Daily, before, TimeZoneInfo.Utc));
	}

	[Theory]
	[InlineData("America/New_York", 2024, 11, 3, 1, 30, 1, 30, -240)]
	[InlineData("Australia/Lord_Howe", 2024, 10, 6, 2, 15, 2, 45, 660)]
	public void ToDateTimeOffset_UsesFirstOverlapAndActualGapSize(string id, int year, int month, int day,
		int hour, int minute, int expectedHour, int expectedMinute, int offsetMinutes)
	{
		var zone = TimeZoneInfo.FindSystemTimeZoneById(id);
		var actual = ReminderStore.ToDateTimeOffset(new DateTime(year, month, day, hour, minute, 0), zone);
		var expected = new DateTimeOffset(year, month, day, expectedHour, expectedMinute, 0, TimeSpan.FromMinutes(offsetMinutes));
		Assert.True(expected.EqualsExact(actual));
	}

	[Theory]
	[InlineData("in 2d call")]
	[InlineData("5 security review")]
	[InlineData("5 minivan service")]
	[InlineData("in 5 hoursglass")]
	[InlineData("5morrow call")]
	[InlineData("24:15 call")]
	[InlineData("0m call")]
	[InlineData("2147483647h call")]
	[InlineData("99999999999999s call")]
	public void ParseReminder_UnclearTimePreservesEntireTitleForConfirmation(string input)
	{
		var reminder = Assert.IsType<Reminder>(ReminderStore.ParseReminder($"  {input}  ", Now, "en", out bool confirm, TimeZoneInfo.Utc));
		Assert.True(confirm);
		Assert.Equal(input, reminder.Text);
		Assert.Equal(Now.AddHours(1), reminder.Due);
	}

	[Theory]
	[InlineData("5m", 300, "Reminder")]
	[InlineData("5 minutes", 300, "Reminder")]
	[InlineData("5 minutes security review", 300, "security review")]
	[InlineData("5 MIN\treview", 300, "review")]
	[InlineData("in 5s call", 5, "call")]
	[InlineData("in 7 seconds call", 7, "call")]
	[InlineData("2h stand-up", 7200, "stand-up")]
	[InlineData("2 hours stand-up", 7200, "stand-up")]
	[InlineData("in person", 3600, "in person")]
	[InlineData("buy milk", 3600, "buy milk")]
	public void ParseReminder_UsesExactDurationUnitsOrPlainTitle(string input, int seconds, string title)
	{
		var reminder = Assert.IsType<Reminder>(ReminderStore.ParseReminder(input, Now, "en", out bool confirm, TimeZoneInfo.Utc));
		Assert.False(confirm);
		Assert.Equal(title, reminder.Text);
		Assert.Equal(Now.AddSeconds(seconds), reminder.Due);
	}

	[Theory]
	[InlineData("en", "tomorrow 10:00", "Reminder")]
	[InlineData("zh-Hans", "明天 10:00", "Reminder")]
	[InlineData("zh-Hans", "明天10:00 交稿", "交稿")]
	[InlineData("zh-Hans", "明天 10:00 交稿", "交稿")]
	[InlineData("zh-Hans", "Tomorrow 10:00 call mum", "call mum")]
	public void ParseReminder_RecognizesTomorrowForSupportedLanguages(string language, string input, string expectedText)
	{
		Reminder reminder = Assert.IsType<Reminder>(ReminderStore.ParseReminder(input, Now, language, TimeZoneInfo.Utc));

		Assert.Equal(expectedText, reminder.Text);
		Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), reminder.Due);
	}

	[Theory]
	[InlineData("de", "morgen 10:00")]
	[InlineData("zh-Hant", "明天 10:00")]
	public void ParseReminder_DoesNotRecognizeRemovedLanguageAliases(string language, string input)
	{
		Reminder reminder = Assert.IsType<Reminder>(ReminderStore.ParseReminder(input, Now, language, TimeZoneInfo.Utc));

		Assert.Equal(input, reminder.Text);
		Assert.Equal(Now.AddHours(1), reminder.Due);
	}
}
