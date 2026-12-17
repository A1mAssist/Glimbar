using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayIconCache
{
	public const int MaxLearnedEntries = 100;

	private const uint _minTrayIconId = 1024u;

	private const uint _maxTrayIconId = 49152u;

	private static readonly Dictionary<string, TrayClick> _defaultClicks = new Dictionary<string, TrayClick>(StringComparer.OrdinalIgnoreCase) { [TaskbarAppKeyParser.BuildTrayIconKey("NVDisplay.Container.exe", Guid.Empty, 1051u)] = new TrayClick(2816u, 3u) };

	public static bool IsValidCallbackMessage(uint message)
	{
		if (message >= 1024)
		{
			return message < 49152;
		}
		return false;
	}

	public static bool IsUsableClick(TrayClick click)
	{
		return IsValidCallbackMessage(click.Message) && click.Version <= 4;
	}

	public static TrayClick? ResolveClickBehavior(IReadOnlyDictionary<string, TrayClick> learned, string iconKey)
	{
		if (!learned.TryGetValue(iconKey, out var click) && !_defaultClicks.TryGetValue(iconKey, out click))
		{
			return null;
		}
		return click;
	}

	public static Dictionary<string, TrayClick> ParseClickSettings(IEnumerable<string> lines)
	{
		Dictionary<string, TrayClick> clicks = new Dictionary<string, TrayClick>(StringComparer.OrdinalIgnoreCase);
		foreach (string line in lines)
		{
			int versionSeparator = line.LastIndexOf('|');
			int messageSeparator = ((versionSeparator > 0) ? line.LastIndexOf('|', versionSeparator - 1) : (-1));
			if (messageSeparator > 0
				&& uint.TryParse(line.AsSpan(messageSeparator + 1, versionSeparator - messageSeparator - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var message)
				&& uint.TryParse(line.AsSpan(versionSeparator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
				&& IsValidCallbackMessage(message) && version <= 4)
			{
				clicks[line.Substring(0, messageSeparator)] = new TrayClick(message, version);
			}
		}
		return clicks;
	}

	public static IReadOnlyList<string> SerializeClickSettings(IReadOnlyCollection<KeyValuePair<string, TrayClick>> learned)
	{
		return learned.Skip(Math.Max(0, learned.Count - MaxLearnedEntries))
			.Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Key}|{entry.Value.Message}|{entry.Value.Version}"))
			.ToList();
	}
}
