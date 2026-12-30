using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Agents;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Notifications;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Notifications;

internal sealed partial class NotificationCoordinator
{
	private const double FlashPollFallbackSeconds = 6.0;

	private readonly SystemNotificationFeed _windowsFeed;
	private readonly SystemNotificationMirrorRules _windowsMirror = new();
	private readonly Dictionary<string, (SystemNotificationRecord Record, TaskbarFlashMatch? Match)> _mirroredRecords = new(StringComparer.Ordinal);
	private readonly Dictionary<string, SystemNotificationRecord> _takeoverRetained = new(StringComparer.Ordinal);
	private readonly Lock _windowsAppsGate = new();
	private readonly Dictionary<string, string> _windowsApps = new(StringComparer.OrdinalIgnoreCase);
	private readonly TaskbarFlashNoticeRules _flashRules = new();
	private readonly TaskbarFlashDeduplicator _flashDedup = new();
	private readonly ConcurrentQueue<(string Image, TaskbarFlashSource Source)> _flashImages = new();
	private readonly ConcurrentQueue<MirrorDismissal> _mirrorDismissals = new();
	private HashSet<string>? _ignoredAgentToastKeys;
	private int _flashPollTarget = -1;
	private TaskbarFlashWatcher? _flashWatcher;
	private Func<IReadOnlyList<TaskWindow>?>? _taskbarWindows;
	private Action<TaskbarFlashApp, string?, TaskbarFlashSource?> _activateChat = null!;
	private IReadOnlyList<TaskWindow>? _lastFlashWindows;
	private SystemNotificationRecord[] _visibleWindowsRecords = [];
	private int _windowsAccessValue = (int)SystemNotificationAccessStatus.Unspecified;
	private int _windowsSummaryCount;
	private long _windowsSummaryNewest;
	private int _summaryVersion = -1;
	private IReadOnlyList<string> _summaryBlocked = [];
	private IReadOnlyList<string> _mirrorAppliedBlocked = [];
	private IReadOnlyList<string> _flashBlocked = [];
	private int _mirrorAppliedVersion = -1;
	private int _mirrorBaselinePoll;
	private int _flashSequence;
	private bool _feedActive;
	private bool _mirrorActiveState;
	private volatile bool _flashActiveState;
	private bool _mirrorHideBody;
	private string? _takeoverRestoreProfile;
	private bool _takeoverDesired;
	private volatile bool _takeoverApplied;
	private bool _summaryDirty = true;
	private double _nextFlashWatcherAttemptAt;

	internal event Action? WindowsNotificationsChanged;

	internal SystemNotificationAccessStatus WindowsNotificationAccessStatus =>
		(SystemNotificationAccessStatus)Volatile.Read(ref _windowsAccessValue);

	internal int WindowsNotificationCount => Volatile.Read(ref _windowsSummaryCount);

	internal long WindowsNotificationNewestTicks => Interlocked.Read(ref _windowsSummaryNewest);

	internal IReadOnlyList<SystemNotificationRecord> WindowsNotificationRecords => Volatile.Read(ref _visibleWindowsRecords);

	internal bool WindowsNotificationHideBody => _settingsStore.Current.WindowsNotificationHideBody || _settingsStore.Current.SceneHideNotificationBody;

	internal bool ManagesDoNotDisturb => _takeoverApplied;

	internal bool? WindowsDoNotDisturb => FocusAssistController.ReadFocusAssistMode() is int mode ? mode > 0 : null;

	internal bool TrySetDoNotDisturb(bool enabled)
	{
		// Takeover owns the Windows profile until the original one has been restored.
		if (_takeoverApplied || WindowsDoNotDisturb is not bool current) return false;
		return current == enabled || FocusAssistController.TrySetFocusAssistProfile(enabled
			? FocusAssistController.PriorityOnlyProfile : FocusAssistController.UnrestrictedProfile);
	}

	internal void AttachTaskbar(Func<IReadOnlyList<TaskWindow>?> windows, Action<TaskbarFlashApp, string?, TaskbarFlashSource?> activateChat)
	{
		_taskbarWindows = windows;
		_activateChat = activateChat;
	}

	internal SystemNotificationAccessStatus RefreshWindowsNotificationAccess() => _windowsFeed.GetAccessStatus();

	// Must start on the UI thread: WinRT shows the consent prompt for the calling window.
	internal Task<SystemNotificationAccessStatus> RequestWindowsNotificationAccessAsync() => _windowsFeed.RequestAccessAsync();

