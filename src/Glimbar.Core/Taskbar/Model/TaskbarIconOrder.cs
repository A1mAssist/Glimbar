using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarIconOrder
{
	// Keep absent apps in the stored order so a restart or another monitor does not erase it.
	public static IReadOnlyList<string> MoveBefore(IReadOnlyList<string> stored, IReadOnlyList<string> current,
		string key, string? beforeKey)
	{
		var comparer = StringComparer.OrdinalIgnoreCase;
		var order = stored.Concat(current).Distinct(comparer).ToList();
		if (!current.Contains(key, comparer) || comparer.Equals(key, beforeKey)) return order;
		if (beforeKey != null && !current.Contains(beforeKey, comparer)) return order;
		order.RemoveAll(item => comparer.Equals(item, key));
		int target = beforeKey == null ? order.Count : order.FindIndex(item => comparer.Equals(item, beforeKey));
		order.Insert(target, key);
		return order;
	}
}
