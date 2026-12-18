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
				_focus.Toggle();
				break;
			case IslandHit.TimerReset:
				_focus.Reset();
				break;
			case IslandHit.TimerShorter:
			case IslandHit.TimerLonger:
				_focus.AdjustDuration(roundUp: kind == IslandHit.TimerLonger);
				break;
		}
	}
}
