using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Scene;

namespace Glimbar.App.Features.Hud;

internal sealed class HudCoordinator : IDisposable
{
	private readonly Func<AppSettings> _settings;
	private readonly Func<double> _elapsedSeconds;
	private readonly Action _invalidateIsland;
	private readonly Action _requestRedraw;
	private readonly Action<Action> _post;
	private readonly HudLogWindow _hudLog = new();
	private readonly List<Timer> _hudTimers = new();
	private HudKind _hudKind;
	private string _hudMessage = "";
	private double _hudVisibleUntil = -1.0;
	private HudRequest? _hudRequest;

	internal HudCoordinator(
		Func<AppSettings> settings,
		Func<double> elapsedSeconds,
		Action invalidateIsland,
		Action requestRedraw,
		Action<Action> post)
	{
		_settings = settings;
		_elapsedSeconds = elapsedSeconds;
		_invalidateIsland = invalidateIsland;
		_requestRedraw = requestRedraw;
		_post = post;
	}

	internal HudKind Kind => _hudKind;

	internal string Message => _hudMessage;

	internal double VisibleUntil => _hudVisibleUntil;

	internal bool HasPending(HudKind kind) => Volatile.Read(ref _hudRequest)?.Kind == kind;

	internal bool IsShowing(HudKind kind) => _hudKind == kind;

	internal bool IsNotificationVisible(double nowSeconds) =>
		_hudKind == HudKind.Notification && _hudVisibleUntil > nowSeconds;

	internal double Remaining(double nowSeconds) => _hudVisibleUntil - nowSeconds;

	internal bool CanShowReminder(double nowSeconds) =>
		_hudKind != HudKind.Reminder && _hudVisibleUntil <= nowSeconds && Volatile.Read(ref _hudRequest) is null;

	internal void Show(HudKind kind, float scale, string text = "")
	{
		if (kind is not (HudKind.Volume or HudKind.Brightness))
		{
			scale = SettingValueCoercion.CoerceScale(scale, _settings().LongerNotices);
		}
		Interlocked.Exchange(ref _hudRequest, new HudRequest(kind, scale, text));
		_invalidateIsland();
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
		_hudVisibleUntil = _elapsedSeconds() + request.Seconds;
		_requestRedraw();
	}

	internal void ExtendVisibleUntil(double untilSeconds) =>
		_hudVisibleUntil = Math.Max(_hudVisibleUntil, untilSeconds);

	internal void DismissNotification()
	{
		_hudVisibleUntil = -1.0;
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

	private sealed record HudRequest(HudKind Kind, float Seconds, string Message);
}