	internal IReadOnlyList<SystemNotificationApp> GetWindowsNotificationApps()
	{
		lock (_windowsAppsGate)
		{
			var apps = new List<SystemNotificationApp>(_windowsApps.Count);
			foreach (var pair in _windowsApps)
				apps.Add(new SystemNotificationApp(pair.Key, pair.Value));
			apps.Sort((left, right) =>
			{
				int byName = string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
				return byName != 0 ? byName : string.Compare(left.AppUserModelId, right.AppUserModelId, StringComparison.OrdinalIgnoreCase);
			});
			return apps;
		}
	}

	internal void RequestWindowsNotificationPoll(bool force = false) =>
		_windowsFeed.RequestPoll(_uptimeStopwatch.Elapsed.TotalSeconds, force);

	private void SetWindowsNotificationAccess(SystemNotificationAccessStatus status)
	{
		SystemNotificationAccessStatus previous = WindowsNotificationAccessStatus;
		if (previous == status)
			return;
		Volatile.Write(ref _windowsAccessValue, (int)status);
		_summaryVersion = -1;
		if (status != SystemNotificationAccessStatus.Allowed)
		{
			ClearSummary();
			WindowsNotificationsChanged?.Invoke();
		}
	}

	private void ClearSummary()
	{
		_summaryVersion = -1;
		Volatile.Write(ref _windowsSummaryCount, 0);
		Interlocked.Exchange(ref _windowsSummaryNewest, 0);
		Volatile.Write(ref _visibleWindowsRecords, Array.Empty<SystemNotificationRecord>());
	}

	private void SetMirrorActive(bool active)
	{
		_mirrorActiveState = active;
		if (active)
		{
			_windowsMirror.Reset();
			_flashDedup.Reset();
			_flashPollTarget = -1;
			_mirroredRecords.Clear();
			_takeoverRetained.Clear();
			_mirrorAppliedVersion = -1;
			_mirrorAppliedBlocked = CopyList(_settingsStore.Current.WindowsNotificationBlockedApps);
			_mirrorHideBody = WindowsNotificationHideBody;
			_summaryBlocked = [];
			_summaryDirty = true;
			ClearSummary();
		}
		else
		{
			foreach (string key in _mirroredRecords.Keys.ToArray())
				_noticeQueue.RemoveBySourceKey(key);
			_mirroredRecords.Clear();
			_takeoverRetained.Clear();
			_summaryDirty = true;
			_windowsMirror.Reset();
			_mirrorAppliedVersion = -1;
			ScrubActiveHud();
		}
	}

	private void SetFlashActive(bool active)
	{
		if (_flashActiveState == active && (active == (_flashWatcher is not null)))
			return;
		_flashActiveState = active;
		_lastFlashWindows = null;
		if (active)
		{
			EnsureFlashWatcher();
			return;
		}
		DisposeFlashWatcher();
		_flashDedup.ClearPending();
		while (_flashImages.TryDequeue(out _))
		{
		}
	}

	private void EnsureFlashWatcher()
	{
		if (!_flashActiveState || _flashWatcher is not null)
			return;
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (now < _nextFlashWatcherAttemptAt)
			return;
		try
		{
			_flashWatcher = new TaskbarFlashWatcher();
			_flashWatcher.AppFlashing += OnFlashImage;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar flash watcher unavailable: " + exception.Message);
			_flashWatcher = null;
			_nextFlashWatcherAttemptAt = now + 30.0;
		}
	}

	private void OnFlashImage(string imagePath, TaskbarFlashSource source)
	{
		if (!_flashActiveState || _flashImages.Count >= 64)
			return;
		_flashImages.Enqueue((imagePath, source));
	}

	private void DisposeFlashWatcher()
	{
		TaskbarFlashWatcher? watcher = _flashWatcher;
		_flashWatcher = null;
		if (watcher is null)
			return;
		watcher.AppFlashing -= OnFlashImage;
		watcher.Dispose();
	}

	private void DisposeWindowsNotifications()
	{
		_flashActiveState = false;
		DisposeFlashWatcher();
		_flashDedup.Reset();
		_flashPollTarget = -1;
		_takeoverDesired = false;
		RestoreTakeoverFocusAssist();
	}

