using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Glimbar.Platform.Windows;

internal static class SystemNotificationEvents
{
	// Only subscribe after an authorized snapshot. Signals never supply notification content.
	internal static Action? Subscribe(Action changed, Action failed)
	{
		try
		{
			var listener = UserNotificationListener.Current;
			void OnChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args) => changed();
			listener.NotificationChanged += OnChanged;
			return () => listener.NotificationChanged -= OnChanged;
		}
		catch (COMException error) when (error.HResult == unchecked((int)0x80070490))
		{
			// Unpackaged desktop apps can read the snapshot but get ERROR_NOT_FOUND on subscription.
			// Like StoreBadgeReader, watch only file change signals. All reads still go through WinRT.
			PlatformLog.Log("Windows notifications: NotificationChanged unavailable; checking notification store signals");
			return WatchStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				"Microsoft", "Windows", "Notifications"), changed, failed);
		}
	}

	internal static Action WatchStore(string folder, Action changed, Action failed)
	{
		var watch = new FileSystemWatcher(folder);
		// One write can signal both the database and the WAL many times before the commit is visible.
		int pending = 0;
		var timer = new Timer(_ => { Interlocked.Exchange(ref pending, 0); changed(); });
		void Signal(object sender, FileSystemEventArgs args)
		{
			if (Interlocked.Exchange(ref pending, 1) == 0)
				timer.Change(100, Timeout.Infinite);
		}
		void Stop()
		{
			watch.Dispose();
			timer.Dispose();
		}
		try
		{
			watch.Filters.Add("wpndatabase.db");
			watch.Filters.Add("wpndatabase.db-wal");
			watch.Changed += Signal;
			watch.Created += Signal;
			watch.Deleted += Signal;
			watch.Renamed += Signal;
			watch.Error += (_, _) => failed();
			watch.EnableRaisingEvents = true;
			return Stop;
		}
		catch
		{
			Stop();
			throw;
		}
	}
}
