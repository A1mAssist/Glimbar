using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Core.Notifications;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

internal sealed class NoticeQueue
{
	private const int Capacity = 24;
	// Mirrored Windows toasts and taskbar flash alerts have their own cap so a busy chat app cannot push out Glimbar's own notices.
	private const int AlertCapacity = 8;
	private readonly Lock _gate = new();
	private readonly List<NoticeEntry> _entries = [];
	private readonly HashSet<SKImage> _retiredIcons = new(ReferenceEqualityComparer.Instance);
	private volatile IReadOnlyList<NoticeEntry> _snapshot = [];

	public event Action? Changed;
	public event Action? NoticeEnqueued;

	// Renderers keep this snapshot for hit testing until the next frame.
	public IReadOnlyList<NoticeEntry> Snapshot => _snapshot;

	public bool Enqueue(NotificationItem notification, Action? onClick = null) => Upsert(notification, onClick);

	/// <summary>
	/// Inserts a new notice, or updates the existing one with the same non-empty SourceKey in place.
	/// Returns true when a new entry was inserted (and NoticeEnqueued fired).
	/// </summary>
	public bool Upsert(NotificationItem notification, Action? onClick = null)
	{
		bool inserted;
		lock (_gate)
		{
			string key = notification.SourceKey ?? "";
			int existingIndex = key.Length == 0 ? -1 : _entries.FindIndex(candidate => string.Equals(candidate.Item.SourceKey, key, StringComparison.Ordinal));
			if (existingIndex >= 0)
			{
				NoticeEntry entry = _entries[existingIndex];
				SKImage? previousIcon = entry.Item.Icon;
				entry.Item = notification;
				if (onClick is not null)
					entry.Action = onClick;
				entry.Actions = null;
				if (previousIcon is not null && !ReferenceEquals(previousIcon, notification.Icon))
					_retiredIcons.Add(previousIcon);
				_snapshot = [.. _entries];
				inserted = false;
			}
			else
			{
				_entries.Insert(0, new NoticeEntry(notification, DateTimeOffset.Now, onClick));
				TrimLocked();
				_snapshot = [.. _entries];
				inserted = true;
			}
		}
		if (inserted)
			NoticeEnqueued?.Invoke();
		Changed?.Invoke();
		return inserted;
	}

	public bool RemoveBySourceKey(string sourceKey)
	{
		if (string.IsNullOrEmpty(sourceKey))
			return false;
		bool removed = false;
		lock (_gate)
		{
			int index = _entries.FindIndex(candidate => string.Equals(candidate.Item.SourceKey, sourceKey, StringComparison.Ordinal));
			if (index >= 0)
			{
				RetireIcon(_entries[index]);
				_entries.RemoveAt(index);
				_snapshot = [.. _entries];
				removed = true;
			}
		}
		if (removed)
			Changed?.Invoke();
		return removed;
	}

	public void Remove(NoticeEntry entry)
	{
		lock (_gate)
		{
			int index = _entries.FindIndex(candidate => ReferenceEquals(candidate, entry));
			if (index < 0)
				return;

			_entries.RemoveAt(index);
			RetireIcon(entry);
			_snapshot = [.. _entries];
		}
		Changed?.Invoke();
	}

	/// <summary>Lets callers refresh read/snooze state without changing queue membership.</summary>
	public void Refresh()
	{
		lock (_gate)
		{
			_snapshot = [.. _entries];
		}
		Changed?.Invoke();
	}

	public void Clear()
	{
		lock (_gate)
		{
			foreach (var entry in _entries)
				RetireIcon(entry);
			_entries.Clear();
			_snapshot = [];
		}
		Changed?.Invoke();
	}

	private void RetireIcon(NoticeEntry entry)
	{
		if (entry.Item.Icon is { } icon)
			_retiredIcons.Add(icon);
	}

	private static bool IsAlertSource(NotificationItem item) =>
		item.Source is NotificationSourceKind.System or NotificationSourceKind.AppAlert;

	private void TrimLocked()
	{
		int alerts = 0;
		foreach (NoticeEntry entry in _entries)
			if (IsAlertSource(entry.Item))
				alerts++;
		for (int index = _entries.Count - 1; index >= 0 && alerts > AlertCapacity; index--)
		{
			if (!IsAlertSource(_entries[index].Item))
				continue;
			RetireIcon(_entries[index]);
			_entries.RemoveAt(index);
			alerts--;
		}
		while (_entries.Count > Capacity)
		{
			// Evict the oldest alert first; Glimbar's own notices keep their history longest.
			int evict = _entries.Count - 1;
			for (int index = _entries.Count - 1; index >= 0; index--)
			{
				if (IsAlertSource(_entries[index].Item))
				{
					evict = index;
					break;
				}
			}
			RetireIcon(_entries[evict]);
			_entries.RemoveAt(evict);
		}
	}

	// The HUD may still be animating a removed history row's icon.
	public void DisposeRetiredIcons(Func<SKImage, bool> isVisible)
	{
		lock (_gate)
		{
			if (_retiredIcons.Count != 0) ReleaseUnusedIcons(isVisible);
		}
	}

	private void ReleaseUnusedIcons(Func<SKImage, bool> isVisible)
	{
		_retiredIcons.RemoveWhere(icon =>
		{
			foreach (var entry in _entries)
				if (ReferenceEquals(entry.Item.Icon, icon)) return false;
			if (isVisible(icon)) return false;
			icon.Dispose();
			return true;
		});
	}
}
