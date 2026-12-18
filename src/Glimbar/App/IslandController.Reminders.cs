using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void SetRemindersExpanded(bool expanded)
	{
		_remindersExpanded = expanded;
		ApplyReminderLayout();
	}

	private void ApplyReminderLayout()
	{
		int columnCount = (_remindersExpanded ? 2 : global::Glimbar.Core.Widgets.Data.WidgetArrangementBuilder.GetColumnCountForList(GetEnabledWidgetTiles(_settings)));
		ForEachCardPanel((CardPanelController panel) =>
		{
			panel.UpdateWidgetColumnCount(columnCount);
		});
	}

	private void AddReminder(Reminder reminder, bool expand = true)
	{
		QueueSettingsEdit(current =>
		{
			AppSettings updated = current.WithAddedReminder(reminder);
			if (ReferenceEquals(current, updated))
				ShowReminderListFull();
			else if (expand)
				SetRemindersExpanded(true);
			return updated;
		});
	}

	private void ShowReminderListFull() => ShowNotification(GlimbarLocalization.Translate("Reminders"),
		GlimbarLocalization.Translate(IslandWindowHost.ReminderListFullMessage), glyph: NoticeGlyph.Warning);

	private void ShowNewReminderInput(string initialText = "")
	{
		if (_reminderStore.IsFull)
		{
			ShowReminderListFull();
			return;
		}
		IslandWindowHost.ShowReminderEditor(_settings, reminder => AddReminder(reminder, expand: false), initialText,
			() => PostToMainThread(() => SetRemindersExpanded(false)));
	}

	private void AddQuickReminder(int minutes)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		DateTimeOffset dateTimeOffset = ((minutes < 0) ? global::Glimbar.Core.Widgets.Data.ReminderStore.NextMorning(now, 9, TimeZoneInfo.Local) : now.AddMinutes(minutes));
		AddReminder(Reminder.Create(GlimbarLocalization.Translate("Reminder"), dateTimeOffset));
	}

	private void PersistReminders()
	{
		var previous = _settings.Reminders;
		var snapshot = _reminderStore.Reminders.ToArray();
		QueueSettingsEdit(current =>
		{
			var updated = current.WithReminderSnapshot(previous, snapshot, out bool snoozeRejected);
			if (snoozeRejected)
				ShowReminderListFull();
			return updated;
		});
	}

	private void ScheduleNextReminder()
	{
		_reminderTimer?.Dispose();
		_reminderTimer = null;
		Reminder? nextReminder = _reminderStore.NextReminder;
		if (nextReminder is not null)
		{
			double totalMilliseconds = (nextReminder.EffectiveDue - DateTimeOffset.Now).TotalMilliseconds;
			_reminderTimer = new Timer(delegate
			{
				// A long wait is capped. Re-arm on the main thread if this wake-up was early.
				PostToMainThread(() =>
				{
					if (_reminderStore.NextReminder?.EffectiveDue > DateTimeOffset.Now)
						ScheduleNextReminder();
				});
			}, null, (long)Math.Clamp(Math.Ceiling(totalMilliseconds), 250.0, 900000.0), -1L);
		}
	}

	private void TickReminders(double nowSeconds)
	{
		UpdateReminderHud(nowSeconds);
		bool panelOpen = false;
		if (_remindersExpanded)
		{
			foreach (IslandWindow islandWindow in _islandWindows)
			{
				if (islandWindow.PanelController.Mode == IslandMode.Expanded || islandWindow.PanelController.IsFadingOutPanel)
				{
					panelOpen = true;
					break;
				}
			}
		}
		if (_remindersExpanded && !panelOpen)
		{
			SetRemindersExpanded(false);
		}
		if (_reminderStore.NextReminder is null) return;
		IReadOnlyList<Reminder> dueReminders = _reminderStore.TakeDue(DateTimeOffset.Now);
		if (dueReminders.Count == 0)
		{
			return;
		}
		PersistReminders();
		ScheduleNextReminder();
		foreach (Reminder reminder in dueReminders)
		{
			_noticeQueue.Enqueue(new NotificationItem(0u, GlimbarLocalization.Translate("Reminder"), "", GlimbarLocalization.Translate("Reminder"), reminder.Text, null, NoticeGlyph.Reminder, null, "", ""));
		}
		IReadOnlyList<Reminder> previousReminders = _reminderHudReminders;
		int writeIndex = 0;
		Reminder[] combinedReminders = new Reminder[previousReminders.Count + dueReminders.Count];
		foreach (Reminder existingReminder in previousReminders)
		{
			combinedReminders[writeIndex] = existingReminder;
			writeIndex++;
		}
		foreach (Reminder dueReminder in dueReminders)
		{
			combinedReminders[writeIndex] = dueReminder;
			writeIndex++;
		}
		_reminderHudReminders = Array.AsReadOnly<Reminder>(combinedReminders);
		_reminderDismissAt = nowSeconds + 120.0;
		_reminderRevealUntil = nowSeconds + (double)SettingValueCoercion.CoerceScale(12f, _settings.LongerNotices);
		_hiddenByUser = false;
		ForEachCardPanel((CardPanelController panel) =>
		{
			panel.SetForceSlim(false);
		});
		ShowReminderHud(nowSeconds);
		AlarmSoundPlayer.PlayAlarm(_settings.ReminderSound);
		_redraw.Request();
	}

	private void ShowReminderHud(double nowSeconds)
	{
		IReadOnlyList<Reminder> hudReminders = _reminderHudReminders;
		if (hudReminders.Count == 0)
		{
			return;
		}
		string title = ((hudReminders.Count == 1) ? hudReminders[0].Text : GlimbarLocalization.TranslateFormat("{0} reminders", hudReminders.Count));
		string subtitle = ((hudReminders.Count == 1) ? FormatReminderTime(hudReminders[0]) : string.Join(" · ", hudReminders.Select((Reminder reminder) => reminder.Text)));
		foreach (IslandWindow window in _islandWindows)
		{
			window.Renderer.ReminderSubtitle = subtitle;
		}
		ShowHud(HudKind.Reminder, (float)Math.Max(1.0, _reminderDismissAt - nowSeconds), title);
	}

	private static string FormatReminderTime(Reminder reminder)
	{
		string text = global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(reminder.Due.ToLocalTime());
		return reminder.Repeat switch
		{
			ReminderRepeat.Daily => GlimbarLocalization.TranslateFormat("{0} · again tomorrow", text),
			ReminderRepeat.Weekdays => GlimbarLocalization.TranslateFormat("{0} · again next weekday", text),
			ReminderRepeat.Weekly => GlimbarLocalization.TranslateFormat("{0} · again next week", text),
			_ => GlimbarLocalization.TranslateFormat("Reminder · {0}", text),
		};
	}

	private void UpdateReminderHud(double nowSeconds)
	{
		if (_reminderHudReminders.Count == 0)
		{
			return;
		}
		if (nowSeconds >= _reminderDismissAt)
		{
			_reminderHudReminders = Array.Empty<Reminder>();
			if (_hudKind == HudKind.Reminder)
			{
				_hudVisibleUntil = -1.0;
			}
			AlarmSoundPlayer.StopPlayback();
			_redraw.Request();
		}
		else if (_hudKind != HudKind.Reminder && _hudVisibleUntil <= nowSeconds && Volatile.Read(in _hudRequest) is null)
		{
			ShowReminderHud(nowSeconds);
		}
	}

	private void DismissReminderHud(bool snooze)
	{
		IReadOnlyList<Reminder> readOnlyList = _reminderHudReminders;
		_reminderHudReminders = Array.Empty<Reminder>();
		AlarmSoundPlayer.StopPlayback();
		if (snooze && readOnlyList.Count > 0)
		{
			DateTimeOffset now = DateTimeOffset.Now;
			bool full = false;
			foreach (Reminder item in readOnlyList)
			{
				if (_reminderStore.ScheduleAfter(item, ReminderSnoozeDuration, now) is null)
					full = true;
			}
			if (full)
				ShowReminderListFull();
			PersistReminders();
			ScheduleNextReminder();
		}
		_reminderDismissAt = -1.0;
		_reminderRevealUntil = -1.0;
		if (_hudKind == HudKind.Reminder)
		{
			_hudVisibleUntil = -1.0;
		}
		_redraw.Request();
		InvalidateIsland();
	}
}
