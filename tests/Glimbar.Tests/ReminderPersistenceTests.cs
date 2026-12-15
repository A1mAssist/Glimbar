using System.Text.Json;
using Glimbar.App;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Tests;

public sealed class ReminderPersistenceTests
{
	private static readonly DateTimeOffset Morning = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
	private static readonly TimeSpan TenMinutes = TimeSpan.FromMinutes(10);

	[Fact]
	public void FullStore_RepeatedSnoozesSurviveReloadWithoutLosingAnyOfSixteenRules()
	{
		var daily = new Reminder("daily", "Daily", Morning, ReminderRepeat.Daily);
		var others = Enumerable.Range(1, 15).Select(i => new Reminder($"once-{i}", "Once", Morning.AddMinutes(60 + i))).ToArray();
		var store = new ReminderStore();
		store.ReplaceAll([daily, .. others]);
		for (int i = 0; i < 3; i++)
		{
			DateTimeOffset now = Morning.AddMinutes(i * 10);
			Reminder fired = Assert.Single(store.TakeDue(now, TimeZoneInfo.Utc));
			Assert.Equal(daily.Id, fired.Id);
			Assert.Equal(now, fired.Due);
			Assert.NotNull(store.ScheduleAfter(fired, TenMinutes, now));
			store = Reload(store.Reminders);
			Assert.Equal(16, store.GetCount());
			Reminder next = Assert.IsType<Reminder>(store.NextReminder);
			Assert.Equal(daily.Id, next.Id);
			Assert.Equal(ReminderRepeat.Daily, next.Repeat);
			Assert.Equal(Morning.AddDays(1), next.Due);
			Assert.Equal(now + TenMinutes, next.SnoozedUntil);
			Assert.Equal(now + TenMinutes, next.EffectiveDue);
			Assert.Empty(store.TakeDue(now.AddMinutes(9)));
			Assert.Equal(others, store.Reminders.Skip(1));
		}
		Assert.Single(store.TakeDue(Morning.AddMinutes(30)));
		Assert.Equal(15, store.TakeDue(Morning.AddHours(2)).Count);
		Assert.Equal(daily.Id, Assert.Single(store.TakeDue(Morning.AddDays(1))).Id);
		Assert.Equal(Morning.AddDays(2), Assert.Single(store.Reminders).Due);
	}

	[Fact]
	public void LegacySettings_OverCapacityIsPreservedAndNewEntriesAreRejected()
	{
		var reminders = Enumerable.Range(0, 17).Select(i => new Reminder($"legacy-{i:D2}", "old", Morning.AddMinutes(i))).ToArray();
		var store = Reload(reminders);
		Assert.Equal(reminders, store.Reminders);
		Assert.Null(store.AddReminder("too soon", Morning.AddMinutes(-1)));
		var settings = new AppSettings { Reminders = store.Reminders };
		Assert.Same(settings, settings.WithAddedReminder(Reminder.Create("too late", Morning.AddDays(1))));
		Assert.Equal(reminders, settings.Reminders);
	}

	[Fact]
	public void QueuedAdditionBeforeOneOffSnooze_KeepsAcceptedEntryAndEveryExistingReminder()
	{
		var existing = Enumerable.Range(1, 15).Select(i => new Reminder($"old-{i}", "old", Morning.AddHours(i))).ToArray();
		var before = new AppSettings { Reminders = existing };
		var store = new ReminderStore();
		store.ReplaceAll(existing);
		var added = Reminder.Create("queued", Morning.AddDays(2));
		var fired = Reminder.Create("once", Morning);
		Assert.NotNull(store.ScheduleAfter(fired, TenMinutes, Morning));
		var snapshot = store.Reminders.ToArray();
		var latest = before.WithAddedReminder(added);
		var updated = latest.WithReminderSnapshot(before.Reminders, snapshot, out bool rejected);
		Assert.True(rejected);
		Assert.Equal(16, updated.Reminders.Count);
		Assert.Equal(existing.Append(added), updated.Reminders);
		Assert.DoesNotContain(updated.Reminders, item => item.Id == fired.Id);
		Assert.Equal(updated.Reminders, Reload(updated.Reminders).Reminders);

		var snoozedFirst = before.WithReminderSnapshot(before.Reminders, snapshot, out rejected);
		Assert.False(rejected);
		Assert.Same(snoozedFirst, snoozedFirst.WithAddedReminder(added));
		Assert.Equal(16, snoozedFirst.Reminders.Count);
		Assert.Equal(fired.Id, snoozedFirst.Reminders[0].Id);
	}

