using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Core.Common;

public static class TaskbarItemLayout
{
	public const float LargeTaskbarThickness = 56f;

	public const float MovementThreshold = 8f;

	public const string AppsFolderPrefix = "shell:AppsFolder\\";

	private const string _appsFolderGuid = "::{4234D49B-0245-4DF3-B780-3893943456E1}\\";

	public static bool IsSignificantMovement(float dx, float dy)
	{
		if (!(MathF.Abs(dx) >= 8f))
		{
			return dy >= 8f;
		}
		return true;
	}

	public static bool IsLargeTaskbar(float thickness)
	{
		return thickness >= 56f;
	}

	public static bool IsLaunchableTarget(string? target)
	{
		if (string.IsNullOrWhiteSpace(target))
		{
			return false;
		}
		if (target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			return target.Length > "shell:AppsFolder\\".Length;
		}
		string extension = Path.GetExtension(target);
		if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return extension.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public static string? NormalizeLauncherPath(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return null;
		}
		if (path.StartsWith("::{4234D49B-0245-4DF3-B780-3893943456E1}\\", StringComparison.OrdinalIgnoreCase))
		{
			string text = path.Substring("::{4234D49B-0245-4DF3-B780-3893943456E1}\\".Length);
			if (text.Length != 0 && !text.Contains('\\'))
			{
				return "shell:AppsFolder\\" + text;
			}
			return null;
		}
		if (path.Length <= 3 || path[1] != ':' || path[2] != '\\')
		{
			return null;
		}
		return path;
	}

	public static int CountSlotsBefore(TaskbarArrangement arrangement, IReadOnlyList<int> slotIndices, float x)
	{
		int count = 0;
		foreach (int slotIndex in slotIndices)
		{
			PlacedSlot placedSlot = arrangement.Slots[slotIndex];
			if (placedSlot.X + placedSlot.Slot.Width / 2f < x)
			{
				count++;
			}
		}
		return count;
	}

	public static IReadOnlyList<T> MergeUnique<T>(IReadOnlyList<T> existing, IReadOnlyList<T> incoming, string? beforeKey, Func<T, string> keyOf)
	{
		HashSet<string> keys = new HashSet<string>(existing.Select(keyOf), StringComparer.OrdinalIgnoreCase);
		T[] additions = incoming.Where((T arg) => keys.Add(keyOf(arg))).ToArray();
		if (additions.Length == 0)
		{
			return existing;
		}
		int insertionIndex = -1;
		if (beforeKey != null)
		{
			for (int index = 0; index < existing.Count; index++)
			{
				if (insertionIndex >= 0)
				{
					break;
				}
				if (string.Equals(keyOf(existing[index]), beforeKey, StringComparison.OrdinalIgnoreCase))
				{
					insertionIndex = index;
				}
			}
		}
		if (insertionIndex < 0)
		{
			insertionIndex = existing.Count;
		}
		List<T> merged = new List<T>();
		merged.AddRange(existing.Take(insertionIndex));
		merged.AddRange(additions);
		merged.AddRange(existing.Skip(insertionIndex));
		return merged.AsReadOnly();
	}
}
