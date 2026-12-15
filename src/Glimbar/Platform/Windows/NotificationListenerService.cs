using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Scene;
using Glimbar.Services;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

public sealed class NotificationListenerService : IDisposable
{
	private static readonly TimeSpan ActivePollInterval = TimeSpan.FromSeconds(3);
	private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(12);
	private const int IdleSweepThreshold = 20;
	private const int DuplicateLogLimit = 12;

	private readonly NotificationIconResolver _icons = new();
	private readonly HashSet<uint> _knownIds = new();
	private readonly NotificationHistory _history = new();
	private UserNotificationListener? _listener;
	private ITimer? _timer;
	private TimeSpan _pollInterval = ActivePollInterval;
	private int _sweeping;
	private int _idleSweeps;
	private int _duplicatesLogged;
	private int _starting;
	private volatile bool _disposed;
	private bool _subscribed;
	private volatile int _mirrorGeneration;
	private DateTimeOffset _mirrorFrom;
	private volatile bool _mirrorNotifications = true;

	public bool MirrorNotifications
	{
		get => _mirrorNotifications;
		set
		{
			lock (_knownIds)
			{
				if (_disposed || _mirrorNotifications == value) return;
				_mirrorNotifications = value;
				_mirrorGeneration++;
				Interlocked.Exchange(ref _idleSweeps, 0);
				if (value)
				{
					_mirrorFrom = DateTimeOffset.UtcNow;
					_knownIds.Clear();
				}
				else _history.ClearRecent();
				_pollInterval = value ? ActivePollInterval : Timeout.InfiniteTimeSpan;
				_timer?.Change(value ? TimeSpan.Zero : Timeout.InfiniteTimeSpan, _pollInterval);
			}
		}
	}
	public NotificationAccess Access { get; private set; }

	public event Action<NotificationItem>? NotificationReceived;

	public Task StartListeningAsync() => StartAsync();

	public async Task StartAsync()
	{
		if (_disposed || Interlocked.Exchange(ref _starting, 1) != 0) return;
		try
		{
			lock (_knownIds)
			{
				if (_disposed || _timer != null) return;
			}
			await StartListenerAsync();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notifications unavailable: " + exception.Message);
			Access = NotificationAccess.Unavailable;
		}
		finally
		{
			Volatile.Write(ref _starting, 0);
		}
	}

	private async Task StartListenerAsync()
	{
		if (!WindowsPackageIdentity.IsPackaged)
		{
			AppLogger.Log("Notifications: no package identity, listener unavailable.");
			return;
		}
		var listener = UserNotificationListener.Current;
		var status = await listener.RequestAccessAsync();
		if (_disposed) return;
		Access = status == UserNotificationListenerAccessStatus.Allowed ? NotificationAccess.Allowed : NotificationAccess.Denied;
		AppLogger.Log($"Notifications: access {status}.");
		if (Access != NotificationAccess.Allowed) return;

		var initial = await listener.GetNotificationsAsync(NotificationKinds.Toast);
		lock (_knownIds)
		{
			if (_disposed) return;
			foreach (var item in initial)
			{
				_knownIds.Add(item.Id);
				_history.Record(item.Id, item.CreationTime);
			}
			_listener = listener;
			StartPolling(TimeProvider.System);
			try
			{
				listener.NotificationChanged += OnNotificationChanged;
				_subscribed = true;
			}
			catch (Exception exception)
			{
				AppLogger.Log("Notifications: no change event (" + exception.Message + "); reading Action Center instead.");
			}
		}
	}

	internal void StartPolling(TimeProvider clock)
	{
		lock (_knownIds)
		{
			if (_disposed || _timer != null) return;
			_timer = clock.CreateTimer(state => _ = SweepNotificationsAsync(), null, _pollInterval, _pollInterval);
		}
	}

