using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App.Features.Notifications;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed partial class TrayCardView
{
	private static readonly Dictionary<string, ImageSource?> _notificationIconCache = new(StringComparer.OrdinalIgnoreCase);

	private static void RevealDismissal(FrameworkElement region, Border action)
	{
		if (InputManager.Current.MostRecentInputDevice is StylusDevice || SystemParameters.HighContrast) return;
		// Reserve the text width and tab stop without leaving an invisible destructive target.
		void Show(bool visible)
		{
			action.Opacity = visible ? 1 : 0;
			action.IsHitTestVisible = visible;
		}
		Show(false);
		region.PreviewTouchDown += (_, _) => Show(true);
		region.MouseEnter += (_, _) => Show(true);
		region.MouseLeave += (_, _) => Show(region.IsKeyboardFocusWithin);
		region.IsKeyboardFocusWithinChanged += (_, _) => Show(region.IsMouseOver || region.IsKeyboardFocusWithin);
	}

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
		SystemNotificationRecord[] windows = [];
		NoticeEntry[] local = [];
		var pendingRemovals = new HashSet<string>();
		var error = Label(L("部分通知未能清除，请重试", "Some notifications could not be cleared. Try again."), 12);
		error.Visibility = Visibility.Collapsed;
		async void Remove(IEnumerable<SystemNotificationRecord> records)
		{
			var batch = records.Where(r => pendingRemovals.Add(r.SourceKey)).ToArray();
			if (batch.Length == 0) return;
			error.Visibility = Visibility.Collapsed;
			bool success = await notices.DismissWindowsNotificationsAsync(batch).ConfigureAwait(false);
			_ = Dispatcher.BeginInvoke(new Action(() =>
			{
				foreach (var record in batch) pendingRemovals.Remove(record.SourceKey);
				if (Active && !success) error.Visibility = Visibility.Visible;
			}));
		}
		var clear = Tap(GlimbarLocalization.Translate("Clear all"), () =>
		{
			foreach (var entry in local) notices.RemoveNotice(entry);
			Remove(windows);
		});
		var header = Heading(GlimbarIcon.Bell, L("通知中心", "Notifications"), clear);
		header.Background = Brushes.Transparent;
		RevealDismissal(header, clear);
		Body.Children.Add(error);
		Body.Children.Add(Scroll);

		void Notices()
		{
			List.Children.Clear();
			// Clear only the displayed rows, not a later snapshot containing new arrivals.
			windows = [.. notices.WindowsNotificationRecords.OrderByDescending(item => item.CreationTimeUtcTicks)];
			local = [.. notices.Queue.Snapshot.Where(n => n.Item.Source != NotificationSourceKind.System).OrderByDescending(n => n.At)];
			clear.Visibility = windows.Length + local.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
			if (windows.Length == 0) error.Visibility = Visibility.Collapsed;
			foreach (SystemNotificationRecord toast in windows)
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
				}, () => Remove([toast]), NotificationIcon(toast));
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
			foreach (var n in local)
			{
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
