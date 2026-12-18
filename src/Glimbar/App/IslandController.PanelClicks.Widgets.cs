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
