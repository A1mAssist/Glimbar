using System;
using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Core.Security;

public static class PinnedAppListReader
{
	public const int HeaderSizeBytes = TrayIconStreamsReader.HeaderSizeBytes;

	public const int EntrySizeBytes = TrayIconStreamsReader.RecordSizeBytes;

	public const int PathFieldBytes = TrayIconStreamsReader.PathFieldBytes;

	public const int PinnedChoice = (int)TrayIconStreamsReader.ShowAlwaysPreference;

	public static bool IsValidCount(int count)
	{
		if (count > 0)
		{
			return count < 22000;
		}
		return false;
	}

	public static IReadOnlyList<(string Path, int Choice)> ParsePinnedEntries(ReadOnlySpan<byte> data)
	{
		TrayIconStreamsParseResult parsed = TrayIconStreamsReader.Parse(data);
		if (parsed.Entries.Count == 0)
		{
			return Array.Empty<(string, int)>();
		}

		List<(string, int)> entries = new List<(string, int)>(parsed.Entries.Count);
		foreach (TrayIconStreamEntry entry in parsed.Entries)
		{
			entries.Add((entry.ExecutablePath, (int)entry.VisibilityPreference));
		}
		return entries;
	}

	public static HashSet<string> ReadPinnedAppKeys(int? enableAutoTray, ReadOnlySpan<byte> data)
	{
		HashSet<string> appKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (enableAutoTray == 0)
		{
			appKeys.Add(TaskbarAppKeyParser.WildcardKey);
			return appKeys;
		}

		foreach (TrayIconStreamEntry entry in TrayIconStreamsReader.Parse(data).Entries)
		{
			if (entry.IsPromoted)
			{
				string? programKey = TaskbarAppKeyParser.BuildProgramKey(entry.ExecutablePath);
				if (programKey != null)
				{
					appKeys.Add(programKey);
				}
			}
		}
		return appKeys;
	}

	public static string Rot13(string text) => TrayIconStreamsReader.Rot13(text);
}
