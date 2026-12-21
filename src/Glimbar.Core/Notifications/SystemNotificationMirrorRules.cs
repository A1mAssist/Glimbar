using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Notifications;

/// <summary>
/// Diffs Windows toast snapshots into add/update/remove events. The first snapshot only builds a
/// baseline, so existing Action Center toasts never pop up when the mirror is switched on.
/// </summary>
public sealed class SystemNotificationMirrorRules
{
	private const int DismissedCapacity = 512;
	private readonly Dictionary<string, SystemNotificationRecord> _known = new(StringComparer.Ordinal);
	private readonly HashSet<string> _dismissed = new(StringComparer.Ordinal);
	private bool _baselined;

	public bool IsBaselined => _baselined;

	public int TrackedCount => _known.Count;

	public IReadOnlyList<SystemNotificationChange> Apply(IReadOnlyList<SystemNotificationRecord> snapshot, IReadOnlyCollection<string>? blockedApps = null)
	{
		var present = new HashSet<string>(StringComparer.Ordinal);
		var accepted = new List<(string Key, SystemNotificationRecord Record)>();
		foreach (SystemNotificationRecord record in snapshot)
		{
			if (!IsValid(record))
				continue;
			string key = record.SourceKey;
			if (!present.Add(key))
				continue;
			if (SystemNotificationApps.IsBlocked(blockedApps, record.AppUserModelId))
			{
				// Blocked notifications are remembered as dismissed so unblocking an app does not replay its history.
				_dismissed.Add(key);
				continue;
			}
			accepted.Add((key, record));
		}
		_dismissed.RemoveWhere(key => !present.Contains(key));
		TrimDismissed();

		var changes = new List<SystemNotificationChange>();
		if (!_baselined)
		{
			_known.Clear();
			foreach (var pair in accepted)
			{
				if (_dismissed.Contains(pair.Key))
					continue;
				_known[pair.Key] = pair.Record;
			}
			_baselined = true;
			return changes;
		}

		var acceptedByKey = new Dictionary<string, SystemNotificationRecord>(StringComparer.Ordinal);
		foreach (var pair in accepted)
			acceptedByKey[pair.Key] = pair.Record;

		foreach (var pair in _known.OrderBy(item => item.Value.CreationTimeUtcTicks).ThenBy(item => item.Key, StringComparer.Ordinal).ToArray())
		{
			if (acceptedByKey.ContainsKey(pair.Key) && !_dismissed.Contains(pair.Key))
				continue;
			_known.Remove(pair.Key);
			changes.Add(new SystemNotificationChange(SystemNotificationChangeKind.Removed, pair.Value, pair.Key));
		}

		foreach (var pair in accepted.OrderBy(item => item.Record.CreationTimeUtcTicks).ThenBy(item => item.Key, StringComparer.Ordinal))
		{
			if (_dismissed.Contains(pair.Key))
				continue;
			if (_known.TryGetValue(pair.Key, out SystemNotificationRecord? previous))
			{
				if (previous == pair.Record)
					continue;
				_known[pair.Key] = pair.Record;
				changes.Add(new SystemNotificationChange(SystemNotificationChangeKind.Updated, pair.Record, pair.Key));
			}
			else
			{
				_known[pair.Key] = pair.Record;
				changes.Add(new SystemNotificationChange(SystemNotificationChangeKind.Added, pair.Record, pair.Key));
			}
		}
		return changes;
	}

	public bool Dismiss(string sourceKey)
	{
		if (string.IsNullOrEmpty(sourceKey))
			return false;
		bool removed = _known.Remove(sourceKey);
		_dismissed.Add(sourceKey);
		TrimDismissed();
		return removed;
	}

	public void Reset()
	{
		_known.Clear();
		_dismissed.Clear();
		_baselined = false;
	}

	public static bool IsValid(SystemNotificationRecord record) =>
		!string.IsNullOrWhiteSpace(record.AppUserModelId) &&
		(!string.IsNullOrWhiteSpace(record.Title) || !string.IsNullOrWhiteSpace(record.Body));

	private void TrimDismissed()
	{
		if (_dismissed.Count <= DismissedCapacity)
			return;
		foreach (string key in _dismissed.Take(_dismissed.Count - DismissedCapacity).ToArray())
			_dismissed.Remove(key);
	}
}