	private void UpdateTakeoverFocusAssist(bool wanted)
	{
		if (wanted == _takeoverDesired)
			return;
		_takeoverDesired = wanted;
		if (!wanted)
		{
			RestoreTakeoverFocusAssist();
			return;
		}
		if (_takeoverApplied)
			return;
		if (FocusAssistController.ReadFocusAssistMode() is null)
		{
			AppLogger.Log("Windows notifications: takeover skipped because Focus assist is unavailable");
			return;
		}
		string original = FocusAssistController.ReadFocusAssistProfile()
			?? (FocusAssistController.IsFocusAssistEnabled()
				? FocusAssistController.PriorityOnlyProfile
				: FocusAssistController.UnrestrictedProfile);
		if (!FocusAssistController.TrySetFocusAssistProfile(FocusAssistController.PriorityOnlyProfile))
		{
			AppLogger.Log("Windows notifications: takeover could not turn on Focus assist");
			return;
		}
		_takeoverRestoreProfile = original;
		_takeoverApplied = true;
		AppLogger.Log("Windows notifications: takeover is on and Focus assist is held on");
	}

	private void RestoreTakeoverFocusAssist()
	{
		if (!_takeoverApplied)
			return;
		_takeoverApplied = false;
		string? original = _takeoverRestoreProfile;
		_takeoverRestoreProfile = null;
		if (original is null)
			return;
		bool restored = FocusAssistController.TrySetFocusAssistProfile(original);
		AppLogger.Log("Windows notifications: " + (restored ? "restored the previous Focus assist profile" : "could not restore the previous Focus assist profile"));
	}

	private void TickWindowsNotifications()
	{
		try
		{
			DrainMirrorDismissals();
			double now = _uptimeStopwatch.Elapsed.TotalSeconds;
			var settings = _settingsStore.Current;
			bool needsFeed = settings.WindowsNotificationMirror || settings.UsesTaskbarNotificationFeed;
			if (_feedActive && !needsFeed)
			{
				// Re-enabling the mirror must not diff against a snapshot from before the pause.
				_windowsFeed.SetAccess(SystemNotificationAccessStatus.Unspecified);
				_mirrorBaselinePoll = 0;
			}
			_feedActive = needsFeed;
			_windowsFeed.SetEventsEnabled(needsFeed && settings.WindowsNotificationEvents);
			// On manual enable, baseline from a fresh read, not the bell's possibly older snapshot.
			// A newly granted poll already carries a fresh baseline; do not read it twice.
			if (!_mirrorActiveState && settings.WindowsNotificationMirror && WindowsNotificationAccessStatus == SystemNotificationAccessStatus.Allowed)
				_mirrorBaselinePoll = _windowsFeed.RequestFreshPoll(now);
			var feed = needsFeed ? _windowsFeed.RequestPoll(now) : default;
			SetWindowsNotificationAccess(feed.Access);
			bool allowed = feed.Access == SystemNotificationAccessStatus.Allowed;
			bool wanted = allowed && settings.WindowsNotificationMirror;
			if (wanted != _mirrorActiveState)
				SetMirrorActive(wanted);
			UpdateTakeoverFocusAssist(wanted && settings.WindowsNotificationTakeover);
			// Taskbar flash alerts read the taskbar state or ShellHook, not WinRT, so they do not depend on notification permission.
			bool flashWanted = settings.TaskbarFlashAlerts;
			if (flashWanted != _flashActiveState)
				SetFlashActive(flashWanted);
			else if (flashWanted)
				EnsureFlashWatcher();
			int pollsSeen = -1;
			if (allowed && feed.Records is { } snapshot)
			{
				// A timed-out forced read kept the previous snapshot; it cannot rule out a matching toast.
				pollsSeen = feed.SnapshotPoll;
				ApplyWindowsFeed(snapshot, feed.Version, wanted && feed.SnapshotPoll >= _mirrorBaselinePoll);
			}
			else RemoveBlockedFlashAlerts(settings.WindowsNotificationBlockedApps);
			// Toasts are applied first so a pending flash coalesces with one that arrived in this tick.
			if (flashWanted)
				TickTaskbarFlashes(now, allowed && wanted, pollsSeen);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Windows notifications: " + exception.GetType().Name + ": " + exception.Message);
		}
	}

