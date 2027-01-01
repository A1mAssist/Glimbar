using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Shelf;
using Glimbar.App.Runtime;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Notifications;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Notifications;

internal sealed partial class NotificationCoordinator : IDisposable
{
	private const double SnoozeSeconds = 600.0;
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly float _hudSeconds;
	private readonly float _notificationSeconds;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly HudCoordinator _hud;
	private DisplayCoordinator _display = null!;
	private FrameLoopCoordinator _frameLoop = null!;
	private ShelfCoordinator _shelf = null!;
	private CaptureCoordinator _capture = null!;
	private readonly NotificationRateLimiter _notificationRateLimiter = new();
	private readonly NoticeQueue _noticeQueue = new();
	private readonly NoticeGroupState _noticeGroups = new();
	private IReadOnlyList<NoticeEntry>? _panelNoticeSource;
	private double _nextNoticeWakeAt;
	private readonly ConcurrentQueue<HudNotice> _pendingHudNotices = new();
	private SelectableList<HudNotice> _visibleHudNotices = SelectableList<HudNotice>.Empty;
	private NoticeEntry? _selectedNotice;
	private (SKPoint Press, float From)? _noticePressState;
	private float _noticeScrollOffset;
	private int _hudWheelRemainder;
	private double _lastHudNoticeSelectionAt = double.NegativeInfinity;
	private double _lastHudNoticeArrivalAt = double.NegativeInfinity;
	private Func<SKImage, bool>? _isHudNoticeImage;
	private volatile bool _showCaptureWarning;

