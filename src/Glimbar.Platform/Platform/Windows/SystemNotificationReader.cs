using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Glimbar.Platform.Windows;

/// <summary>Reads Windows toasts through the opt-in UserNotificationListener API. Never logs notification text.</summary>
internal sealed class SystemNotificationReader
{
	private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);

	public SystemNotificationAccessStatus GetAccessStatus()
	{
		try
		{
			return Map(UserNotificationListener.Current.GetAccessStatus());
		}
		catch (Exception)
		{
			return SystemNotificationAccessStatus.Unavailable;
		}
	}

	// Must be called from the UI thread: WinRT shows the consent prompt on the calling window.
	public async Task<SystemNotificationAccessStatus> RequestAccessAsync()
	{
		try
		{
			UserNotificationListenerAccessStatus status = await UserNotificationListener.Current.RequestAccessAsync().AsTask();
			return Map(status);
		}
		catch (Exception)
		{
			return SystemNotificationAccessStatus.Unavailable;
		}
	}

	public async Task<IReadOnlyList<SystemNotificationRecord>?> ReadSnapshotAsync()
	{
		try
		{
			UserNotificationListener listener = UserNotificationListener.Current;
			if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
				return null;
			var data = await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask().WaitAsync(ReadTimeout).ConfigureAwait(false);
			var records = new List<SystemNotificationRecord>(data.Count);
			foreach (UserNotification item in data)
			{
				try
				{
					SystemNotificationRecord? record = Map(item);
					if (record is not null)
						records.Add(record);
				}
				catch (Exception)
				{
					// One malformed toast should not drop the rest of the snapshot.
				}
			}
			// WinRT does not promise a stable order; sort so an unchanged set compares equal between polls.
			records.Sort(static (left, right) =>
			{
				int byTime = left.CreationTimeUtcTicks.CompareTo(right.CreationTimeUtcTicks);
				if (byTime != 0)
					return byTime;
				int byId = left.Id.CompareTo(right.Id);
				return byId != 0 ? byId : string.CompareOrdinal(left.AppUserModelId, right.AppUserModelId);
			});
			return records;
		}
		catch (Exception)
		{
			return null;
		}
	}

	public Task<bool> TryRemoveAsync(uint id)
	{
		try
		{
			UserNotificationListener listener = UserNotificationListener.Current;
			if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
				return Task.FromResult(false);
			listener.RemoveNotification(id);
			return Task.FromResult(true);
		}
		catch (Exception)
		{
			return Task.FromResult(false);
		}
	}

	private static SystemNotificationRecord? Map(UserNotification item)
	{
		uint id = item.Id;
		long creationTicks = item.CreationTime.UtcTicks;
		string appUserModelId = "";
		string appName = "";
		string packageFamilyName = "";
		try
		{
			appUserModelId = item.AppInfo?.AppUserModelId ?? "";
		}
		catch (Exception)
		{
		}
		try
		{
			appName = item.AppInfo?.DisplayInfo?.DisplayName ?? "";
		}
		catch (Exception)
		{
		}
		try
		{
			packageFamilyName = item.AppInfo?.PackageFamilyName ?? "";
		}
		catch (Exception)
		{
		}
		appUserModelId = appUserModelId.Trim();
		if (appUserModelId.Length == 0)
			return null;

		var lines = new List<string>();
		try
		{
			foreach (string text in item.Notification.Visual.Bindings.SelectMany(binding => binding.GetTextElements()).Select(element => (element?.Text ?? "").Trim()).Where(text => text.Length > 0).Distinct(StringComparer.Ordinal))
				lines.Add(text);
		}
		catch (Exception)
		{
		}
		string title = lines.Count > 0 ? lines[0] : "";
		string body = lines.Count > 1 ? string.Join("\n", lines.Skip(1)) : "";
		if (title.Length == 0 && body.Length == 0)
			return null;
		return new SystemNotificationRecord(id, creationTicks, appUserModelId, appName.Trim(), title, body, packageFamilyName.Trim(), "");
	}

	private static SystemNotificationAccessStatus Map(UserNotificationListenerAccessStatus status) => status switch
	{
		UserNotificationListenerAccessStatus.Allowed => SystemNotificationAccessStatus.Allowed,
		UserNotificationListenerAccessStatus.Denied => SystemNotificationAccessStatus.Denied,
		UserNotificationListenerAccessStatus.Unspecified => SystemNotificationAccessStatus.Unspecified,
		_ => SystemNotificationAccessStatus.Unavailable
	};
}