	internal void ApplyWindowsFeed(IReadOnlyList<SystemNotificationRecord> snapshot, int version, bool mirror)
	{
		var settings = _settingsStore.Current;
		var blocked = settings.WindowsNotificationBlockedApps;
		RemoveBlockedFlashAlerts(blocked);
		bool blockedChanged = !SameList(blocked, _summaryBlocked);
		bool rebuildSummary = _summaryDirty || version != _summaryVersion || blockedChanged;
		bool applyMirror = mirror && (version != _mirrorAppliedVersion || !SameList(blocked, _mirrorAppliedBlocked));
		// Hook detection reads configuration files. Only filter when a consumer will use the result.
		if (rebuildSummary || applyMirror)
			snapshot = DropConnectedAgentToasts(snapshot);
		if (rebuildSummary)
		{
			UpdateSummary(snapshot, blocked);
			if (blockedChanged) _summaryBlocked = CopyList(blocked);
			_summaryVersion = version;
			_summaryDirty = false;
			WindowsNotificationsChanged?.Invoke();
		}
		if (applyMirror)
		{
			_mirrorAppliedBlocked = CopyList(blocked);
			_mirrorAppliedVersion = version;
			ApplyWindowsSnapshot(snapshot, blocked);
		}
		if (WindowsNotificationHideBody != _mirrorHideBody)
		{
			_mirrorHideBody = WindowsNotificationHideBody;
			if (mirror) RefreshMirroredItems();
			if (!rebuildSummary) WindowsNotificationsChanged?.Invoke();
		}
	}

	// Desktop agents that are already connected to Glimbar announce through Glimbar itself; their own Windows toasts are duplicates.
	private IReadOnlyList<SystemNotificationRecord> DropConnectedAgentToasts(IReadOnlyList<SystemNotificationRecord> snapshot)
	{
		HashSet<string>? ignored = null;
		Dictionary<AgentKind, bool>? connected = null;
		List<SystemNotificationRecord>? kept = null;
		for (int index = 0; index < snapshot.Count; index++)
		{
			SystemNotificationRecord record = snapshot[index];
			bool drop = false;
			AgentKind? agent = AgentNotificationApps.Classify(record.AppUserModelId, record.PackageFamilyName, record.Program);
			if (agent is { } kind)
			{
				connected ??= [];
				if (!connected.TryGetValue(kind, out bool isConnected))
				{
					isConnected = _settingsStore.Current.AgentsEnabled && AgentHookConfigurator.HasConfiguredHooks(kind);
					connected[kind] = isConnected;
				}
				drop = isConnected;
			}
			if (!drop)
			{
				kept?.Add(record);
				continue;
			}
			if (kept is null)
			{
				kept = new List<SystemNotificationRecord>(snapshot.Count);
				for (int previous = 0; previous < index; previous++)
					kept.Add(snapshot[previous]);
			}
			string key = record.SourceKey;
			if ((ignored ??= new(StringComparer.Ordinal)).Add(key) && _windowsMirror.IsBaselined && _ignoredAgentToastKeys?.Contains(key) != true)
				AppLogger.Log($"Windows notifications: ignored a toast from a connected {agent} agent ({record.AppUserModelId})");
		}
		_ignoredAgentToastKeys = ignored;
		return kept ?? snapshot;
	}

	private void UpdateSummary(IReadOnlyList<SystemNotificationRecord> snapshot, IReadOnlyList<string> blockedApps)
	{
		var visible = new List<SystemNotificationRecord>();
		int count = 0;
		long newest = 0;
		lock (_windowsAppsGate)
		{
			var seen = new HashSet<string>(StringComparer.Ordinal);
			void Consider(SystemNotificationRecord record)
			{
				if (!SystemNotificationMirrorRules.IsValid(record))
					return;
				if (!seen.Add(record.SourceKey))
					return;
				string aumid = record.AppUserModelId.Trim();
				string name = record.AppName.Trim();
				if (name.Length > 0)
					_windowsApps[aumid] = name;
				else if (!_windowsApps.ContainsKey(aumid))
					_windowsApps[aumid] = aumid;
				if (SystemNotificationApps.IsBlocked(blockedApps, aumid))
					return;
				visible.Add(record);
				count++;
				if (record.CreationTimeUtcTicks > newest)
					newest = record.CreationTimeUtcTicks;
			}
			foreach (SystemNotificationRecord record in snapshot)
				Consider(record);
			foreach (var pair in _takeoverRetained)
				Consider(pair.Value);
		}
		Volatile.Write(ref _visibleWindowsRecords, visible.ToArray());
		Volatile.Write(ref _windowsSummaryCount, count);
		Interlocked.Exchange(ref _windowsSummaryNewest, newest);
	}

