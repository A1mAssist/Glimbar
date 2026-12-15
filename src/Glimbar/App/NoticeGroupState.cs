using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Windows;

namespace Glimbar.App;

internal sealed class NoticeGroupState
{
	private const int WheelDelta = 120;
	private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);
	private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
	private readonly Dictionary<string, NoticeEntry> _newest = new(StringComparer.Ordinal);
	private readonly HashSet<string> _active = new(StringComparer.Ordinal);
	private int _wheelRemainder;

	public IReadOnlyDictionary<string, int> Positions => _positions;
	public IReadOnlySet<string> Expanded => _expanded;
	public IReadOnlyList<NoticeEntry> Entries { get; private set; } = [];

	public IReadOnlyList<NoticeEntry> Update(IReadOnlyList<NoticeEntry> snapshot)
	{
		if (ReferenceEquals(snapshot, Entries))
			return Entries;

		Entries = snapshot;
		_active.Clear();
		for (int i = 0; i < snapshot.Count; i++)
		{
			var entry = snapshot[i];
			string key = entry.GroupKey;
			if (!_active.Add(key))
				continue;

			// Two messages can have identical content. A new instance still goes on top.
			if (!ReferenceEquals(_newest.GetValueOrDefault(key), entry))
			{
				_newest[key] = entry;
				_positions.Remove(key);
			}
		}
		if (_newest.Count > _active.Count)
		{
			// Dictionary.Remove is safe during enumeration on .NET Core 3.0 and later.
			foreach (string key in _newest.Keys)
			{
				if (_active.Contains(key)) continue;
				_newest.Remove(key);
				_positions.Remove(key);
				_expanded.Remove(key);
			}
		}
		return Entries;
	}

	public NoticeEntry? At(int index) => (uint)index < (uint)Entries.Count ? Entries[index] : null;

	public void Expand(NoticeEntry entry) => _expanded.Add(entry.GroupKey);
	public void Collapse(NoticeEntry entry) => _expanded.Remove(entry.GroupKey);

	public bool Move(NoticeEntry entry, int delta)
	{
		if (delta == 0)
			return false;

		string key = entry.GroupKey;
		int count = 0;
		for (int i = 0; i < Entries.Count; i++)
			if (Entries[i].GroupKey == key) count++;
		if (count < 2)
			return false;

		_positions[key] = NoticeRowBuilder.WrapPosition(_positions.GetValueOrDefault(key), delta, count);
		return true;
	}

	public int ConsumeWheelDelta(int delta)
	{
		long total = (long)_wheelRemainder + delta;
		_wheelRemainder = (int)(total % WheelDelta);
		return (int)(total / WheelDelta);
	}
}
