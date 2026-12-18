using System;
using System.Collections.Generic;
using System.Threading;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

internal sealed class NoticeQueue
{
	private const int Capacity = 24;
	private readonly Lock _gate = new();
	private readonly List<NoticeEntry> _entries = [];
	private readonly HashSet<SKImage> _retiredIcons = new(ReferenceEqualityComparer.Instance);
	private volatile IReadOnlyList<NoticeEntry> _snapshot = [];

	public event Action? Changed;
	public event Action? NoticeEnqueued;

	// Renderers keep this snapshot for hit testing until the next frame.
	public IReadOnlyList<NoticeEntry> Snapshot => _snapshot;

	public void Enqueue(NotificationItem notification, Action? onClick = null)
	{
		lock (_gate)
		{
			_entries.Insert(0, new NoticeEntry(notification, DateTimeOffset.Now, onClick));
			if (_entries.Count > Capacity)
			{
				RetireIcon(_entries[^1]);
				_entries.RemoveAt(Capacity);
			}
			_snapshot = [.. _entries];
		}
		NoticeEnqueued?.Invoke();
		Changed?.Invoke();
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