	private void ApplyWindowsSnapshot(IReadOnlyList<SystemNotificationRecord> snapshot, IReadOnlyList<string> blockedApps)
	{
		foreach (var pair in _takeoverRetained.ToArray())
		{
			if (!SystemNotificationApps.IsBlocked(blockedApps, pair.Value.AppUserModelId))
				continue;
			_takeoverRetained.Remove(pair.Key);
			_mirroredRecords.Remove(pair.Key);
			_noticeQueue.RemoveBySourceKey(pair.Key);
			_summaryDirty = true;
		}
		IReadOnlyList<SystemNotificationChange> changes = _windowsMirror.Apply(snapshot, blockedApps);
		if (changes.Count == 0)
			return;
		NotificationDelivery? delivery = null;
		foreach (SystemNotificationChange change in changes)
		{
			string key = change.SourceKey;
			switch (change.Kind)
			{
			case SystemNotificationChangeKind.Removed:
				_mirroredRecords.Remove(key);
				_takeoverRetained.Remove(key);
				_noticeQueue.RemoveBySourceKey(key);
				_summaryDirty = true;
				break;
			case SystemNotificationChangeKind.Updated:
				if (_takeoverRetained.ContainsKey(key))
				{
					_takeoverRetained[key] = change.Record;
					_summaryDirty = true;
				}
				_noticeQueue.Upsert(BuildMirroredItem(change.Record), TrackWindowsToast(change));
				break;
			default:
				NotificationItem item = BuildMirroredItem(change.Record);
				Action action = TrackWindowsToast(change);
				if (!_noticeQueue.Upsert(item, action))
					break;
				AppLogger.Log("Windows notifications: mirrored a new toast");
				delivery ??= WindowsAlertDelivery();
				if (QueueWindowsAlert(item, action, delivery.Value))
				{
					if (_takeoverApplied)
						RetainAfterTakeoverRemoval(key, change.Record);
				}
				else if (_takeoverApplied)
				{
					AppLogger.Log($"Windows notifications: kept a new toast in Windows (island hidden={AllIslandsHidden()}, full screen={_islandWindows.Any(window => window.IsFullscreenOrGame)}, focus assist={FocusAssistController.IsFocusAssistEnabled()}, show in full screen={_settingsStore.Current.NotificationsInFullscreen})");
				}
				break;
			}
		}
		ScrubActiveHud();
	}

	private void RetainAfterTakeoverRemoval(string key, SystemNotificationRecord record)
	{
		_takeoverRetained[key] = record;
		_windowsMirror.Dismiss(key);
		_summaryDirty = true;
		AppLogger.Log("Windows notifications: mirrored a toast and removing it from Windows' notification center");
		_ = RemoveFromWindowsAsync(record);
	}

	internal async Task<bool> DismissWindowsNotificationsAsync(IReadOnlyList<SystemNotificationRecord> records)
	{
		bool success = true;
		foreach (var record in records)
		{
			if (!await RemoveFromWindowsAsync(record).ConfigureAwait(false))
			{
				success = false;
				continue;
			}
			// Only the HUD tick owns the mirror and the copies retained after takeover.
			_mirrorDismissals.Enqueue(new(record.SourceKey, record.Id, record.AppUserModelId, RemovedFromWindows: true));
		}
		_windowsFeed.RequestFreshPoll(_uptimeStopwatch.Elapsed.TotalSeconds);
		return success;
	}

	private async Task<bool> RemoveFromWindowsAsync(SystemNotificationRecord record)
	{
		try
		{
			if (await _windowsFeed.RemoveAsync(record).ConfigureAwait(false)) return true;
			AppLogger.Log("Windows notifications: Windows refused to remove a toast");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Windows notifications: removing a mirrored toast failed: " + exception.Message);
		}
		return false;
	}

	private NotificationItem BuildMirroredItem(SystemNotificationRecord record)
	{
		string appName = record.AppName.Length > 0 ? record.AppName : record.AppUserModelId;
		string title = record.Title.Length > 0 ? record.Title : appName;
		string body = WindowsNotificationHideBody ? "" : record.Body;
		return new NotificationItem(record.Id, appName, record.AppUserModelId, title, body, SystemNotificationIconResolver.LoadIcon(record.AppUserModelId, record.PackageFamilyName, record.Program), NoticeGlyph.Message, null, record.PackageFamilyName, record.Program)
		{
			Source = NotificationSourceKind.System,
			SourceKey = record.SourceKey
		};
	}

