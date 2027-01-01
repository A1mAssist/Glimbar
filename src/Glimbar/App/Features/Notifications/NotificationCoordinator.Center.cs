using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Windows;

namespace Glimbar.App.Features.Notifications;

internal sealed partial class NotificationCoordinator
{
	internal const int CenterCapacity = 100;
	internal sealed record CenterEntry(SystemNotificationRecord? Toast = null, NoticeEntry? Local = null)
	{
		internal long UtcTicks => Toast?.CreationTimeUtcTicks ?? Local?.At.UtcTicks ?? 0;
	}

	private IReadOnlyList<SystemNotificationRecord>? _centerWindows;
	private readonly Lock _centerGate = new();
	private IReadOnlyList<NoticeEntry>? _centerLocal;
	private IReadOnlyList<CenterEntry> _centerEntries = [];

	// The badge and list count the same retained records, not unread messages or collapsed groups.
	internal IReadOnlyList<CenterEntry> CenterEntries
	{
		get
		{
			lock (_centerGate)
			{
				var windows = WindowsNotificationRecords;
				var local = _noticeQueue.Snapshot;
				if (ReferenceEquals(windows, _centerWindows) && ReferenceEquals(local, _centerLocal)) return _centerEntries;
				_centerWindows = windows;
				_centerLocal = local;
				return _centerEntries = windows.Select(record => new CenterEntry(Toast: record))
					.Concat(local.Where(entry => entry.Item.Source != NotificationSourceKind.System).Select(entry => new CenterEntry(Local: entry)))
					.OrderByDescending(entry => entry.UtcTicks).Take(CenterCapacity).ToArray();
			}
		}
	}
}
