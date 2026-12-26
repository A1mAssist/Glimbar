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
	private double? _pausedNoticeSeconds;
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

	internal bool NotificationPaused => _pausedNoticeSeconds.HasValue;

	internal double Remaining(double nowSeconds) => _hudVisibleUntil - nowSeconds;

	internal bool IsIdle(double nowSeconds) => _hudVisibleUntil <= nowSeconds && Volatile.Read(ref _hudRequest) is null;

	internal bool CanShowReminder(double nowSeconds) => _hudKind != HudKind.Reminder && IsIdle(nowSeconds);

	internal void Show(HudKind kind, float scale, string text = "", string inputBadge = "") =>
		Queue(kind, scale, text, inputBadge, null);

	// The render loop selects the item and starts its clock together, after sampling the pointer.
	internal void PresentNotification(double now, float seconds, NotificationSourceKind source) =>
		Present(new HudRequest(HudKind.Notification, seconds, "", "", source, null), now);

	internal void ShowAppVolume(float seconds, string key, AppVolume app) =>
		Queue(HudKind.Volume, seconds, "", "", (key, app));

	private void Queue(HudKind kind, float scale, string text, string inputBadge, (string Key, AppVolume App)? volumeApp)
	{
		if (kind is not (HudKind.Volume or HudKind.Brightness))
		{
			scale = SettingValueCoercion.CoerceScale(scale, _settingsStore.Current.LongerNotices);
		}
		Interlocked.Exchange(ref _hudRequest, new HudRequest(kind, scale, text, inputBadge, null, volumeApp));
		_display.InvalidateIsland();
	}

	internal void CommitRequest()
	{
		if (Interlocked.Exchange(ref _hudRequest, null) is { } request)
			Present(request, _uptimeStopwatch.Elapsed.TotalSeconds);
	}

	private void Present(HudRequest request, double now)
	{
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
		_pausedNoticeSeconds = null;
		_hudVisibleUntil = now + request.Seconds;
		_redraw.Request();
	}

	internal void UpdateNotificationHover(double now, bool hovering)
	{
		if (hovering == NotificationPaused || !IsNotificationVisible(now)) return;
		if (_pausedNoticeSeconds is { } remaining)
		{
			_hudVisibleUntil = now + Math.Max(0.8, remaining);
			_pausedNoticeSeconds = null;
		}
		else
		{
			_pausedNoticeSeconds = Remaining(now);
			_hudVisibleUntil = double.PositiveInfinity;
		}
	}

	internal void DismissNotification()
	{
		if (_hudKind != HudKind.Notification) return;
		_pausedNoticeSeconds = null;
		_hudVisibleUntil = -1.0;
	}

	internal void ClearReminder()
	{
		if (_hudKind == HudKind.Reminder)
			_hudVisibleUntil = -1.0;
	}

	internal void Hide()
	{
		_pausedNoticeSeconds = null;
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