	private Action TrackWindowsToast(SystemNotificationChange change)
	{
		var record = change.Record;
		var app = TaskbarFlashApps.ClassifyToast(record.AppUserModelId, record.AppName, record.Program);
		var match = _mirroredRecords.GetValueOrDefault(change.SourceKey).Match;
		if (app is TaskbarFlashApp.QQ or TaskbarFlashApp.WeChat) match ??= new TaskbarFlashMatch();
		_mirroredRecords[change.SourceKey] = (record, match);
		if (_flashDedup.ToastObserved(app, _uptimeStopwatch.Elapsed.TotalSeconds, match))
			AppLogger.Log($"Windows notifications: dropped the pending new-message alert for {app} because a Windows toast arrived");
		return () => ActivateWindowsApp(record, match);
	}

	// The bell can also show baseline toasts that were never queued on the island.
	internal void OpenWindowsNotification(SystemNotificationRecord record)
	{
		string key = record.SourceKey;
		foreach (NoticeEntry entry in _noticeQueue.Snapshot)
		{
			if (entry.Item.Source != NotificationSourceKind.System || entry.Item.SourceKey != key) continue;
			ActivateNotice(entry);
			return;
		}
		ActivateWindowsApp(record, null);
	}

	private void ActivateWindowsApp(SystemNotificationRecord record, TaskbarFlashMatch? match)
	{
		var app = TaskbarFlashApps.ClassifyToast(record.AppUserModelId, record.AppName, record.Program);
		// AppsFolder may start a second login window instead of restoring the signed-in client.
		if (app is TaskbarFlashApp.QQ or TaskbarFlashApp.WeChat)
		{
			string hint = string.IsNullOrWhiteSpace(record.Program) ? record.AppUserModelId : record.Program;
			_activateChat(app, hint, match?.Source);
			return;
		}
		SystemNotificationLauncher.TryOpen(record.AppUserModelId, record.PackageFamilyName, record.Program);
	}

	private void RefreshMirroredItems()
	{
		foreach (var entry in _noticeQueue.Snapshot)
			if (entry.Item.Source == NotificationSourceKind.System && _mirroredRecords.TryGetValue(entry.Item.SourceKey, out var mirrored))
				_noticeQueue.Upsert(BuildMirroredItem(mirrored.Record), entry.Action);
		ScrubActiveHud();
	}

	// Hide-body changes, mirror shutdown, retractions and app blocking must also reach toasts that are already on screen.
	private void ScrubActiveHud()
	{
		SelectableList<HudNotice> visible = Volatile.Read(in _visibleHudNotices);
		if (visible.Count == 0)
			return;
		IReadOnlyList<string> blocked = _settingsStore.Current.WindowsNotificationBlockedApps;
		HudNotice? selected = visible.Current;
		var kept = new List<HudNotice>(visible.Count);
		bool changed = false;
		foreach (HudNotice notice in visible.Items)
		{
			NotificationItem item = notice.Item;
			if (item.Source == NotificationSourceKind.System)
			{
				if (!_mirrorActiveState || item.SourceKey.Length == 0 || !_mirroredRecords.TryGetValue(item.SourceKey, out var mirrored))
				{
					changed = true;
					continue;
				}
				// Reuse the history item. A different toast arriving must not animate this one again.
				var entry = _noticeQueue.Snapshot.FirstOrDefault(row => row.Item.SourceKey == item.SourceKey);
				if (entry != null && !ReferenceEquals(entry.Item, item))
				{
					kept.Add(notice with { Item = entry.Item, OnClick = notice.OnClick == null ? null : entry.Action });
					changed = true;
				}
				else if (entry == null)
				{
					// The bounded history may evict a banner the user is still reading.
					string body = WindowsNotificationHideBody ? "" : mirrored.Record.Body;
					kept.Add(body == item.Body ? notice : notice with { Item = item with { Body = body } });
					changed |= body != item.Body;
				}
				else kept.Add(notice);
				continue;
			}
			if (IsBlockedFlashAlert(item, blocked))
			{
				changed = true;
				continue;
			}
			kept.Add(notice);
		}
		if (!changed)
			return;
		if (kept.Count == 0)
		{
			Volatile.Write(ref _visibleHudNotices, SelectableList<HudNotice>.Empty);
			_hud.DismissNotification();
			return;
		}
		int index = selected is null ? 0 : kept.FindIndex(candidate => ReferenceEquals(candidate, selected)
			|| (selected.Item.SourceKey.Length > 0 && string.Equals(candidate.Item.SourceKey, selected.Item.SourceKey, StringComparison.Ordinal)));
		var next = new SelectableList<HudNotice>(kept, index < 0 ? Math.Min(visible.Index, kept.Count - 1) : index);
		double now = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (index < 0 && _hud.IsNotificationVisible(now)) PresentNotice(next, now);
		else Volatile.Write(ref _visibleHudNotices, next);
	}