	private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs change)
	{
		if (_disposed || !MirrorNotifications) return;
		ResetPolling();
		if (change.ChangeKind == UserNotificationChangedKind.Added)
			_ = ReadAddedNotificationAsync(change.UserNotificationId);
	}

	private void ResetPolling()
	{
		Interlocked.Exchange(ref _idleSweeps, 0);
		SetPollInterval(ActivePollInterval);
	}

	internal void SetPollInterval(TimeSpan interval)
	{
		lock (_knownIds)
		{
			if (_disposed || !MirrorNotifications || _timer is not { } timer || _pollInterval == interval)
				return;

			try
			{
				if (timer.Change(interval, interval))
					_pollInterval = interval;
				else
					_timer = null;
			}
			catch (ObjectDisposedException)
			{
				_timer = null;
			}
		}
	}

	private async Task SweepNotificationsAsync()
	{
		int generation = _mirrorGeneration;
		if (_disposed || _listener is not { } listener || !MirrorNotifications || Interlocked.Exchange(ref _sweeping, 1) == 1)
		{
			return;
		}
		try
		{
			uint[] beforeSweep;
			lock (_knownIds) beforeSweep = _knownIds.ToArray();
			var current = await listener.GetNotificationsAsync(NotificationKinds.Toast);
			if (_disposed || generation != _mirrorGeneration) return;
			var visibleIds = current.Select(item => item.Id).ToHashSet();
			bool foundNew = false;
			foreach (var item in current)
			{
				lock (_knownIds)
				{
					if (_knownIds.Contains(item.Id)) continue;
				}
				foundNew = true;
				await PublishNotificationAsync(item, visibleIds, generation);
			}

			// A concurrent change event may have added other IDs since the sweep began.
			lock (_knownIds)
			{
				if (generation != _mirrorGeneration) return;
				_history.ExpireRecent(DateTimeOffset.UtcNow);
				foreach (uint id in beforeSweep)
					if (!visibleIds.Contains(id)) _knownIds.Remove(id);
			}
			if (foundNew)
				ResetPolling();
			else if (Interlocked.Increment(ref _idleSweeps) >= IdleSweepThreshold)
			{
				SetPollInterval(IdlePollInterval);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notification sweep failed: " + exception.Message);
		}
		finally
		{
			Interlocked.Exchange(ref _sweeping, 0);
		}
	}

	private async Task ReadAddedNotificationAsync(uint id)
	{
		int generation = _mirrorGeneration;
		if (_disposed || !MirrorNotifications || _listener is not { } listener) return;
		try
		{
			lock (_knownIds)
			{
				if (_knownIds.Contains(id)) return;
			}
			var current = await listener.GetNotificationsAsync(NotificationKinds.Toast);
			var added = current.FirstOrDefault(item => item.Id == id);
			if (added != null)
				await PublishNotificationAsync(added, current.Select(item => item.Id).ToHashSet(), generation);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notification read failed: " + exception.Message);
		}
	}

	internal bool TryRecordNotification(uint id, DateTimeOffset created, int generation)
	{
		lock (_knownIds)
		{
			if (_disposed || !MirrorNotifications || generation != _mirrorGeneration || !_knownIds.Add(id)) return false;
			bool alreadyRecorded = _history.WasRecordedAt(id, created);
			_history.Record(id, created);
			// Restore old Action Center IDs silently, even if the first sweep after enabling was delayed.
			return !alreadyRecorded && created >= _mirrorFrom;
		}
	}

	private async Task PublishNotificationAsync(UserNotification notification, IReadOnlySet<uint> visibleIds, int generation)
	{
		uint id = notification.Id;
		if (!TryRecordNotification(id, notification.CreationTime, generation)) return;

		try
		{
			var visual = notification.Notification.Visual;
			var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric) ?? visual.Bindings.FirstOrDefault();
			string appName = notification.AppInfo.DisplayInfo.DisplayName ?? "";
			string appId = notification.AppInfo.AppUserModelId ?? "";
			string family = GetPackageFamilyName(notification.AppInfo);
			var elements = binding?.GetTextElements().Select(element => element.Text) ?? Array.Empty<string>();
			var text = NoticeText.FromTextElements(elements, appName);
			bool duplicate;
			lock (_knownIds)
			{
				if (_disposed || generation != _mirrorGeneration) return;
				duplicate = _history.TrySuppressDuplicate(id, appId, text.Title, text.Body, visibleIds, DateTimeOffset.UtcNow);
			}
			if (duplicate)
			{
				if (Interlocked.Increment(ref _duplicatesLogged) <= DuplicateLogLimit)
					AppLogger.Log($"Notifications: {appName} posted the same notice again; shown once");
				return;
			}

			string executable = AppUserModelRegistry.GetNonWindowsNotifyIconExecutablePath(appId);
			var icon = await _icons.GetIconCopyAsync(notification, appId, appName);
			DeliverNotification(new NotificationItem(id, appName, appId, text.Title, text.Body,
				icon, NoticeGlyph.None, text.Lines, family, executable), generation);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notification read failed: " + exception.Message);
		}
	}

	internal void DeliverNotification(NotificationItem item) => DeliverNotification(item, _mirrorGeneration);

	internal void DeliverNotification(NotificationItem item, int generation)
	{
		if (_disposed || !MirrorNotifications || generation != _mirrorGeneration || NotificationReceived is not { } receive)
		{
			item.Icon?.Dispose();
			return;
		}
		receive(item);
	}

	private static string GetPackageFamilyName(AppInfo appInfo)
	{
		try
		{
			return appInfo.PackageFamilyName ?? "";
		}
		catch (Exception)
		{
			return "";
		}
	}

	public static void OpenSourceApp(NotificationItem notification)
	{
		var target = notification.Launch;
		if (target.CanOpen)
			_ = Task.Run(() => NotificationAppLauncher.OpenNotificationSender(target, notification.AppName));
	}

	public void Dispose()
	{
		UserNotificationListener? subscribedListener;
		lock (_knownIds)
		{
			if (_disposed) return;
			_disposed = true;
			_timer?.Dispose();
			_timer = null;
			subscribedListener = _subscribed ? _listener : null;
			_listener = null;
			_subscribed = false;
		}
		_icons.Dispose();
		if (subscribedListener == null) return;
		try
		{
			subscribedListener.NotificationChanged -= OnNotificationChanged;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Notification unsubscribe failed: " + exception.Message);
		}
	}
}
