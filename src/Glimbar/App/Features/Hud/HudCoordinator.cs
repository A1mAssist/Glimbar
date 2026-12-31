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
	private readonly List<HudRequest> _pending = new();

	// Short alarms must not wait behind a reminder that can stay open for two minutes.
	private enum Priority { Idle, Background, Keyboard, Notice, Reminder, Alarm, Control, Interaction }

	private static Priority Rank(HudKind kind) => kind switch
	{
		HudKind.Volume or HudKind.Brightness or HudKind.MicMuted or HudKind.MicLive => Priority.Control,
		HudKind.TimerDone or HudKind.LowBattery or HudKind.PeripheralLowBattery => Priority.Alarm,
		HudKind.Reminder => Priority.Reminder,
		HudKind.Notification => Priority.Notice,
		HudKind.LockKey or HudKind.InputSwitch => Priority.Keyboard,
		_ => Priority.Background
	};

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

	internal bool HasPending(HudKind kind)
	{
		lock (_pending) return PendingIndex(kind) >= 0;
	}

	private int PendingIndex(HudKind kind)
	{
		for (int i = 0; i < _pending.Count; i++)
			if (_pending[i].Kind == kind) return i;
		return -1;
	}

	internal bool IsShowing(HudKind kind) => _hudKind == kind;

	internal bool IsNotificationVisible(double nowSeconds) =>
		_hudKind == HudKind.Notification && _hudVisibleUntil > nowSeconds;

	internal bool NotificationPaused => _pausedNoticeSeconds.HasValue;

	internal double Remaining(double nowSeconds) => _hudVisibleUntil - nowSeconds;

	internal bool IsIdle(double nowSeconds)
	{
		lock (_pending) return _hudVisibleUntil <= nowSeconds && _pending.Count == 0;
	}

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
		var request = new HudRequest(kind, scale, text, inputBadge, null, volumeApp);
		lock (_pending)
		{
			int previous = PendingIndex(kind);
			if (previous >= 0) _pending.RemoveAt(previous);
			_pending.Add(request);
		}
		_display.InvalidateIsland();
	}

	// One decision per frame, after pointer sampling. Banners keep their own stack and click targets.
	internal bool CommitRequest(double? frameTime, bool cardOpen, bool noticeWaiting)
	{
		double now = frameTime ?? _uptimeStopwatch.Elapsed.TotalSeconds;
		Priority active = Remaining(now) > 0 ? Rank(_hudKind) : Priority.Idle;
		if (cardOpen && active is Priority.Background or Priority.Keyboard or Priority.Control)
			_hudVisibleUntil = -1.0;
		Priority best = cardOpen || NotificationPaused ? Priority.Interaction : active;
		if (noticeWaiting && best < Priority.Notice) best = Priority.Notice;
		HudRequest? winner = null;
		lock (_pending)
		{
			if (_pending.Count == 0) return best <= Priority.Notice;
			for (int i = 0; i < _pending.Count; i++)
			{
				var candidate = _pending[i];
				Priority rank = Rank(candidate.Kind);
				if (rank < best) continue;
				// Finish different alarms in order; coalesce repeated controls to the latest value.
				if (rank == Priority.Alarm && best == rank && candidate.Kind != (winner?.Kind ?? _hudKind)) continue;
				winner = candidate;
				best = rank;
			}
			// Only alarms and reminders are worth showing later. Never replay stale key presses.
			_pending.RemoveAll(static item => Rank(item.Kind) is not (Priority.Alarm or Priority.Reminder));
			if (winner != null)
			{
				if (best is Priority.Alarm or Priority.Reminder) _pending.Remove(winner);
				if (active is Priority.Alarm or Priority.Reminder && best > active && PendingIndex(_hudKind) < 0)
					_pending.Insert(0, new HudRequest(_hudKind, (float)Remaining(now), _hudMessage, "", null, null));
			}
		}
		if (winner != null) Present(winner, now);
		return best <= Priority.Notice;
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

	internal void ClearAlert(HudKind kind)
	{
		lock (_pending)
		{
			int index = PendingIndex(kind);
			if (index >= 0) _pending.RemoveAt(index);
		}
		if (_hudKind == kind)
			_hudVisibleUntil = -1.0;
	}

	internal void Hide()
	{
		lock (_pending) _pending.Clear();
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
