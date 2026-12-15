using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Platform.Interop;

internal static class RecentShortcutScanner
{
	private static readonly ConcurrentDictionary<string, (DateTime Written, StartFolderShortcut? Shortcut)> Cache =
		new(StringComparer.OrdinalIgnoreCase);

	public static IReadOnlyList<StartFolderShortcut> ScanStartMenuShortcuts()
	{
		var shortcuts = new List<StartFolderShortcut>();
		var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
		string[] startupFolders = [
			Environment.GetFolderPath(Environment.SpecialFolder.Startup),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
		];
		string[] programFolders = [
			Environment.GetFolderPath(Environment.SpecialFolder.Programs),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
		];
		foreach (string folder in programFolders)
		{
			if (!Directory.Exists(folder))
				continue;
			foreach (var link in new DirectoryInfo(folder).EnumerateFiles("*.lnk", options))
			{
				if (startupFolders.Any(startup => startup.Length > 0 &&
					link.FullName.StartsWith(startup + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
					continue;
				if (ReadShortcut(link) is { } shortcut)
					shortcuts.Add(shortcut);
			}
		}
		return shortcuts;
	}

	private static StartFolderShortcut? ReadShortcut(FileInfo link)
	{
		DateTime written = link.LastWriteTimeUtc;
		if (Cache.TryGetValue(link.FullName, out var cached) && cached.Written == written)
			return cached.Shortcut;

		var (target, _, arguments) = ShortcutResolver.ResolveShortcut(link.FullName);
		StartFolderShortcut? shortcut = null;
		if (target.Length > 0)
		{
			// An unavailable target can reappear without the shortcut itself changing.
			if (!File.Exists(target))
				return null;
			string name = InstalledAppCatalog.GetDisplayName(link.FullName) ?? Path.GetFileNameWithoutExtension(link.Name);
			shortcut = new StartFolderShortcut(name, link.FullName, target, !string.IsNullOrWhiteSpace(arguments));
		}
		Cache[link.FullName] = (written, shortcut);
		return shortcut;
	}
}
