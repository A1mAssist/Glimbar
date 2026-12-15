using System;
using System.Collections.Generic;

namespace Glimbar.Core.UiSupport;

public sealed class NotificationHistory
{
	public static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(2);
	private const int MaxTrackedIds = 400;
	private readonly Dictionary<uint, DateTimeOffset> _seenAtById = new();
	private readonly Queue<uint> _idOrder = new();
	private readonly Dictionary<RecentKey, LinkedListNode<RecentEntry>> _recentByKey = new();
	private readonly LinkedList<RecentEntry> _byTime = new();

	private readonly record struct RecentKey(string App, string Title, string Body);

	private record struct RecentEntry(uint Id, RecentKey Key, DateTimeOffset At)
	{
		public LinkedListNode<RecentEntry>? NextMatch;
	}

	private void Forget(LinkedListNode<RecentEntry> node)
	{
		_byTime.Remove(node);
		var first = _recentByKey[node.Value.Key];
		if (first == node)
		{
			if (node.Value.NextMatch is { } next) _recentByKey[node.Value.Key] = next;
			else _recentByKey.Remove(node.Value.Key);
			return;
		}
		while (first.Value.NextMatch != node) first = first.Value.NextMatch!;
		first.ValueRef.NextMatch = node.Value.NextMatch;
	}

	public void ClearRecent()
	{
		_byTime.Clear();
		_recentByKey.Clear();
	}

	public void ExpireRecent(DateTimeOffset timestamp)
	{
		// The two-minute boundary is inclusive. On a clock rollback discard only future entries.
		while (_byTime.First is { } oldest && timestamp - oldest.Value.At > DuplicateWindow) Forget(oldest);
		while (_byTime.Last is { } newest && timestamp < newest.Value.At) Forget(newest);
	}

	public void Record(uint notificationId, DateTimeOffset timestamp)
	{
		if (!_seenAtById.ContainsKey(notificationId))
		{
			_idOrder.Enqueue(notificationId);
		}
		_seenAtById[notificationId] = timestamp;
		while (_idOrder.Count > MaxTrackedIds)
		{
			_seenAtById.Remove(_idOrder.Dequeue());
		}
	}

	public bool WasRecordedAt(uint notificationId, DateTimeOffset timestamp) =>
		_seenAtById.TryGetValue(notificationId, out var lastSeen) && lastSeen == timestamp;

	public bool TrySuppressDuplicate(uint notificationId, string app, string title, string body, IReadOnlySet<uint> seenIds, DateTimeOffset timestamp)
	{
		ExpireRecent(timestamp);
		if (title.Length == 0 && body.Length == 0) return false;

		RecentKey key = new(app, title, body);
		_recentByKey.TryGetValue(key, out var first);
		LinkedListNode<RecentEntry>? tail = null;
		// Simultaneous identical toasts are distinct. Only suppress a replacement after the original disappeared.
		for (var node = first; node != null; node = node.Value.NextMatch)
		{
			tail = node;
			if (node.Value.Id == notificationId || seenIds.Contains(node.Value.Id)) continue;
			_byTime.Remove(node);
			node.ValueRef.Id = notificationId;
			node.ValueRef.At = timestamp;
			_byTime.AddLast(node);
			return true;
		}

		var added = _byTime.AddLast(new RecentEntry(notificationId, key, timestamp));
		if (tail == null) _recentByKey.Add(key, added);
		else tail.ValueRef.NextMatch = added;
		return false;
	}
}