	[Fact]
	public void QueuedAdditionBeforeMixedSnooze_RecurringDoesNotNeedAFreeSlot()
	{
		var store = new ReminderStore();
		var daily = new Reminder("daily", "daily", Morning.AddDays(1), ReminderRepeat.Daily);
		store.AddReminder(daily);
		for (int i = 1; i <= 14; i++)
			store.AddReminder("later", Morning.AddHours(i));
		var before = new AppSettings { Reminders = store.Reminders.ToArray() };
		var added = Reminder.Create("queued", Morning.AddDays(2));
		var latest = before.WithAddedReminder(added);
		store.ScheduleAfter(Reminder.Create("expired", Morning), TenMinutes, Morning);
		store.ScheduleAfter(daily, TenMinutes, Morning);
		var updated = latest.WithReminderSnapshot(before.Reminders, store.Reminders.ToArray(), out bool rejected);
		Assert.True(rejected);
		Assert.Equal(16, updated.Reminders.Count);
		Assert.Equal(daily with { SnoozedUntil = Morning + TenMinutes }, updated.Reminders[0]);
		Assert.Equal(latest.Reminders.Select(item => item.Id).Order(), updated.Reminders.Select(item => item.Id).Order());
	}

	[Fact]
	public void SettingsAndIsland_AddAgainstLatestSnapshotAndRetainConcurrentEditWhenDailyFires()
	{
		var store = new ReminderStore();
		store.AddReminder("Daily", Morning, ReminderRepeat.Daily);
		for (int i = 1; i <= 14; i++)
			store.AddReminder("Other", Morning.AddMinutes(i));
		var before = new AppSettings { Reminders = store.Reminders.ToArray() };
		var added = Reminder.Create("Queued", Morning.AddHours(2));
		var latest = before.WithAddedReminder(added);
		Assert.Same(latest, latest.WithAddedReminder(Reminder.Create("Rejected", Morning.AddMinutes(-1))));
		var fired = Assert.Single(store.TakeDue(Morning, TimeZoneInfo.Utc));
		var updated = latest.WithReminderSnapshot(before.Reminders, store.Reminders.ToArray(), out bool rejected);
		Assert.False(rejected);
		Assert.Equal(16, updated.Reminders.Count);
		Assert.Contains(added, updated.Reminders);
		Assert.Equal(Morning.AddDays(1), updated.Reminders.Single(item => item.Id == fired.Id).Due);
		Assert.Equal(Morning, before.Reminders[0].Due);
	}

	[Fact]
	public void LegacyDailyReminder_RestoresOriginalClockAfterSpringGapAndRestart()
	{
		var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
		var settings = Assert.IsType<AppSettings>(AppSettings.ParseStoredJson("""
			{"Reminders":[{"Id":"legacy","Text":"Wake","Due":"2024-03-09T02:30:00-05:00","Repeat":"Daily"}]}
			"""));
		var store = new ReminderStore();
		store.ReplaceAll(settings.Reminders);
		Assert.Single(store.TakeDue(settings.Reminders[0].Due, zone));
		var gap = new DateTimeOffset(2024, 3, 10, 3, 30, 0, TimeSpan.FromHours(-4));
		Assert.True(gap.EqualsExact(store.NextReminder!.Due));
		store = Reload(store.Reminders);
		Assert.Equal(new TimeOnly(2, 30), store.NextReminder!.RepeatAtLocalTime);
		Assert.Equal(zone.Id, store.NextReminder.TimeZoneId);
		Assert.Single(store.TakeDue(gap));
		var restored = new DateTimeOffset(2024, 3, 11, 2, 30, 0, TimeSpan.FromHours(-4));
		Assert.True(restored.EqualsExact(store.NextReminder.Due));
	}

	[Fact]
	public void EditorReminder_InitialSelectionInsideGapPersistsThroughSettingsAndSnooze()
	{
		var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
		var wall = new DateTime(2024, 3, 10, 2, 30, 0);
		var reminder = Reminder.Create("Call", ReminderStore.ToDateTimeOffset(wall, zone), ReminderRepeat.Daily) with
		{
			RepeatAtLocalTime = TimeOnly.FromDateTime(wall),
			TimeZoneId = zone.Id
		};
		var settings = new AppSettings().WithAddedReminder(reminder);
		var store = Reload(settings.Reminders);
		var fired = Assert.Single(store.TakeDue(reminder.Due));
		store.ScheduleAfter(fired, TenMinutes, reminder.Due);
		store = Reload(store.Reminders);
		Assert.Single(store.TakeDue(reminder.Due + TenMinutes));
		Assert.Equal(new DateTimeOffset(2024, 3, 11, 6, 30, 0, TimeSpan.Zero), store.NextReminder!.EffectiveDue);
	}

	private static ReminderStore Reload(IReadOnlyList<Reminder> reminders)
	{
		var settings = new AppSettings { Reminders = reminders };
		string json = JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings);
		Assert.DoesNotContain("EffectiveDue", json);
		var loaded = Assert.IsType<AppSettings>(AppSettings.ParseStoredJson(json));
		var store = new ReminderStore();
		store.ReplaceAll(loaded.Reminders);
		return store;
	}
}
