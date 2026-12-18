using System;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowReminderEditor(AppSettings settings, Action<Reminder> onSave, string initialText = "", Action? onClosed = null) =>
		_reminderDialogService.ShowReminderEditor(settings, onSave, initialText, onClosed);
}
