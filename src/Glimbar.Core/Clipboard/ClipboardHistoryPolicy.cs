using System;
using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

public static class ClipboardHistoryPolicy
{
	public const int MaxTextLength = 20000;

	public const int PreviewLength = 80;

	public const int MaxPinnedEntries = 50;

	public readonly record struct EntryState(bool Pinned, DateTimeOffset At);

	public readonly record struct PinToggle(int SourceIndex, int DestinationIndex, bool Pinned, bool RefreshTimestamp);

	public static string BuildPreview(string rawText)
	{
		string previewText = rawText.Replace("\r", " ").Replace("\n", " ").Replace('\t', ' ')
			.Trim();
		while (previewText.Contains("  "))
		{
			previewText = previewText.Replace("  ", " ");
		}
		if (previewText.Length <= PreviewLength)
		{
			return previewText;
		}
		return previewText.Substring(0, PreviewLength);
	}

	public static bool TryNormalizeText(string? text, out string normalized)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			normalized = string.Empty;
			return false;
		}
		string value = text!;
		if (value.Length > MaxTextLength)
		{
			int length = char.IsSurrogatePair(value, MaxTextLength - 1) ? MaxTextLength - 1 : MaxTextLength;
			value = value[..length];
		}
		normalized = value;
		return true;
	}

	public static int CountPinned(IReadOnlyList<EntryState> entries)
	{
		int count = 0;
		for (int index = 0; index < entries.Count; index++)
		{
			if (entries[index].Pinned)
			{
				count++;
			}
		}
		return count;
	}

	public static IReadOnlyList<int> GetPinnedFirstOrder(IReadOnlyList<EntryState> entries)
	{
		int[] order = new int[entries.Count];
		int next = 0;
		for (int index = 0; index < entries.Count; index++)
		{
			if (entries[index].Pinned)
			{
				order[next++] = index;
			}
		}
		for (int index = 0; index < entries.Count; index++)
		{
			if (!entries[index].Pinned)
			{
				order[next++] = index;
			}
		}
		return order;
	}

	public static IReadOnlyList<int> GetTrimRemovals(IReadOnlyList<EntryState> entries, DateTimeOffset now, TimeSpan retentionPeriod, int historySize)
	{
		DateTimeOffset cutoff = now - retentionPeriod;
		List<int> removed = new List<int>();
		int unpinnedCount = 0;
		for (int index = 0; index < entries.Count; index++)
		{
			EntryState entry = entries[index];
			if (!entry.Pinned && (entry.At < cutoff || ++unpinnedCount > historySize))
			{
				removed.Add(index);
			}
		}
		return removed;
	}

	public static PinToggle? PlanPinToggle(IReadOnlyList<EntryState> entries, int index)
	{
		if (index < 0 || index >= entries.Count)
		{
			return null;
		}
		bool pinned = entries[index].Pinned;
		int pinnedRemaining = 0;
		for (int other = 0; other < entries.Count; other++)
		{
			if (other != index && entries[other].Pinned)
			{
				pinnedRemaining++;
			}
		}
		if (pinned)
		{
			return new PinToggle(index, pinnedRemaining, false, RefreshTimestamp: true);
		}
		if (pinnedRemaining >= MaxPinnedEntries)
		{
			return null;
		}
		return new PinToggle(index, 0, true, RefreshTimestamp: false);
	}
}
