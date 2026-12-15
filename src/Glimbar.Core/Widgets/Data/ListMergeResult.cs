using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class ListMergeResult
{
	public sealed record ListMergeResultValue<T>
	{
		public IReadOnlyList<T> Items { get; set; }

		public IReadOnlyList<T> Added { get; set; }

		public int Overflow { get; set; }

		public ListMergeResultValue(IReadOnlyList<T> items, IReadOnlyList<T> added, int overflow)
		{
			Items = items;
			Added = added;
			Overflow = overflow;
		}

		public void Deconstruct(out IReadOnlyList<T> items, out IReadOnlyList<T> added, out int overflow)
		{
			items = Items;
			added = Added;
			overflow = Overflow;
		}
	}

	public static ListMergeResultValue<T> Merge<T>(IReadOnlyList<T> existing, IReadOnlyList<T> incoming, Func<T, string> keySelector, int limit)
	{
		var known = new HashSet<string>(existing.Select(keySelector), StringComparer.OrdinalIgnoreCase);
		var added = new List<T>();
		foreach (T item in incoming)
		{
			string key = keySelector(item);
			if (!string.IsNullOrWhiteSpace(key) && known.Add(key)) added.Add(item);
		}
		var items = added.Concat(existing).Take(Math.Max(0, limit)).ToArray();
		var accepted = added.Take(items.Length).ToArray();
		return new(items, accepted, added.Count - accepted.Length);
	}
}
