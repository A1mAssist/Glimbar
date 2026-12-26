using Brush = System.Windows.Media.Brush;
using System.Collections.Generic;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Notifications;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using System.Globalization;
using System.IO.Compression;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows;
using System;
using W = System.Windows.Window;
using Windows.ApplicationModel.Appointments;
using Windows.UI.Notifications.Management;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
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

	private void BuildNotifications(W w, StackPanel body, StackPanel list, ScrollViewer scroll)
	{
		void Notices()
		{
			list.Children.Clear();
			foreach (SystemNotificationRecord toast in notices.WindowsNotificationRecords.OrderByDescending(item => item.CreationTimeUtcTicks))
			{
				string app = toast.AppName.Length > 0 ? toast.AppName : toast.AppUserModelId;
				string stamp = new DateTimeOffset(toast.CreationTimeUtcTicks, TimeSpan.Zero).LocalDateTime.ToString("MM/dd HH:mm");
				string content = notices.WindowsNotificationHideBody
					? ""
					: (toast.Title.Length > 0 && !string.Equals(toast.Title, app, StringComparison.Ordinal) ? toast.Title + "\n" : "") + toast.Body;
				SystemNotificationRecord captured = toast;
				Row(list, false, app + "  ·  " + stamp, content, () =>
				{
					w.Close();
					SystemNotificationLauncher.TryOpen(captured.AppUserModelId, captured.PackageFamilyName, captured.Program);
				}, icon: NotificationIcon(toast));
			}
			switch (notices.WindowsNotificationAccessStatus)
			{
				case SystemNotificationAccessStatus.Denied:
					list.Children.Add(Label(L("未获 Windows 通知读取权限", "Windows notification access is off"), 12));
					break;
				case SystemNotificationAccessStatus.Unspecified:
					list.Children.Add(Label(L("尚未允许读取 Windows 通知", "Windows notifications are not allowed yet"), 12));
					break;
				case SystemNotificationAccessStatus.Unavailable:
					list.Children.Add(Label(L("Windows 通知暂不可用", "Windows notifications unavailable"), 12));
					break;
			}
			foreach (var n in notices.Queue.Snapshot.OrderByDescending(n => n.At))
			{
				if (n.Item.Source == NotificationSourceKind.System)
					continue;
				var m = n.Item;
				Row(list, false, m.AppName + "  ·  " + n.At.LocalDateTime.ToString("HH:mm"), (m.Title == m.AppName ? "" : m.Title + "\n") + m.Body, () =>
				{
					w.Close();
					NotificationCoordinator.ActivateNotice(n);
				}, () => notices.RemoveNotice(n));
			}

			if (list.Children.Count == 0)
				list.Children.Add(Label(L("暂无新通知", "No notifications")));
		}

		int pending = 0;
		void Refresh()
		{
			// The mirror and the Windows summary can change in the same batch.
			if (System.Threading.Interlocked.Exchange(ref pending, 1) != 0) return;
			w.Dispatcher.BeginInvoke(new Action(() =>
			{
				System.Threading.Interlocked.Exchange(ref pending, 0);
				if (w.IsVisible) Notices();
			}));
		}
		body.Children.Add(Label(L("通知中心", "Notifications"), 18, true));
		body.Children.Add(scroll);
		Notices();
		notices.Queue.Changed += Refresh;
		notices.WindowsNotificationsChanged += Refresh;
		notices.RequestWindowsNotificationPoll(force: true);
		w.Closed += (_, _) =>
		{
			notices.Queue.Changed -= Refresh;
			notices.WindowsNotificationsChanged -= Refresh;
		};
	}
}