	private void RemoveBlockedFlashAlerts(IReadOnlyList<string> blocked)
	{
		if (SameList(blocked, _flashBlocked))
			return;
		_flashBlocked = CopyList(blocked);
		foreach (NoticeEntry entry in _noticeQueue.Snapshot)
			if (IsBlockedFlashAlert(entry.Item, blocked))
				_noticeQueue.RemoveBySourceKey(entry.Item.SourceKey);
		ScrubActiveHud();
	}

	private static bool IsBlockedFlashAlert(NotificationItem item, IReadOnlyList<string> blocked) =>
		item.Source == NotificationSourceKind.AppAlert && TaskbarFlashApps.IsBlocked(FlashAlertApp(item.SourceKey), blocked);

	private static TaskbarFlashApp FlashAlertApp(string sourceKey)
	{
		if (string.IsNullOrEmpty(sourceKey) || !sourceKey.StartsWith(NotificationSourceKeys.AppAlertPrefix, StringComparison.Ordinal))
			return TaskbarFlashApp.None;
		string identity = NotificationSourceKeys.GroupPrefix(sourceKey)[NotificationSourceKeys.AppAlertPrefix.Length..];
		return TaskbarFlashApps.Classify(identity);
	}

	private void ForgetNoticeEntry(NoticeEntry entry)
	{
		if (entry.Item.Source != NotificationSourceKind.System || entry.Item.SourceKey.Length == 0)
			return;
		_mirrorDismissals.Enqueue(new MirrorDismissal(entry.Item.SourceKey, entry.Item.Id, entry.Item.AppUserModelId));
	}

	private void DrainMirrorDismissals()
	{
		while (_mirrorDismissals.TryDequeue(out MirrorDismissal dismissal))
		{
			if (!_mirroredRecords.TryGetValue(dismissal.SourceKey, out var mirrored))
				continue;
			var record = mirrored.Record;
			if (record.Id != dismissal.Id || !string.Equals(record.AppUserModelId, dismissal.AppUserModelId, StringComparison.OrdinalIgnoreCase))
				continue;
			_mirroredRecords.Remove(dismissal.SourceKey);
			if (_takeoverRetained.Remove(dismissal.SourceKey))
				_summaryDirty = true;
			_windowsMirror.Dismiss(dismissal.SourceKey);
			if (dismissal.RemovedFromWindows)
				_noticeQueue.RemoveBySourceKey(dismissal.SourceKey);
			else
				_ = RemoveFromWindowsAsync(record);
		}
	}

	// pollsSeen comes from the same locked read as the mirrored snapshot: a forced read that finished
	// after this tick's snapshot was taken must wait one more tick so its toast can cancel the flash.
	private void TickTaskbarFlashes(double now, bool toastMirrorActive, int pollsSeen)
	{
		IReadOnlyList<TaskWindow>? windows = _taskbarWindows?.Invoke();
		if (windows is not null)
		{
			while (_flashImages.TryDequeue(out _))
			{
			}
			// The shell reuses its snapshot only while all window state, including flashing, is equal.
			if (!ReferenceEquals(windows, _lastFlashWindows))
				ObserveWindowFlashes(windows, now, toastMirrorActive);
		}
		else
		{
			while (_flashImages.TryDequeue(out var flash))
			{
				TaskbarFlashApp app = TaskbarFlashApps.Classify(flash.Image);
				if (app != TaskbarFlashApp.None && _flashRules.ObserveHook(app, now))
					ObserveTaskbarFlash(app, flash.Image, flash.Source, now, toastMirrorActive);
			}
		}
		_lastFlashWindows = windows;
		if (!toastMirrorActive)
		{
			_flashPollTarget = -1;
			PublishPendingFlashAlerts(_flashDedup.TakePending());
		}
		else if (_flashPollTarget == 0)
		{
			// One fresh read covers every rising edge observed in this tick.
			_flashPollTarget = _windowsFeed.RequestFreshPoll(now);
		}
		else if (_flashPollTarget > 0 && pollsSeen >= _flashPollTarget)
		{
			_flashPollTarget = -1;
			PublishPendingFlashAlerts(_flashDedup.TakePending());
		}
		PublishPendingFlashAlerts(_flashDedup.TakeExpired(now, FlashPollFallbackSeconds));
	}

