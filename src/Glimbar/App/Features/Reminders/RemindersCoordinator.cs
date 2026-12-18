using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Reminders;

internal sealed class RemindersCoordinator : IDisposable
{
	private static readonly TimeSpan ReminderSnoozeDuration = TimeSpan.FromMinutes(10L);

	private readonly Func<AppSettings> _settings;
	private readonly Func<AppSettings, IReadOnlyList<WidgetTiles>> _getEnabledWidgetTiles;
	private readonly Action<int> _updateWidgetColumnCount;
	private readonly Action<Func<AppSettings, AppSettings>> _queueSettingsEdit;
	private readonly Action<Action> _post;
	private readonly Action<string, string, NoticeGlyph> _notify;
	private readonly Action<NotificationItem> _enqueueNotice;
	private readonly Action<float, string> _showHud;
	private readonly Func<double, bool> _canShowReminderHud;
	private readonly Action _clearReminderHudVisibility;
	private readonly Action<string> _setReminderSubtitle;
	private readonly Action _requestRedraw;
	private readonly Action _invalidateIsland;
	private readonly Action _clearHiddenByUser;
	private readonly Action _resetCardPanels;
	private readonly Func<bool> _isPanelOpen;
	private readonly Action<AppSettings, Action<Reminder>, string, Action?> _showReminderEditor;

	private readonly ReminderStore _reminderStore = new ReminderStore();

	private bool _remindersExpanded;

	private Timer? _reminderTimer;

	private double _reminderDismissAt = -1.0;

	private double _reminderRevealUntil = -1.0;

	private IReadOnlyList<Reminder> _reminderHudReminders = Array.Empty<Reminder>();

	private IReadOnlyList<Reminder> _panelReminders = Array.Empty<Reminder>();

	internal RemindersCoordinator(
		Func<AppSettings> settings,
		Func<AppSettings, IReadOnlyList<WidgetTiles>> getEnabledWidgetTiles,
		Action<int> updateWidgetColumnCount,
		Action<Func<AppSettings, AppSettings>> queueSettingsEdit,
		Action<Action> post,
		Action<string, string, NoticeGlyph> notify,
		Action<NotificationItem> enqueueNotice,
		Action<float, string> showHud,
		Func<double, bool> canShowReminderHud,
		Action clearReminderHudVisibility,
		Action<string> setReminderSubtitle,
		Action requestRedraw,
		Action invalidateIsland,
		Action clearHiddenByUser,
		Action resetCardPanels,
		Func<bool> isPanelOpen,
		Action<AppSettings, Action<Reminder>, string, Action?> showReminderEditor)
	{
		_settings = settings;
		_getEnabledWidgetTiles = getEnabledWidgetTiles;
		_updateWidgetColumnCount = updateWidgetColumnCount;
		_queueSettingsEdit = queueSettingsEdit;
		_post = post;
		_notify = notify;
		_enqueueNotice = enqueueNotice;
		_showHud = showHud;
		_canShowReminderHud = canShowReminderHud;
		_clearReminderHudVisibility = clearReminderHudVisibility;
		_setReminderSubtitle = setReminderSubtitle;
		_requestRedraw = requestRedraw;
		_invalidateIsland = invalidateIsland;
		_clearHiddenByUser = clearHiddenByUser;
		_resetCardPanels = resetCardPanels;
		_isPanelOpen = isPanelOpen;
		_showReminderEditor = showReminderEditor;
	}

	internal int WidgetColumnCount => _remindersExpanded ? 2 : WidgetArrangementBuilder.GetColumnCountForList(_getEnabledWidgetTiles(_settings()));

	internal void ApplyLayout() => _updateWidgetColumnCount(WidgetColumnCount);

	internal bool IsRevealingAt(double nowSeconds) => nowSeconds < Math.Min(_reminderDismissAt, _reminderRevealUntil);

	internal AppSettings AddToSettings(AppSettings current, Reminder reminder) => current.WithAddedReminder(reminder);

	internal void ShowReminderEditor(AppSettings settings, Action<Reminder> onSave, string initialText = "", Action? onClosed = null) =>
		_showReminderEditor(settings, onSave, initialText, onClosed);

	internal void ShowNewReminderInput(string initialText = "")
	{
		if (_reminderStore.IsFull)
		{
			ShowReminderListFull();
			return;
		}
		_showReminderEditor(_settings(), reminder => AddReminder(reminder, expand: false), initialText,
			() => _post(() => SetRemindersExpanded(false)));
	}

