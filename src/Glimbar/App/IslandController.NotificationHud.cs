using System;
using System.Linq;
using System.Threading;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Clipboard;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void EnqueueHudNotice(NotificationItem notification, Action? onClick, bool stacks = false) =>
		_pendingHudNotices.Enqueue(new HudNotice(notification, onClick, stacks));

	private void ProcessHudNoticeQueue()
	{
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		double sinceLast = now - _lastHudNoticeArrivalAt;
		if (_pendingHudNotices.IsEmpty)
		{
			if (_visibleHudNotices.Count > 0 && _hudVisibleUntil <= now && sinceLast > 1 &&
				_islandWindows.All(window => window.PanelController.HudProgress < 0.001f))
				Volatile.Write(ref _visibleHudNotices, SelectableList<HudNotice>.Empty);
			return;
		}

		bool continueStack = (_hudKind == HudKind.Notification && _hudVisibleUntil > now) || sinceLast < 1;
		while (_pendingHudNotices.TryDequeue(out var incoming))
		{
			var previous = _visibleHudNotices;
			var next = continueStack && incoming.Stacks && previous.Current is { Stacks: true }
				? previous.Prepend(incoming)
				: SelectableList<HudNotice>.FromSingleItem(incoming);
			Volatile.Write(ref _visibleHudNotices, next);
			continueStack = true;
		}
		_lastHudNoticeArrivalAt = now;
		_hudWheelRemainder = 0;
	}

	private void DismissNotifications()
	{
		_hudVisibleUntil = -1.0;
		_noticeHoverStartedAt = -1.0;
		AppLogger.Log("Notice: the pointer rested on it; opening the card");
		foreach (IslandWindow item in _islandWindows)
		{
			if (item.IsOpen)
			{
				item.PanelController.SelectPanel(CardPanel.Notifications);
			}
		}
		InvalidateIsland();
	}

	private void ActivateCurrentHudNotice()
	{
		var visible = _visibleHudNotices;
		if (_hudVisibleUntil <= _uptimeStopwatch.Elapsed.TotalSeconds || visible.Current is not { } notice)
			return;

		_hudVisibleUntil = -1;
		if (notice.OnClick is { } action)
		{
			// Consume the callback before dispatching it. Opening a window can re-enter input handling.
			Volatile.Write(ref _visibleHudNotices, visible.ReplaceItem(notice, notice with { OnClick = null }));
			action();
		}
		else
		{
			NotificationListenerService.OpenSourceApp(notice.Item);
		}
	}

	private void AccumulateNoticeWheel(int delta)
	{
		if (_uptimeStopwatch.Elapsed.TotalSeconds - _lastHudNoticeSelectionAt < 0.22)
		{
			_hudWheelRemainder = 0;
			return;
		}
		var (steps, carry) = WheelStepAccumulator.Accumulate(_hudWheelRemainder, delta);
		_hudWheelRemainder = carry;
		if (steps != 0) SelectNotice(Math.Sign(steps));
	}

	private void SelectNotice(int direction)
	{
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (_hudKind != HudKind.Notification || _hudVisibleUntil <= now) return;

		var selected = _visibleHudNotices.MoveSelection(direction);
		if (ReferenceEquals(selected, _visibleHudNotices)) return;

		Volatile.Write(ref _visibleHudNotices, selected);
		_lastHudNoticeSelectionAt = now;
		_hudWheelRemainder = 0;
		float duration = SettingValueCoercion.CoerceScale(GetNotificationDurationSeconds(), _settings.LongerNotices);
		_hudVisibleUntil = Math.Max(_hudVisibleUntil, now + duration);
		InvalidateIsland();
	}

	private bool IsHudNoticeImage(SKImage image) =>
		_visibleHudNotices.Items.Any(notice => ReferenceEquals(notice.Item.Icon, image));
}
