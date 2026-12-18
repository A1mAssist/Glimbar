using Brush = System.Windows.Media.Brush;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;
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
using System.Windows.Threading;
using System.Windows;
using System;
using W = System.Windows.Window;
using Windows.ApplicationModel.Appointments;
using Windows.UI.Notifications.Management;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardCoordinator
{
	private void BuildNotifications(W w, StackPanel body, StackPanel list, ScrollViewer scroll, DispatcherTimer timer)
	{
		var toasts = new System.Collections.Generic.List<(string Caption, string Detail)>();
		string access = L("正在读取系统通知…", "Loading notifications…");
		bool busy = false;
		void Notices()
		{
			list.Children.Clear();
			foreach (var item in toasts)
				Row(list, false, item.Caption, item.Detail);
			if (access.Length > 0)
				list.Children.Add(Label(access, 12));
			foreach (var n in notices.Queue.Snapshot.OrderByDescending(n => n.At))
			{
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

		void SyncNotices()
		{
			if (busy)
				return;
			busy = true;
			_ = Task.Run(async () =>
			{
				var rows = new System.Collections.Generic.List<(string, string)>();
				string error = "";
				long newest = 0;
				try
				{
					var listener = UserNotificationListener.Current;
					if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
						error = L("未获 Windows 通知读取权限", "Windows notification access is off");
					else
					{
						var data = await listener.GetNotificationsAsync(Windows.UI.Notifications.NotificationKinds.Toast).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
						foreach (var item in data.OrderByDescending(t => t.CreationTime))
						{
							newest = Math.Max(newest, item.CreationTime.UtcTicks);
							string app = "Windows", content = "";
							try
							{
								app = item.AppInfo.DisplayInfo.DisplayName;
							}
							catch (Exception)
							{
							}

							try
							{
								content = string.Join("\n", item.Notification.Visual.Bindings.SelectMany(b => b.GetTextElements()).Select(t => t.Text).Distinct());
							}
							catch (Exception)
							{
							}

							rows.Add((app + "  ·  " + item.CreationTime.LocalDateTime.ToString("MM/dd HH:mm"), content));
						}
					}
				}
				catch (Exception)
				{
					error = L("Windows 通知暂不可用", "Windows notifications unavailable");
				}

				_ = w.Dispatcher.BeginInvoke(new Action(() =>
				{
					busy = false;
					if (_trayCard != w)
						return;
					if (error == "")
						SetBell(rows.Count, newest);
					if (error == access && rows.SequenceEqual(toasts))
						return;
					access = error;
					toasts = rows;
					Notices();
				}));
			});
		}

		void Refresh() => w.Dispatcher.BeginInvoke(new Action(() =>
		{
			if (w.IsVisible)
				Notices();
		}));
		body.Children.Add(Label(L("通知中心", "Notifications"), 18, true));
		body.Children.Add(scroll);
		Notices();
		notices.Queue.Changed += Refresh;
		SyncNotices();
		timer.Tick += (_, _) => SyncNotices();
		w.Closed += (_, _) => notices.Queue.Changed -= Refresh;
	}
}
