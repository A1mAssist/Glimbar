using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Notifications;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Notifications;

internal sealed partial class NotificationCoordinator
{
	private bool _summaryPending;
	private readonly NotificationMute _mute = new();
	internal bool TemporarilyMuted => _settingsStore.Current.NotificationMuteMenu && _mute.Active(_uptimeStopwatch.Elapsed.TotalSeconds);
	private bool Silenced => _settingsStore.Current.SceneSilenceNotifications || TemporarilyMuted;

	internal (List<TrayMenuItem> Items, Action<int> Select) MuteMenu(nint foreground)
	{
		var app = NotificationMute.CaptureApp(foreground);
		return (_mute.Menu(_uptimeStopwatch.Elapsed.TotalSeconds, app), command =>
		{
			if (!_settingsStore.Current.NotificationMuteMenu) return;
			_mute.Select((NotificationMute.Choice)command, _uptimeStopwatch.Elapsed.TotalSeconds, app);
			_display.InvalidateIsland();
		});
	}

	// Manual Game mode requests the game strip on every screen, including the free desktop.
	private bool IsBusyScreen(IslandWindow window) => window.IsFullscreenOrGame &&
		(_settingsStore.Current.SceneMode != "game" || window.CurrentOcclusion == Occlusion.Fullscreen || window.ForegroundWatcher.ForegroundIsGame);

	private bool HasFreeIsland()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
			if (_islandWindows[i] is { IsHidden: false, IsFullscreenHudOnly: false, IsSnapSuppressed: false } window && !IsBusyScreen(window))
				return true;
		return false;
	}

	private bool HasFullscreenIsland()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
			if (IsBusyScreen(_islandWindows[i])) return true;
		return false;
	}

	// Both temporary reveal and the per-window HUD need the same decision: a game strip may
	// already be visible even if no notification was allowed to reveal the full-screen island.
	internal bool CanPresentOn(IslandWindow window)
	{
		if (Silenced || window.IsSnapSuppressed) return false;
		if (!IsBusyScreen(window)) return true;
		if (_visibleHudNotices.Current?.SummaryKeys != null) return false;
		var settings = _settingsStore.Current;
		bool alert = CurrentHudNotification?.Source is NotificationSourceKind.System or NotificationSourceKind.AppAlert;
		return NotificationDeliveryPolicy.UseFullscreenIsland(settings.SmartNotificationScreens,
			settings.SmartNotificationScreens && HasFreeIsland(), !alert || settings.NotificationsInFullscreen);
	}

	private NotificationDelivery WindowsAlertDelivery()
	{
		if (_islandWindows.Count == 0 || _display.HiddenByUser || _capture.ScreenshotSessionActive)
			return NotificationDelivery.Silent;
		var settings = _settingsStore.Current;
		bool fullscreen = HasFullscreenIsland();
		bool free = HasFreeIsland();
		return NotificationDeliveryPolicy.RouteAlert(Silenced, FocusAssistController.IsFocusAssistEnabled(), _takeoverApplied,
			SystemActionService.IsSessionLocked(), fullscreen, free, fullscreen && (free || _display.HasFullscreenHudTarget()),
			settings.NotificationsInFullscreen, settings.SmartNotificationScreens);
	}

	private string ForegroundProcess => _islandWindows.Count == 0 ? "" : _islandWindows[0].ForegroundWatcher.ForegroundProcessName;

	internal static bool IsFromForegroundChat(NotificationItem item, string processName)
	{
		if (processName.Length == 0) return false;
		var sender = item.Source switch
		{
			NotificationSourceKind.AppAlert => FlashAlertApp(item.SourceKey),
			NotificationSourceKind.System => TaskbarFlashApps.ClassifyToast(item.AppUserModelId, item.AppName, item.Program),
			_ => TaskbarFlashApp.None
		};
		return TaskbarFlashApps.ProcessNames(sender).Contains(processName, StringComparer.OrdinalIgnoreCase);
	}

	private bool QueueWindowsAlert(NotificationItem item, Action? action, NotificationDelivery delivery)
	{
		// Keep the history row, but don't count an active conversation as a missed alert.
		if (delivery == NotificationDelivery.Silent || IsFromForegroundChat(item, ForegroundProcess)) return false;
		if (delivery == NotificationDelivery.Show)
		{
			_pendingHudNotices.Enqueue(new HudNotice(item, action));
			return true;
		}
		if (delivery == NotificationDelivery.MissedInFullscreen && _settingsStore.Current is { FullscreenNotificationSummary: true, NotificationsPanel: true })
		{
			// The entry survives in-place edits and disappears on eviction, dismissal or retraction.
			foreach (var entry in _noticeQueue.Snapshot)
			{
				if (!ReferenceEquals(entry.Item, item)) continue;
				entry.MissedInFullscreen = _summaryPending = true;
				break;
			}
		}
		return false;
	}

	internal static List<string>? TakeMissedAlerts(IReadOnlyList<NoticeEntry> entries, bool show)
	{
		List<string>? keys = null;
		foreach (var entry in entries)
		{
			if (!entry.MissedInFullscreen) continue;
			entry.MissedInFullscreen = false;
			if (show && !entry.Read && entry.SnoozedUntilSeconds is null)
				(keys ??= []).Add(entry.Item.SourceKey);
		}
		return keys;
	}

	private void CheckFullscreenSummary(double now)
	{
		if (!_summaryPending) return;
		bool enabled = _settingsStore.Current is { FullscreenNotificationSummary: true, NotificationsPanel: true } && !Silenced;
		if (enabled && (HasFullscreenIsland() || !_pendingHudNotices.IsEmpty || !_hud.IsIdle(now))) return;
		bool show = enabled && WindowsAlertDelivery() == NotificationDelivery.Show;
		_summaryPending = false;
		if (TakeMissedAlerts(_noticeQueue.Snapshot, show) is not { } keys) return;
		string title = keys.Count == 1 ? GlimbarLocalization.Translate("1 unread notification")
			: GlimbarLocalization.TranslateFormat("{0} unread notifications", keys.Count);
		var summary = new NotificationItem(0, GlimbarLocalization.Translate("Notifications"), "", title,
			GlimbarLocalization.Translate("Click to see what you missed in full screen"), null, NoticeGlyph.Message);
		_pendingHudNotices.Enqueue(new HudNotice(summary, null, SummaryKeys: keys));
	}

	private void ExpandSummary(IslandWindow window, List<string> keys)
	{
		if (!_settingsStore.Current.NotificationsPanel || window.IsHidden || window.IsFullscreenHudOnly) return;
		_noticeScrollOffset = 0;
		_selectedNotice = null;
		foreach (var entry in UpdatePanelNotices())
			if (keys.Contains(entry.Item.SourceKey)) _noticeGroups.Expand(entry);
		window.PanelController.SelectPanel(CardPanel.Notifications);
		window.SetOpenWithGracePeriod(true, _uptimeStopwatch.Elapsed.TotalSeconds, "the notification summary");
		_display.InvalidateIsland();
	}
}