	internal NotificationCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		float hudSeconds,
		float notificationSeconds,
		IReadOnlyList<IslandWindow> islandWindows,
		HudCoordinator hud,
		SystemNotificationFeed? windowsFeed = null,
		TakeoverNotificationHistoryStore? takeoverHistory = null,
		NotificationTakeoverSession? takeoverSession = null)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_hudSeconds = hudSeconds;
		_notificationSeconds = notificationSeconds;
		_islandWindows = islandWindows;
		_hud = hud;
		_windowsFeed = windowsFeed ?? new();
		_takeoverHistory = takeoverHistory;
		_takeoverSession = takeoverSession;
		_takeoverHistory?.Load();
		SyncTakeoverHistory();
		_noticeQueue.NoticeEnqueued += OnNoticeInserted;
	}

	internal void AttachCollaborators(
		DisplayCoordinator display,
		FrameLoopCoordinator frameLoop,
		ShelfCoordinator shelf,
		CaptureCoordinator capture)
	{
		_display = display;
		_frameLoop = frameLoop;
		_shelf = shelf;
		_capture = capture;
		_noticeQueue.Changed += InvalidateIsland;
		_windowsFeed.Changed += _display.RedrawPrimaryIsland;
	}

	private void InvalidateIsland() => _display.InvalidateIsland();

	internal readonly record struct HudNoticeSnapshot(NotificationItem? Current, int Index, int Count);

	internal float ScrollOffset => _noticeScrollOffset;

	// A new row is inserted on top. If the reader has scrolled into older rows, move the offset with
	// them instead of jumping back to the top; 44 DIP card + 7 DIP gap in NotificationPainter.Panel.
	private void OnNoticeInserted()
	{
		if (_noticeScrollOffset <= 0.5f)
		{
			_noticeScrollOffset = 0f;
			return;
		}
		_noticeScrollOffset += 51f;
	}

	private bool AllIslandsHidden() => _islandWindows.Count == 0 || _islandWindows.All(window => window.IsHidden);

	private bool AnyNormalIslandVisible() => _islandWindows.Any(window => !window.IsHidden && !window.IsFullscreenHudOnly
		&& (!window.IsGame || _settingsStore.Current.NotificationsInGames));

	internal NoticeEntry? SelectedNotice => _selectedNotice;

	internal IReadOnlyDictionary<string, int> NoticeFronts => _noticeGroups.Positions;

	internal IReadOnlySet<string> NoticeExpanded => _noticeGroups.Expanded;

	internal NotificationItem? CurrentHudNotification => Volatile.Read(in _visibleHudNotices).Current?.Item;

	internal HudNoticeSnapshot HudNotices
	{
		get
		{
			SelectableList<HudNotice> notices = Volatile.Read(in _visibleHudNotices);
			return new HudNoticeSnapshot(notices.Current?.Item, notices.Index, notices.Count);
		}
	}

	internal bool CaptureWarning
	{
		get => _showCaptureWarning;
		set => _showCaptureWarning = value;
	}

	internal (bool Allowed, bool RateLimited) TryAcquireNotification(string key, double timestamp)
	{
		bool allowed = _notificationRateLimiter.TryAcquire(key, timestamp);
		return (allowed, _notificationRateLimiter.RateLimited);
	}

	internal void Enqueue(NotificationItem notification, Action? onClick = null) =>
		_noticeQueue.Enqueue(notification, onClick);

	internal void EnqueueHudNotice(NotificationItem notification, Action? onClick, float seconds = 0f)
	{
		if (Silenced || _islandWindows.Count == 0 || _display.HiddenByUser) return;
		if (notification.Source is NotificationSourceKind.System or NotificationSourceKind.AppAlert)
		{
			QueueWindowsAlert(notification, onClick, WindowsAlertDelivery());
			return;
		}
		if (!AnyNormalIslandVisible() && !_display.CanRevealFullscreenHud(HudKind.Notification, notification.Source))
			return;
		_pendingHudNotices.Enqueue(new HudNotice(notification, onClick, seconds));
		_display.InvalidateIsland();
	}

	internal void Publish(NotificationItem notification, Action? onClick, float seconds = 0f)
	{
		// Same SourceKey means this notice is only being refreshed in place: keep its place and do not pop again.
		if (_noticeQueue.Upsert(notification, onClick))
			EnqueueHudNotice(notification, onClick, seconds);
	}

	internal void Show(string title, string body, Action? onClick = null, float scale = 0f, NoticeGlyph glyph = NoticeGlyph.None)
	{
		NotificationItem notification = new NotificationItem(0u, title, "", title, body, null, glyph, null, "", "");
		Publish(notification, onClick, scale);
	}

	internal void ShowCaptureSaved(string path, string label, string folder)
	{
		if (_settingsStore.Current.CapturesToShelf)
		{
			_shelf.AddIncomingFile(path);
		}
		if (folder == "Videos\\Glimbar" && _capture.OpenRecordingLauncher(_islandWindows[0]))
		{
			return;
		}
		bool showGlassWarning = folder != "Videos\\Glimbar" && _showCaptureWarning;
		if (showGlassWarning)
		{
			_showCaptureWarning = false;
		}
		Task.Run(async () =>
		{
			string text = await MediaFileClassifier.DescribeMediaFile(path);
			string savedMessage = showGlassWarning ? CaptureCoordinator.GetCaptureGlassWarning() : text.Length > 0
				? GlimbarLocalization.TranslateFormat("{0}, in {1}. Click to open.", text, folder)
				: GlimbarLocalization.TranslateFormat("In {0}. Click to open.", folder);
			Show(GlimbarLocalization.TranslateFormat("{0} saved", GlimbarLocalization.Translate(label)), savedMessage, () =>
			{
				OpenPath(path);
			}, _hudSeconds + 4f, NoticeGlyph.Camera);
		});
	}

	internal static void OpenPath(string path)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Could not open " + path + ": " + exception.Message);
		}
	}

	internal void HandleNotifyRequest(NotifyRequest request)
	{
		if (!_notificationRateLimiter.TryAcquire("notify-script", _uptimeStopwatch.Elapsed.TotalSeconds))
		{
			if (_notificationRateLimiter.RateLimited)
				AppLogger.Log("Notify endpoint: rate limited");
			return;
		}
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Script"), "", request.Title, request.Body, null, NoticeGlyph.Script, null, "", "")
		{
			Source = NotificationSourceKind.Script
		};
		Publish(notification, null, request.Seconds);
	}

	internal void HandleClipboardCopied()
	{
		_frameLoop.Post(() =>
		{
			if (_settingsStore.Current.ClipboardCopiedPeek && !_islandWindows.Any(window => window.PanelController.Mode == IslandMode.Expanded))
			{
				_hud.Show(HudKind.Copied, 1.2f, GlimbarLocalization.Translate("Copied"));
			}
		});
	}

	internal IReadOnlyList<NoticeEntry> UpdatePanelNotices()
	{
		IReadOnlyList<NoticeEntry> snapshot = _noticeQueue.Snapshot;
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		// Upsert, removal and action changes all publish a new queue snapshot. Time alone can end a snooze.
		if (ReferenceEquals(_panelNoticeSource, snapshot) && now < _nextNoticeWakeAt)
			return _noticeGroups.Entries;
		double nextWake = double.PositiveInfinity;
		List<NoticeEntry>? filtered = null;
		for (int index = 0; index < snapshot.Count; index++)
		{
			NoticeEntry entry = snapshot[index];
			if (entry.SnoozedUntilSeconds is { } until && until > now)
			{
				nextWake = Math.Min(nextWake, until);
				if (filtered is null)
				{
					filtered = new(snapshot.Count - 1);
					for (int i = 0; i < index; i++) filtered.Add(snapshot[i]);
				}
				continue;
			}
			filtered?.Add(entry);
			if (entry.Actions is null) CreateNoticeActions(entry);
		}
		_panelNoticeSource = snapshot;
		_nextNoticeWakeAt = nextWake;
		return _noticeGroups.Update(filtered ?? snapshot);
	}

	internal NoticeEntry? GetHoveredNotice()
	{
		foreach (var window in _islandWindows)
		{
			var hit = GetNoticeHit(window);
			if (hit.Kind is IslandHit.NoticeItem or IslandHit.NoticeRemove or IslandHit.NoticeOpen
				or IslandHit.NoticeRead or IslandHit.NoticeSnooze or IslandHit.NoticeIcon
				&& _noticeGroups.At(hit.Index) is { } entry)
				return entry;
		}
		return null;
	}

	internal bool ScrollGroup(IslandWindow window, int delta)
	{
		var hit = GetNoticeHit(window);
		if (hit.Kind is not (IslandHit.NoticeItem or IslandHit.NoticeIcon or IslandHit.NoticeStackPrevious or IslandHit.NoticeStackNext)
			|| _noticeGroups.At(hit.Index) is not { } entry || !window.Renderer.IsCollapsedNoticeStack(entry))
			return false;

		// A partial step still belongs to the hovered stack. Do not scroll the panel behind it.
		MoveNoticeStack(entry, _noticeGroups.ConsumeWheelDelta(delta));
		return true;
	}

	internal void HandleClick(IslandWindow window, Hit hit)
	{
		if (_noticeGroups.At(hit.Index) is not { } entry)
			return;

		switch (hit.Kind)
		{
			case IslandHit.NoticeItem:
				ToggleNoticeDetails(window.Renderer, entry);
				break;
			case IslandHit.NoticeIcon:
			case IslandHit.NoticeOpen:
				ActivateNotice(entry);
				break;
			case IslandHit.NoticeRead:
				RunNoticeAction(entry, "read");
				break;
			case IslandHit.NoticeSnooze:
				RunNoticeAction(entry, "snooze");
				break;
			case IslandHit.NoticeRemove:
				RemoveNotice(entry);
				break;
			case IslandHit.NoticeStackPrevious:
			case IslandHit.NoticeStackNext:
				MoveNoticeStack(entry, hit.Kind == IslandHit.NoticeStackPrevious ? -1 : 1);
				break;
			case IslandHit.NoticeStackCollapse:
				_noticeGroups.Collapse(entry);
				_selectedNotice = null;
				break;
		}
	}

	internal void RemoveNotice(NoticeEntry entry)
	{
		if (ReferenceEquals(entry, _selectedNotice))
			_selectedNotice = null;
		ForgetNoticeEntry(entry);
		_noticeQueue.Remove(entry);
	}

	private void CreateNoticeActions(NoticeEntry entry)
	{
		var actions = new List<NoticeAction>(4);
		if (entry.Action is { } open)
			actions.Add(new NoticeAction("open", "Open", open));
		if (!entry.Read)
			actions.Add(new NoticeAction("read", "Read", () => MarkNoticeRead(entry)));
		actions.Add(new NoticeAction("snooze", "Snooze 10m", () => SnoozeNotice(entry)));
		actions.Add(new NoticeAction("remove", "Remove", () => RemoveNotice(entry)));
		entry.Actions = actions;
	}

	private void MarkNoticeRead(NoticeEntry entry)
	{
		entry.Read = true;
		entry.Actions = null;
		_noticeQueue.Refresh();
	}

	private void SnoozeNotice(NoticeEntry entry)
	{
		if (ReferenceEquals(entry, _selectedNotice))
			_selectedNotice = null;
		entry.MissedInFullscreen = false;
		entry.SnoozedUntilSeconds = _uptimeStopwatch.Elapsed.TotalSeconds + SnoozeSeconds;
		entry.Actions = null;
		_noticeQueue.Refresh();
	}

	private static void RunNoticeAction(NoticeEntry entry, string id)
	{
		if (entry.Actions is not { } actions)
			return;
		foreach (NoticeAction action in actions)
		{
			if (!string.Equals(action.Id, id, StringComparison.Ordinal))
				continue;
			action.Invoke();
			return;
		}
	}

	internal void Clear()
	{
		_selectedNotice = null;
		foreach (NoticeEntry entry in _noticeQueue.Snapshot)
			ForgetNoticeEntry(entry);
		_noticeQueue.Clear();
	}

	internal void DragScrollbar(IslandWindow window, float y)
	{
		if (_noticePressState is not { } drag || drag.Press != window.PressOrigin)
		{
			drag = (window.PressOrigin, _noticeScrollOffset);
			_noticePressState = drag;
		}
		_noticeScrollOffset = window.Renderer.DragNoticeScroll(drag.Press.Y, y, drag.From);
	}

	internal void HandleScrollbarClick(IslandWindow window, float y)
	{
		if (_noticePressState?.Press != window.PressOrigin)
			_noticeScrollOffset = window.Renderer.PageNoticeScroll(y, _noticeScrollOffset);
		_noticePressState = null;
	}

	internal void ScrollPanel(int delta, float contentHeight, float viewportHeight)
	{
		_noticeScrollOffset = ScrollGeometry.ScrollByWheel(_noticeScrollOffset, delta, 52f, contentHeight, viewportHeight);
	}

	internal bool CanMoveHudSelection(int direction) =>
		Volatile.Read(in _visibleHudNotices).CanMoveSelection(direction);

	internal void Swipe(int direction) => SelectNotice(direction);

	internal void HandleHudWheel(int delta) => AccumulateNoticeWheel(delta);

	internal void ProcessHudQueue(double? frameTime = null)
	{
		double now = frameTime ?? _uptimeStopwatch.Elapsed.TotalSeconds;
		if (!_settingsStore.Current.NotificationMuteMenu && _mute.Active(now)) _mute.Clear();
		TickWindowsNotifications();
		bool changedSnooze = false;
		IReadOnlyList<NoticeEntry> snapshot = _noticeQueue.Snapshot;
		for (int i = 0; i < snapshot.Count; i++)
		{
			NoticeEntry entry = snapshot[i];
			if (entry.SnoozedUntilSeconds is not { } until || until > now)
				continue;
			entry.SnoozedUntilSeconds = null;
			entry.Actions = null;
			changedSnooze = true;
			EnqueueHudNotice(entry.Item, entry.Action);
		}
		if (changedSnooze)
		{
			_noticeQueue.Refresh();
		}
		CheckFullscreenSummary(now);
		bool silenced = Silenced;
		if (silenced)
		{
			_hud.DismissNotification();
			if (!_pendingHudNotices.IsEmpty) _pendingHudNotices.Clear();
			if (_visibleHudNotices.Count != 0) Volatile.Write(ref _visibleHudNotices, SelectableList<HudNotice>.Empty);
		}
		var notices = _visibleHudNotices;
		bool visible = _hud.IsNotificationVisible(now);
		bool wasReading = _hud.NotificationPaused;
		if (visible) _hud.UpdateNotificationHover(now, PointerOnNotice());
		double remaining = _hud.Remaining(now);
		bool waiting = notices.Count > 0 && (notices.Items[0].Waiting || notices.Current is { Waiting: true });
		bool canPresent = _hud.CommitRequest(now, HasExpandedCard(), waiting || !_pendingHudNotices.IsEmpty);
		if (silenced) return;
		if (visible && !_hud.IsNotificationVisible(now) && notices.Current is { } interrupted)
		{
			notices = notices.ReplaceItem(interrupted, interrupted with { Waiting = true, ResumeSeconds = (float)Math.Max(0.8, remaining) });
			Volatile.Write(ref _visibleHudNotices, notices);
			waiting = true;
		}
		UpdateHudNotices(now, notices, waiting, canPresent && !wasReading);
	}

	private bool HasExpandedCard()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
			if (_islandWindows[i] is { IsHidden: false, IsOpen: true, PanelController.Mode: IslandMode.Expanded })
				return true;
		return false;
	}

	private void UpdateHudNotices(double now, SelectableList<HudNotice> notices, bool waiting, bool canPresent)
	{
		bool visible = _hud.IsNotificationVisible(now);
		double sinceLast = now - _lastHudNoticeArrivalAt;
		if (_pendingHudNotices.IsEmpty)
		{
			if (waiting && canPresent && !visible)
			{
				// Focus may have changed while the pointer held the previous banner open.
				string foreground = ForegroundProcess;
				int first = notices.Items[0].Waiting ? 0 : notices.Index;
				int next = first;
				while (next < notices.Count && notices.Items[next].Waiting && IsFromForegroundChat(notices.Items[next].Item, foreground))
					next++;
				if (next == notices.Count || !notices.Items[next].Waiting)
					Volatile.Write(ref _visibleHudNotices, SelectableList<HudNotice>.Empty);
				else if (next == first)
					PresentNotice(notices with { Index = next }, now);
				else
					PresentNotice(new(notices.Items.Skip(next).ToArray(), 0), now);
			}
			else if (!waiting && notices.Count > 0 && _hud.VisibleUntil <= now && sinceLast > 1 &&
				_islandWindows.All(window => window.PanelController.HudProgress < 0.001f))
				Volatile.Write(ref _visibleHudNotices, SelectableList<HudNotice>.Empty);
			return;
		}

		// Keep the item under the pointer (including its click action) through the resumed countdown.
		bool hold = !canPresent || (waiting && visible);
		bool continueStack = visible || waiting || sinceLast < 1;
		while (_pendingHudNotices.TryDequeue(out var incoming))
		{
			if (hold)
				notices = notices.Prepend(incoming with { Waiting = true }, keepSelection: true);
			else if (continueStack && notices.Current is { SummaryKeys: null } && incoming.SummaryKeys == null)
				notices = notices.Prepend(incoming);
			else
				notices = SelectableList<HudNotice>.FromSingleItem(incoming);
			continueStack = true;
		}
		_lastHudNoticeArrivalAt = now;
		if (hold) Volatile.Write(ref _visibleHudNotices, notices);
		else PresentNotice(notices, now);
	}

	private bool PointerOnNotice()
	{
		for (int i = 0; i < _islandWindows.Count; i++)
			if (_islandWindows[i] is { IsHidden: false, IsPointerOverNotification: true } window && CanPresentOn(window))
				return true;
		return false;
	}

	internal void DisposeRetiredIcons() =>
		_noticeQueue.DisposeRetiredIcons(_isHudNoticeImage ??= IsHudNoticeImage);

	internal void ActivateHudNotice(IslandWindow window)
	{
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		var visible = Volatile.Read(in _visibleHudNotices);
		if (!_hud.IsNotificationVisible(now) || visible.Current is not { } notice || !ReferenceEquals(window.HudNotification, notice.Item))
			return;

		_hud.DismissNotification();
		if (notice.SummaryKeys is { } keys) ExpandSummary(window, keys);
		else window.CloseUntilPointerLeaves();
		if (notice.OnClick is { } action)
		{
			// Consume the callback before dispatching it. Opening a window can re-enter input handling.
			Volatile.Write(ref _visibleHudNotices, visible.ReplaceItem(notice, notice with { OnClick = null }));
			action();
		}
	}

	public void Dispose()
	{
		_mute.Clear();
		if (_display != null) _windowsFeed.Changed -= _display.RedrawPrimaryIsland;
		_windowsFeed.Dispose();
		DisposeWindowsNotifications();
		_takeoverHistory?.FlushAsync().GetAwaiter().GetResult();
		CurrentHudNotification?.Icon?.Dispose();
	}

	private static Hit GetNoticeHit(IslandWindow window)
	{
		if (window.PanelController.CurrentPanel != CardPanel.Notifications ||
			window.Renderer.Pointer is not { } pointer)
			return default;

		return window.Renderer.HitTest(pointer.X, pointer.Y);
	}

	private void MoveNoticeStack(NoticeEntry entry, int steps)
	{
		if (_noticeGroups.Move(entry, steps))
		{
			_selectedNotice = null;
			_display.InvalidateIsland();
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
		if (!_hud.IsNotificationVisible(now)) return;

		var selected = _visibleHudNotices.MoveSelection(direction);
		if (ReferenceEquals(selected, _visibleHudNotices)) return;

		_lastHudNoticeSelectionAt = now;
		PresentNotice(selected, now);
		_display.InvalidateIsland();
	}

	private void PresentNotice(SelectableList<HudNotice> selected, double now)
	{
		if (selected.Current is not { } notice) return;
		if (notice.Waiting) selected = selected.ReplaceItem(notice, notice with { Waiting = false, ResumeSeconds = 0 });
		Volatile.Write(ref _visibleHudNotices, selected);
		_hudWheelRemainder = 0;
		bool longer = _settingsStore.Current.LongerNotices;
		float duration = notice.Seconds > 0 ? SettingValueCoercion.CoerceScale(notice.Seconds, longer)
			: longer ? 4f : _notificationSeconds;
		_hud.PresentNotification(now, notice.ResumeSeconds > 0 ? notice.ResumeSeconds : duration, notice.Item.Source);
	}

	private bool IsHudNoticeImage(SKImage image) =>
		Volatile.Read(in _visibleHudNotices).Items.Any(notice => ReferenceEquals(notice.Item.Icon, image));

	private void ToggleNoticeDetails(IslandRenderer renderer, NoticeEntry entry)
	{
		if (renderer.IsCollapsedNoticeStack(entry))
		{
			_noticeGroups.Expand(entry);
			_selectedNotice = null;
		}
		else if (ReferenceEquals(entry, _selectedNotice))
		{
			_selectedNotice = null;
		}
		else if (renderer.HasTruncatedNoticeText(entry))
		{
			_selectedNotice = entry;
			_noticeScrollOffset = renderer.GetExpandedNoticeOffset(entry, _noticeScrollOffset) ?? _noticeScrollOffset;
		}
		else
		{
			ActivateNotice(entry);
		}
	}

	internal NoticeQueue Queue => _noticeQueue;
	internal static void ActivateNotice(NoticeEntry entry)
	{
		if (entry.Action is { } onClick)
			onClick();
	}

	private sealed record HudNotice(NotificationItem Item, Action? OnClick, float Seconds = 0, List<string>? SummaryKeys = null,
		bool Waiting = false, float ResumeSeconds = 0);
}