	internal void AddReminder(Reminder reminder, bool expand = true)
	{
		_queueSettingsEdit(current =>
		{
			AppSettings updated = AddToSettings(current, reminder);
			if (ReferenceEquals(current, updated))
				ShowReminderListFull();
			else if (expand)
				SetRemindersExpanded(true);
			return updated;
		});
	}

	internal void ApplySettings(AppSettings settings)
	{
		if (!settings.Reminders.SequenceEqual(_reminderStore.Reminders))
		{
			_reminderStore.ReplaceAll(settings.Reminders);
			ScheduleNextReminder();
		}
	}

	internal RemindersState GetPanelState(DateTimeOffset now)
	{
		_panelReminders = SnapshotItems(_reminderStore.Reminders, _panelReminders);
		return new RemindersState(_panelReminders, _remindersExpanded, now);
	}

	internal void HandleClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.RemindersOpen:
			case IslandHit.RemindersClose:
				SetRemindersExpanded(hit.Kind == IslandHit.RemindersOpen);
				break;
			case IslandHit.ReminderAdd:
				AddQuickReminder(IslandRenderer.QuickReminderMinutes[hit.Index]);
				break;
			case IslandHit.ReminderNew:
				ShowNewReminderInput("");
				break;
			case IslandHit.ReminderSnooze:
			case IslandHit.ReminderDismiss:
				DismissReminderHud(snooze: hit.Kind == IslandHit.ReminderSnooze);
				break;
			case IslandHit.ReminderDone:
				CompletePanelReminder(hit.Index);
				break;
		}
	}

	internal void Tick(double nowSeconds)
	{
		UpdateReminderHud(nowSeconds);
		if (_remindersExpanded && !_isPanelOpen())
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
			_enqueueNotice(new NotificationItem(0u, GlimbarLocalization.Translate("Reminder"), "", GlimbarLocalization.Translate("Reminder"), reminder.Text, null, NoticeGlyph.Reminder, null, "", ""));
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
		_reminderRevealUntil = nowSeconds + (double)SettingValueCoercion.CoerceScale(12f, _settings().LongerNotices);
		_clearHiddenByUser();
		_resetCardPanels();
		ShowReminderHud(nowSeconds);
		AlarmSoundPlayer.PlayAlarm(_settings().ReminderSound);
		_requestRedraw();
	}

	public void Dispose()
	{
		_reminderTimer?.Dispose();
		_reminderTimer = null;
	}

	private void SetRemindersExpanded(bool expanded)
	{
		_remindersExpanded = expanded;
		ApplyLayout();
	}

	private void AddQuickReminder(int minutes)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		DateTimeOffset dateTimeOffset = ((minutes < 0) ? ReminderStore.NextMorning(now, 9, TimeZoneInfo.Local) : now.AddMinutes(minutes));
		AddReminder(Reminder.Create(GlimbarLocalization.Translate("Reminder"), dateTimeOffset));
	}

	private void CompletePanelReminder(int index)
	{
		if (index < 0 || index >= _panelReminders.Count || !_reminderStore.RemoveById(_panelReminders[index].Id))
			return;

		PersistReminders();
		ScheduleNextReminder();
	}

	private void ShowReminderListFull() => _notify(GlimbarLocalization.Translate("Reminders"),
		GlimbarLocalization.Translate(ReminderDialogService.ReminderListFullMessage), NoticeGlyph.Warning);

	private void PersistReminders()
	{
		var previous = _settings().Reminders;
		var snapshot = _reminderStore.Reminders.ToArray();
		_queueSettingsEdit(current =>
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
				_post(() =>
				{
					if (_reminderStore.NextReminder?.EffectiveDue > DateTimeOffset.Now)
						ScheduleNextReminder();
				});
			}, null, (long)Math.Clamp(Math.Ceiling(totalMilliseconds), 250.0, 900000.0), -1L);
		}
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
		_setReminderSubtitle(subtitle);
		_showHud((float)Math.Max(1.0, _reminderDismissAt - nowSeconds), title);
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
			_clearReminderHudVisibility();
			AlarmSoundPlayer.StopPlayback();
			_requestRedraw();
		}
		else if (_canShowReminderHud(nowSeconds))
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
		_clearReminderHudVisibility();
		_requestRedraw();
		_invalidateIsland();
	}

	private static IReadOnlyList<T> SnapshotItems<T>(IReadOnlyList<T> current, IReadOnlyList<T> previous) where T : class
	{
		if (current.Count != previous.Count)
			return [.. current];
		for (int index = 0; index < current.Count; index++)
			if (!ReferenceEquals(current[index], previous[index]))
				return [.. current];
		return previous;
	}
}
