using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandleWidgetClick(Hit hit)
	{
		switch (hit.Kind)
		{
			case IslandHit.TodoToggle:
				ToggleTodoCompletion(hit.Index);
				break;
			case IslandHit.TodoAdd:
				ShowTodoListEditor();
				break;
			case IslandHit.PhotoOpen:
				OpenPhotoFolder();
				break;
			case IslandHit.NoteOpen:
				ShowNoteEditor();
				break;
			case IslandHit.TextWidgetEdit:
				ShowDesktopWidgetLabelEditor(null);
				break;
			case IslandHit.CalcOpen:
				ShowCalculatorEditor();
				break;
			case IslandHit.SiteOpen:
				OpenSiteStatus(hit.Index);
				break;
		}
	}

	private void HandleReminderClick(Hit hit)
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

	private void CompletePanelReminder(int index)
	{
		if (index < 0 || index >= _panelReminders.Count || !_reminderStore.RemoveById(_panelReminders[index].Id))
			return;

		PersistReminders();
		ScheduleNextReminder();
	}

	private void HandleTimerClick(IslandHit kind)
	{
		switch (kind)
		{
			case IslandHit.TimerToggle:
				ToggleFocusTimer();
				break;
			case IslandHit.TimerReset:
				_focusTimer.Reset();
				ForEachCardPanel(panel => panel.SetFocusTimerActive(false));
				InvalidateWidgetTileCache(WidgetTiles.Timer);
				break;
			case IslandHit.TimerShorter:
			case IslandHit.TimerLonger:
				AdjustFocusDuration(roundUp: kind == IslandHit.TimerLonger);
				break;
		}
	}

	private void AdjustFocusDuration(bool roundUp)
	{
		if (_focusTimer.IsActive())
			return;

		int minutes = FocusTimer.RoundMinutes(_focusTimer.FocusSeconds / 60, roundUp);
		_focusTimer.FocusSeconds = minutes * 60;
		InvalidateWidgetTileCache(WidgetTiles.Timer);
		_pendingSettingsUpdates.Enqueue(settings => settings with { FocusMinutes = minutes });
	}
}
