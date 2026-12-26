using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Glimbar.Core.Notifications;
using Glimbar.App.Features.Display;
using Glimbar.App.Runtime;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.App.Features.Hud;

internal sealed class HudCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _post;
	private DisplayCoordinator _display = null!;
	private RedrawRequest _redraw = null!;
	private readonly HudLogWindow _hudLog = new();
	private readonly List<Timer> _hudTimers = new();
	private HudKind _hudKind;
	private string _hudMessage = "";
	private string _hudInputBadge = "";
	private NotificationSourceKind? _hudNotificationSource;
	private double _hudVisibleUntil = -1.0;
	private HudRequest? _hudRequest;

	internal HudCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> post)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_post = post;
	}

	internal void AttachCollaborators(DisplayCoordinator display, RedrawRequest redraw)
	{
		_display = display;
		_redraw = redraw;
	}

	internal HudKind Kind => _hudKind;

	internal string Message => _hudMessage;

	internal string InputBadge => _hudInputBadge;
	internal (string Key, AppVolume App)? VolumeApp { get; private set; }

	internal double VisibleUntil => _hudVisibleUntil;

	internal NotificationSourceKind? NotificationSource => _hudNotificationSource;

	internal bool HasPending(HudKind kind) => Volatile.Read(ref _hudRequest)?.Kind == kind;

	internal bool IsShowing(HudKind kind) => _hudKind == kind;

	internal bool IsNotificationVisible(double nowSeconds) =>
		_hudKind == HudKind.Notification && _hudVisibleUntil > nowSeconds;

	internal double Remaining(double nowSeconds) => _hudVisibleUntil - nowSeconds;

	internal bool IsIdle(double nowSeconds) => _hudVisibleUntil <= nowSeconds && Volatile.Read(ref _hudRequest) is null;

	internal bool CanShowReminder(double nowSeconds) => _hudKind != HudKind.Reminder && IsIdle(nowSeconds);

	internal void Show(HudKind kind, float scale, string text = "") => Show(kind, scale, text, "");

	internal void Show(HudKind kind, float scale, string text, string inputBadge) =>
		Show(kind, scale, text, inputBadge, null);

	internal void ShowAlert(HudKind kind, float scale, NotificationSourceKind source) =>
		Show(kind, scale, "", "", source);

	internal void ShowAppVolume(float seconds, string key, AppVolume app) =>
		Show(HudKind.Volume, seconds, "", "", null, (key, app));

	private void Show(HudKind kind, float scale, string text, string inputBadge, NotificationSourceKind? notificationSource,
		(string Key, AppVolume App)? volumeApp = null)
	{
		if (kind is not (HudKind.Volume or HudKind.Brightness))
		{
			scale = SettingValueCoercion.CoerceScale(scale, _settingsStore.Current.LongerNotices);
		}
		Interlocked.Exchange(ref _hudRequest, new HudRequest(kind, scale, text, inputBadge, notificationSource, volumeApp));
		_display.InvalidateIsland();
	}

	internal void CommitRequest()
	{
		var request = Interlocked.Exchange(ref _hudRequest, null);
		if (request is null)
			return;

		bool write = _hudLog.Record(request.Kind, Environment.TickCount64, out var summary);
		if (summary != null)
			AppLogger.Log("Pop-ups not each written in ten minutes: " + summary);
		if (write)
			AppLogger.Log($"Pop-up: {request.Kind}");

		_hudKind = request.Kind;
		_hudMessage = request.Message;
		_hudInputBadge = request.InputBadge;
		VolumeApp = request.VolumeApp;
		_hudNotificationSource = request.NotificationSource;
		_hudVisibleUntil = _uptimeStopwatch.Elapsed.TotalSeconds + request.Seconds;
		_redraw.Request();
	}

	internal void ExtendVisibleUntil(double untilSeconds) =>
		_hudVisibleUntil = Math.Max(_hudVisibleUntil, untilSeconds);

	internal void DismissNotification()
	{
		_hudVisibleUntil = -1.0;
	}

	internal void SuppressNotifications()
	{
		if (Volatile.Read(ref _hudRequest) is { Kind: HudKind.Notification } request)
			Interlocked.CompareExchange(ref _hudRequest, null, request);
		if (_hudKind == HudKind.Notification) DismissNotification();
	}

	internal void ClearReminder()
	{
		if (_hudKind == HudKind.Reminder)
			_hudVisibleUntil = -1.0;
	}

	internal void Hide()
	{
		_hudVisibleUntil = 0.0;
	}

	internal void RunAfterDelay(int delayMs, Action action)
	{
		Timer? timer = null;
		timer = new Timer(delegate
		{
			try
			{
				_post(() =>
				{
					lock (_hudTimers)
					{
						if (timer != null && _hudTimers.Remove(timer))
						{
							timer.Dispose();
						}
					}
					action();
				});
			}
			catch (Exception exception)
			{
				AppLogger.Log("Timer: " + exception.Message);
			}
		}, null, Timeout.Infinite, Timeout.Infinite);
		lock (_hudTimers)
		{
			_hudTimers.Add(timer);
		}
		timer.Change(delayMs, Timeout.Infinite);
	}

	public void Dispose()
	{
		lock (_hudTimers)
		{
			foreach (Timer item in _hudTimers)
			{
				item.Dispose();
			}
		}
	}

	private sealed record HudRequest(HudKind Kind, float Seconds, string Message, string InputBadge,
		NotificationSourceKind? NotificationSource, (string Key, AppVolume App)? VolumeApp);
}
