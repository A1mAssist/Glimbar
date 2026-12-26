using System;
using System.Collections.Generic;
using Glimbar.Core.Notifications;

namespace Glimbar.Platform.Windows;

public sealed record NoticeAction(string Id, string LabelKey, Action Invoke);

public sealed record NoticeEntry
{
	internal string GroupKey => NotificationSourceKeys.GroupKey(Item.SourceKey, Item.AppUserModelId, Item.AppName, Item.Title);

	public NotificationItem Item { get; set; }

	public DateTimeOffset At { get; set; }

	public Action? Action { get; set; }

	public IReadOnlyList<NoticeAction>? Actions { get; set; }

	public bool Read { get; set; }
	internal bool MissedInFullscreen { get; set; }

	public double? SnoozedUntilSeconds { get; set; }

	public NoticeEntry(NotificationItem item, DateTimeOffset at, Action? action)
	{
		Item = item;
		At = at;
		Action = action;
	}

	public void Deconstruct(out NotificationItem item, out DateTimeOffset at, out Action? action)
	{
		item = Item;
		at = At;
		action = Action;
	}
}
