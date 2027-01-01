using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.Core.Notifications;

namespace Glimbar.App.Features.Notifications;

internal sealed partial class NotificationCoordinator
{
	private readonly TakeoverNotificationHistoryStore? _takeoverHistory;
	private IReadOnlyList<SystemNotificationRecord>? _historySnapshot;
	private readonly ConcurrentQueue<(SystemNotificationRecord Record, bool Saved)> _historyCompletions = new();
	private readonly ConcurrentDictionary<string, byte> _clearingWindowsKeys = new(StringComparer.Ordinal);
	private double _nextHistoryPrune;

	private void SyncTakeoverHistory()
	{
		if (_takeoverHistory is not { } history || ReferenceEquals(_historySnapshot, history.Snapshot)) return;
		_historySnapshot = history.Snapshot;
		var kept = _historySnapshot.Select(record => record.SourceKey).ToHashSet(StringComparer.Ordinal);
		foreach (string expired in _takeoverRetained.Keys.Where(key => !kept.Contains(key)).ToArray())
		{
			_mirroredRecords.Remove(expired);
			_noticeQueue.RemoveBySourceKey(expired);
		}
		_takeoverRetained.Clear();
		foreach (var record in _historySnapshot) _takeoverRetained[record.SourceKey] = record;
		_summaryDirty = true;
	}

	private void RetainAfterTakeoverRemoval(string key, SystemNotificationRecord record)
	{
		// A queued HUD is not a durable copy. Never delete the Windows original before this save completes.
		if (_takeoverHistory == null || _clearingWindowsKeys.ContainsKey(key)) return;
		_ = SaveTakeoverHistoryAsync(record);
	}

	private async Task SaveTakeoverHistoryAsync(SystemNotificationRecord record)
	{
		if (_takeoverHistory == null) return;
		bool saved = await _takeoverHistory.UpsertAsync(record).ConfigureAwait(false);
		_historyCompletions.Enqueue((record, saved));
		_display?.RedrawPrimaryIsland();
	}

	private void DrainTakeoverHistory(double now)
	{
		SyncTakeoverHistory();
		while (_historyCompletions.TryDequeue(out var completion))
		{
			var record = completion.Record;
			string key = record.SourceKey;
			if (!completion.Saved || _clearingWindowsKeys.ContainsKey(key) || !_takeoverApplied || !_mirrorActiveState ||
				!_settingsStore.Current.WindowsNotificationMirror || !_settingsStore.Current.WindowsNotificationTakeover ||
				WindowsNotificationAccessStatus != SystemNotificationAccessStatus.Allowed ||
				!_takeoverRetained.TryGetValue(key, out var stored) || stored != record ||
				!_mirroredRecords.TryGetValue(key, out var mirrored) || mirrored.Record != record) continue;
			_windowsMirror.Dismiss(key);
			AppLogger.Log("Windows notifications: saved takeover history; removing the Windows original");
			_ = RemoveFromWindowsAsync(record);
		}
		if (_takeoverHistory != null && now >= _nextHistoryPrune)
		{
			_nextHistoryPrune = now + 60;
			_ = _takeoverHistory.RemoveAsync([]);
		}
	}

	private void ForgetTakeoverHistory(string key)
	{
		if (_takeoverRetained.Remove(key)) _summaryDirty = true;
		if (_takeoverHistory != null) _ = _takeoverHistory.RemoveAsync([key]);
	}
}
