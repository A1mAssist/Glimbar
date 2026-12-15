using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.UiSupport;

public static class FileListPolicy
{
	public const int MinimumPort = 1024;

	public const int MaximumPort = 65535;

	public static string OrFallback(string? value, string fallback)
	{
		return value ?? fallback;
	}

	public static IReadOnlyList<T> FilterOrFallback<T>(IReadOnlyList<T?>? list, IReadOnlyList<T> fallback, Func<T, bool>? keep = null) where T : class
	{
		if (list == null) return fallback;
		var filtered = new List<T>(list.Count);
		foreach (var item in list)
		{
			if (item != null && (keep == null || keep(item))) filtered.Add(item);
		}
		// The loop has validated every element. Keep the source instance for settings change tracking.
		if (filtered.Count == list.Count && list as IReadOnlyList<T> is { } original) return original;
		return filtered.ToArray();
	}

	public static int ClampPort(int port, int fallback)
	{
		if (port < MinimumPort || port > MaximumPort)
		{
			return fallback;
		}
		return port;
	}

	public static IReadOnlyList<string> FindExistingVariants(string baseName, Func<string, bool> exists)
	{
		if (exists(baseName) || !exists(baseName + ".tmp"))
		{
			return Array.Empty<string>();
		}
		if (!exists(baseName + ".bak"))
		{
			return [baseName + ".tmp"];
		}
		return Array.AsReadOnly<string>(new string[2]
		{
			baseName + ".tmp",
			baseName + ".bak"
		});
	}

	public static bool IsLater(DateTime earlier, DateTime later)
	{
		return later > earlier;
	}

	public static string FormatTimestampedName(string name, DateTime timestamp)
	{
		return name + ".bad-" + timestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
	}
}
