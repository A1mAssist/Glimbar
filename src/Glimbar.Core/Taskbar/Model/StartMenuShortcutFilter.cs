using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class StartMenuShortcutFilter
{
	private static readonly string[] _acceptedExtensions = new string[2]
	{
		".exe",
		".msc"
	};

	public static bool IsEligibleShortcutName(string name)
	{
		string lowerName = name.ToLowerInvariant();
		if (lowerName.Contains("uninstall") || lowerName.Contains("readme") ||
			lowerName.StartsWith("卸载") || lowerName.StartsWith("解除安装"))
			return false;
		if (lowerName.Equals("help") || lowerName.Equals("manual"))
			return false;
		return !lowerName.EndsWith(" help") && !lowerName.EndsWith(" documentation");
	}

	public static IReadOnlyList<StartFolderShortcut> SelectUnlistedShortcuts(IReadOnlyCollection<(string Name, string ShellPath)> listed, IEnumerable<StartFolderShortcut> shortcuts)
	{
		HashSet<string> listedNames = new HashSet<string>(listed.Select(((string Name, string ShellPath) iconSpec) => iconSpec.Name), StringComparer.CurrentCultureIgnoreCase);
		HashSet<string> listedExecutables = new HashSet<string>(listed.Select(((string Name, string ShellPath) iconSpec) => AppNameMatcher.GetExecutableStem(iconSpec.ShellPath)).OfType<string>(), StringComparer.OrdinalIgnoreCase);
		List<StartFolderShortcut> unlisted = new List<StartFolderShortcut>();
		foreach (StartFolderShortcut shortcut in shortcuts)
		{
			if (string.IsNullOrWhiteSpace(shortcut.Name) || !IsEligibleShortcutName(shortcut.Name) || !_acceptedExtensions.Any((string extension) => shortcut.Program.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			if (!shortcut.HasArguments)
			{
				string? stem = AppNameMatcher.GetExecutableStem(shortcut.Program);
				if (stem != null && listedExecutables.Contains(stem))
				{
					continue;
				}
			}
			if (listedNames.Add(shortcut.Name))
			{
				unlisted.Add(shortcut);
			}
		}
		return unlisted;
	}
}
