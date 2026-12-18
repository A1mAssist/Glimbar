using System;

namespace Glimbar.Platform.Windows;

public sealed record NoticeEntry
{
	internal string GroupKey => Item.AppName.Length > 0 ? Item.AppName : Item.Title;

	public NotificationItem Item { get; set; }

	public DateTimeOffset At { get; set; }

	public Action? Action { get; set; }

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
