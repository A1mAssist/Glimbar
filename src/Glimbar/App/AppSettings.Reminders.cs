using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	internal AppSettings WithAddedReminder(Reminder reminder)
	{
		var store = new ReminderStore();
		store.ReplaceAll(Reminders);
		return store.AddReminder(reminder) is null ? this : this with { Reminders = store.Reminders.ToArray() };
	}

	internal AppSettings WithReminderSnapshot(IReadOnlyList<Reminder> previous, IReadOnlyList<Reminder> snapshot,
		out bool snoozeRejected)
	{
		snoozeRejected = false;
		if (ReferenceEquals(previous, Reminders))
			return this with { Reminders = snapshot };

		// An earlier queued add owns its slot. Existing rules can advance or snooze in place,
		// but restoring an already-fired one-off needs a free slot on the latest list.
		var currentIds = Reminders.Select(item => item.Id).ToHashSet();
		var queued = Reminders.ExceptBy(previous.Concat(snapshot).Select(item => item.Id), item => item.Id);
		var store = new ReminderStore();
		store.ReplaceAll(snapshot.Where(item => currentIds.Contains(item.Id)).Concat(queued));
		foreach (var item in snapshot)
		{
			if (!currentIds.Contains(item.Id) && store.AddReminder(item) is null)
				snoozeRejected = true;
		}
		return this with { Reminders = store.Reminders.ToArray() };
	}
}