	internal void ObserveWindowFlashes(IReadOnlyList<TaskWindow> windows, double now, bool toastMirrorActive)
	{
		var flashing = new List<TaskbarFlashApp>();
		var hints = new Dictionary<TaskbarFlashApp, TaskWindow?>();
		foreach (TaskWindow window in windows)
		{
			if (!window.IsFlashing)
				continue;
			TaskbarFlashApp app = TaskbarFlashApps.Classify(window.AppKey);
			if (app == TaskbarFlashApp.None) continue;
			if (hints.TryAdd(app, window)) flashing.Add(app);
			else hints[app] = null; // Two flashing windows do not identify a single account.
		}
		foreach (TaskbarFlashApp app in _flashRules.Observe(flashing, now))
		{
			var window = hints[app];
			var source = window != null && Win32NativeApi.GetWindowThreadProcessId(window.Handle, out uint pid) != 0 && pid != 0
				? new TaskbarFlashSource(window.Handle, pid) : null;
			ObserveTaskbarFlash(app, window?.AppKey, source, now, toastMirrorActive);
		}
	}

	private void ObserveTaskbarFlash(TaskbarFlashApp app, string? hint, TaskbarFlashSource? source, double now, bool toastMirrorActive)
	{
		if (TaskbarFlashApps.IsBlocked(app, _settingsStore.Current.WindowsNotificationBlockedApps))
			return;
		TaskbarFlashDecision decision = _flashDedup.FlashObserved(app, hint, now, toastMirrorActive, source);
		if (decision == TaskbarFlashDecision.PublishNow)
			PublishFlashAlert(app, hint, source);
		else if (decision == TaskbarFlashDecision.WaitForToast)
			_flashPollTarget = 0;
	}

	private void PublishPendingFlashAlerts(IReadOnlyList<PendingFlashAlert> pending)
	{
		foreach (PendingFlashAlert alert in pending)
			PublishFlashAlert(alert.App, alert.Hint, alert.Source);
	}

	private void PublishFlashAlert(TaskbarFlashApp app, string? hint, TaskbarFlashSource? source)
	{
		if (TaskbarFlashApps.IsBlocked(app, _settingsStore.Current.WindowsNotificationBlockedApps))
			return;
		string identity = TaskbarFlashApps.DisplayNameKey(app);
		string appName = GlimbarLocalization.Translate(identity);
		string body = GlimbarLocalization.Translate("New message");
		uint sequence = unchecked((uint)Interlocked.Increment(ref _flashSequence));
		NotificationItem item = new NotificationItem(0u, appName, "", appName, body, LoadFlashIcon(app, hint), NoticeGlyph.Message, null, "", "")
		{
			Source = NotificationSourceKind.AppAlert,
			SourceKey = NotificationSourceKeys.ForAppAlert(TaskbarFlashApps.IdentityKey(app), sequence)
		};
		void Open() => _activateChat(app, hint, source);
		if (!_noticeQueue.Upsert(item, Open))
			return;
		QueueWindowsAlert(item, Open, WindowsAlertDelivery());
	}

	private static SKImage? LoadFlashIcon(TaskbarFlashApp app, string? hint)
	{
		if (!string.IsNullOrWhiteSpace(hint) && SystemNotificationIconResolver.LoadIcon(hint) is { } hinted)
			return hinted;
		foreach (string processName in TaskbarFlashApps.ProcessNames(app))
		{
			if (SystemNotificationIconResolver.LoadIcon(processName) is { } icon)
				return icon;
		}
		return null;
	}

	private static bool SameList(IReadOnlyList<string> left, IReadOnlyList<string> right)
	{
		if (ReferenceEquals(left, right))
			return true;
		if (left.Count != right.Count)
			return false;
		for (int index = 0; index < left.Count; index++)
			if (!string.Equals(left[index], right[index], StringComparison.OrdinalIgnoreCase))
				return false;
		return true;
	}

	private static IReadOnlyList<string> CopyList(IReadOnlyList<string>? list) =>
		list is null || list.Count == 0 ? Array.Empty<string>() : list.ToArray();

	private readonly record struct MirrorDismissal(string SourceKey, uint Id, string AppUserModelId, bool RemovedFromWindows = false);
}
