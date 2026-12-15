using System;
using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

public static class NoticeRowBuilder
{
	public static IReadOnlyList<NoticeRow> Build(
		IReadOnlyList<string> appKeys,
		IReadOnlyDictionary<string, int>? positions = null,
		IReadOnlySet<string>? expanded = null)
	{
		if (appKeys.Count == 0)
			return [];

		var indicesByApp = new Dictionary<string, List<int>>(StringComparer.Ordinal);
		var appOrder = new List<string>();
		for (int index = 0; index < appKeys.Count; index++)
		{
			string key = appKeys[index];
			if (!indicesByApp.TryGetValue(key, out var indices))
			{
				indices = [];
				indicesByApp.Add(key, indices);
				appOrder.Add(key);
			}
			indices.Add(index);
		}

		var rows = new List<NoticeRow>(appKeys.Count);
		foreach (string key in appOrder)
		{
			var indices = indicesByApp[key];
			if (indices.Count > 1 && expanded?.Contains(key) == true)
			{
				rows.Add(new(indices[0], indices.Count, 0, key, Header: true));
				foreach (int index in indices)
					rows.Add(new(index, 0, 0, key, Header: false));
				continue;
			}

			int position = WrapPosition(positions?.GetValueOrDefault(key) ?? 0, 0, indices.Count);
			rows.Add(new(indices[position], indices.Count - 1, position, key, Header: false));
		}
		return rows;
	}

	public static int WrapPosition(int position, int delta, int count)
	{
		if (count < 2)
			return 0;

		long remainder = ((long)position + delta) % count;
		return (int)(remainder < 0 ? remainder + count : remainder);
	}
}
