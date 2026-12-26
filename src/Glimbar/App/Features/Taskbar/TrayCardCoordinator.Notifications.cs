using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	private static readonly Dictionary<string, ImageSource?> _notificationIconCache = new(StringComparer.OrdinalIgnoreCase);

	private static ImageSource? NotificationIcon(SystemNotificationRecord toast)
	{
		string key = toast.AppUserModelId + "\n" + toast.PackageFamilyName + "\n" + toast.Program;
		if (_notificationIconCache.TryGetValue(key, out ImageSource? cached))
			return cached;
		ImageSource? image = null;
		if (SystemNotificationIconResolver.LoadPng(toast.AppUserModelId, toast.PackageFamilyName, toast.Program) is { } png)
		{
			try
			{
				using MemoryStream stream = new(png);
				BitmapImage bitmap = new();
				bitmap.BeginInit();
				bitmap.CacheOption = BitmapCacheOption.OnLoad;
				bitmap.StreamSource = stream;
				bitmap.EndInit();
				bitmap.Freeze();
				image = bitmap;
			}
			catch (Exception)
			{
				image = null;
			}
		}
		_notificationIconCache[key] = image;
		return image;
	}

	internal void BuildNotifications(NotificationCoordinator notices)
	{
		void Notices()
		{
			List.Children.Clear();
			foreach (SystemNotificationRecord toast in notices.WindowsNotificationRecords.OrderByDescending(item => item.CreationTimeUtcTicks))
			{
				string app = toast.AppName.Length > 0 ? toast.AppName : toast.AppUserModelId;
				string stamp = new DateTimeOffset(toast.CreationTimeUtcTicks, TimeSpan.Zero).LocalDateTime.ToString("MM/dd HH:mm");
				string content = notices.WindowsNotificationHideBody
					? ""
					: (toast.Title.Length > 0 && !string.Equals(toast.Title, app, StringComparison.Ordinal) ? toast.Title + "\n" : "") + toast.Body;
				NoticeRow(app + "  ·  " + stamp, content, () =>
				{
					Dismiss();
					notices.OpenWindowsNotification(toast);
				}, icon: NotificationIcon(toast));
			}
			switch (notices.WindowsNotificationAccessStatus)
			{
				case SystemNotificationAccessStatus.Denied:
					List.Children.Add(Label(L("未获 Windows 通知读取权限", "Windows notification access is off"), 12));
					break;
				case SystemNotificationAccessStatus.Unspecified:
					List.Children.Add(Label(L("尚未允许读取 Windows 通知", "Windows notifications are not allowed yet"), 12));
					break;
				case SystemNotificationAccessStatus.Unavailable:
					List.Children.Add(Label(L("Windows 通知暂不可用", "Windows notifications unavailable"), 12));
					break;
			}
			foreach (var n in notices.Queue.Snapshot.OrderByDescending(n => n.At))
			{
				if (n.Item.Source == NotificationSourceKind.System)
					continue;
				var m = n.Item;
				NoticeRow(m.AppName + "  ·  " + n.At.LocalDateTime.ToString("HH:mm"), (m.Title == m.AppName ? "" : m.Title + "\n") + m.Body, () =>
				{
					Dismiss();
					NotificationCoordinator.ActivateNotice(n);
				}, () => notices.RemoveNotice(n));
			}

			if (List.Children.Count == 0)
				List.Children.Add(Label(L("暂无新通知", "No notifications")));
		}

		int pending = 0;
		void Refresh()
		{
			// The mirror and the Windows summary can change in the same batch.
			if (System.Threading.Interlocked.Exchange(ref pending, 1) != 0) return;
			Dispatcher.BeginInvoke(new Action(() =>
			{
				System.Threading.Interlocked.Exchange(ref pending, 0);
				if (Active) Notices();
			}));
		}
		Body.Children.Add(Label(L("通知中心", "Notifications"), 16, true));
		Body.Children.Add(Scroll);
		Notices();
		notices.Queue.Changed += Refresh;
		notices.WindowsNotificationsChanged += Refresh;
		Released += () =>
		{
			notices.Queue.Changed -= Refresh;
			notices.WindowsNotificationsChanged -= Refresh;
		};
		notices.RequestWindowsNotificationPoll(force: true);
	}
}
