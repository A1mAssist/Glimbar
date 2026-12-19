using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayIconCache
{
	public const int MaxLearnedEntries = 100;

	// WM_USER through the RegisterWindowMessage range. Spotify, for example,
	// uses 0xE000 as its tray callback message.
	private const uint _minTrayIconId = 0x0400u;

	private const uint _maxTrayIconId = 0xFFFFu;

	private static readonly Dictionary<string, TrayClick> _defaultClicks = new Dictionary<string, TrayClick>(StringComparer.OrdinalIgnoreCase) { [TaskbarAppKeyParser.BuildTrayIconKey("NVDisplay.Container.exe", Guid.Empty, 1051u)] = new TrayClick(2816u, 3u) };

	public static bool IsValidCallbackMessage(uint message)
	{
		return message >= _minTrayIconId && message <= _maxTrayIconId;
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
			if (TryParseClickSetting(line, out string key, out TrayClick click))
			{
				clicks[key] = click;
			}
		}
		return clicks;
	}

	private static bool TryParseClickSetting(string line, out string key, out TrayClick click)
	{
		key = "";
		click = default;
		int end = line.LastIndexOf('|');
		if (end <= 0)
		{
			return false;
		}
		// Current format: key|message|version|window. Older files stop at version.
		if (ulong.TryParse(line.AsSpan(end + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong window)
			&& TryReadPreviousField(line, end, out int versionSeparator, out string versionText)
			&& uint.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out uint versionWithWindow)
			&& versionWithWindow <= 4
			&& TryReadPreviousField(line, versionSeparator, out int messageSeparator, out string messageTextWithWindow)
			&& uint.TryParse(messageTextWithWindow, NumberStyles.None, CultureInfo.InvariantCulture, out uint messageWithWindow)
			&& IsValidCallbackMessage(messageWithWindow))
		{
			key = line.Substring(0, messageSeparator);
			click = new TrayClick(messageWithWindow, versionWithWindow, (nint)window);
			return true;
		}
		if (uint.TryParse(line.AsSpan(end + 1), NumberStyles.None, CultureInfo.InvariantCulture, out uint version)
			&& version <= 4
			&& TryReadPreviousField(line, end, out int oldMessageSeparator, out string messageText)
			&& uint.TryParse(messageText, NumberStyles.None, CultureInfo.InvariantCulture, out uint message)
			&& IsValidCallbackMessage(message))
		{
			key = line.Substring(0, oldMessageSeparator);
			click = new TrayClick(message, version);
			return true;
		}
		return false;
	}

	private static bool TryReadPreviousField(string line, int separator, out int previousSeparator, out string field)
	{
		previousSeparator = separator > 0 ? line.LastIndexOf('|', separator - 1) : -1;
		if (previousSeparator < 0)
		{
			field = "";
			return false;
		}
		field = line.Substring(previousSeparator + 1, separator - previousSeparator - 1);
		return true;
	}

	public static IReadOnlyList<string> SerializeClickSettings(IReadOnlyCollection<KeyValuePair<string, TrayClick>> learned)
	{
		return learned.Skip(Math.Max(0, learned.Count - MaxLearnedEntries))
			.Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Key}|{entry.Value.Message}|{entry.Value.Version}|{entry.Value.Window:X}"))
			.ToList();
	}
}
