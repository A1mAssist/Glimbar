using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class PinnedFolderLayout
{
	public static IReadOnlyList<string> DropAppOntoPin(IReadOnlyList<string> pins, int sourceIndex, int targetIndex, string folderName)
	{
		if (sourceIndex == targetIndex || sourceIndex < 0 || targetIndex < 0 || sourceIndex >= pins.Count || targetIndex >= pins.Count || StartFolder.HasFolderPrefix(pins[sourceIndex]))
		{
			return pins;
		}
		string appPath = pins[sourceIndex];
		StartFolder? folder = StartFolder.ParseEntry(pins[targetIndex]);
		StartFolder updatedFolder;
		if (folder is not null)
		{
			List<string> apps = folder.Apps.Where(path => !PathEquals(path, appPath)).ToList();
			apps.Add(appPath);
			updatedFolder = folder with { Apps = apps.AsReadOnly() };
		}
		else
		{
			updatedFolder = new StartFolder(StartFolder.SanitizeName(folderName), Array.AsReadOnly<string>(new string[2]
			{
				pins[targetIndex],
				appPath
			}));
		}
		List<string> updatedPins = pins.ToList();
		updatedPins[targetIndex] = updatedFolder.EncodeEntry();
		updatedPins.RemoveAt(sourceIndex);
		return updatedPins;
	}

	public static IReadOnlyList<string> MoveAppOutOfFolder(IReadOnlyList<string> pins, int folderIndex, string appPath)
	{
		if (folderIndex >= 0 && folderIndex < pins.Count)
		{
			StartFolder? folder = StartFolder.ParseEntry(pins[folderIndex]);
			if (folder is not null && folder.Apps.Any((string path) => PathEquals(path, appPath)))
			{
				string[] remaining = (from path in folder.Apps
									  where !PathEquals(path, appPath)
									  select path).ToArray();
				List<string> updatedPins = pins.ToList();
				updatedPins[folderIndex] = remaining.Length == 1
					? remaining[0]
					: (folder with { Apps = remaining }).EncodeEntry();
				updatedPins.Insert(folderIndex + 1, appPath);
				return updatedPins;
			}
		}
		return pins;
	}

	public static IReadOnlyList<string> UngroupFolder(IReadOnlyList<string> pins, int folderIndex)
	{
		if (folderIndex >= 0 && folderIndex < pins.Count)
		{
			StartFolder? folder = StartFolder.ParseEntry(pins[folderIndex]);
			if (folder is not null)
			{
				List<string> updatedPins = pins.ToList();
				updatedPins.RemoveAt(folderIndex);
				updatedPins.InsertRange(folderIndex, folder.Apps);
				return updatedPins;
			}
		}
		return pins;
	}

	public static IReadOnlyList<string> RemapAppPaths(IReadOnlyList<string> pins, IReadOnlyDictionary<string, string> replacements)
	{
		if (!pins.SelectMany(ExpandPin).Any(replacements.ContainsKey))
		{
			return pins;
		}
		List<string> updatedPins = new List<string>();
		updatedPins.AddRange(pins.Select((string entry) =>
		{
			StartFolder? folder = StartFolder.ParseEntry(entry);
			if (folder is null)
			{
				return replacements.GetValueOrDefault(entry, entry);
			}
			var apps = folder.Apps.Select(path => replacements.GetValueOrDefault(path, path)).ToList();
			return (folder with { Apps = apps.AsReadOnly() }).EncodeEntry();
		}));
		return updatedPins.AsReadOnly();
	}

	public static IReadOnlyList<string> ExpandPin(string entry)
	{
		if (!StartFolder.HasFolderPrefix(entry))
		{
			return [entry];
		}
		return StartFolder.ParseEntry(entry)?.Apps ?? Array.Empty<string>();
	}

	public static IReadOnlyList<string> RenameFolder(IReadOnlyList<string> pins, int folderIndex, string newName)
	{
		if (folderIndex >= 0 && folderIndex < pins.Count)
		{
			StartFolder? folder = StartFolder.ParseEntry(pins[folderIndex]);
			if (folder is not null)
			{
				List<string> updatedPins = pins.ToList();
				updatedPins[folderIndex] = (folder with { Name = StartFolder.SanitizeName(newName) }).EncodeEntry();
				return updatedPins;
			}
		}
		return pins;
	}

	public static IReadOnlyList<string> RemoveApp(IReadOnlyList<string> pins, string appPath)
	{
		List<string> updatedPins = new List<string>(pins.Count);
		foreach (string pin in pins)
		{
			StartFolder? folder = StartFolder.ParseEntry(pin);
			if (folder is not null)
			{
				string[] remaining = (from path in folder.Apps
									  where !PathEquals(path, appPath)
									  select path).ToArray();
				if (remaining.Length == 1)
				{
					updatedPins.Add(remaining[0]);
				}
				else if (remaining.Length > 1)
				{
					updatedPins.Add((folder with { Apps = remaining }).EncodeEntry());
				}
			}
			else if (!PathEquals(pin, appPath))
			{
				updatedPins.Add(pin);
			}
		}
		return updatedPins;
	}

	public static bool ContainsApp(IReadOnlyList<string> pins, string appPath)
	{
		return FlattenAppPaths(pins).Any((string path) => PathEquals(path, appPath));
	}

	public static IReadOnlyList<string> FlattenAppPaths(IEnumerable<string> pins)
	{
		return pins.SelectMany(ExpandPin).ToList().AsReadOnly();
	}

	private static bool PathEquals(string left, string right)
	{
		return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
	}
}
