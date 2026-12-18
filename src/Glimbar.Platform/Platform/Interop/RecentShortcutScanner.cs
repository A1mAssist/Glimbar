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
	private static readonly ConcurrentDictionary<string, string> FolderNameCache =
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
			foreach (var link in new DirectoryInfo(folder).EnumerateFiles("*", options))
			{
				if (!link.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
					!link.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
					continue;
				if (startupFolders.Any(startup => startup.Length > 0 &&
					link.FullName.StartsWith(startup + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
					continue;
				if (ReadShortcut(link) is not { } shortcut)
					continue;
				string relativeFolder = Path.GetDirectoryName(Path.GetRelativePath(folder, link.FullName)) ?? "";
				string folderKey = relativeFolder is "" or "." ? "" : relativeFolder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)[0];
				if (folderKey.Length == 0)
				{
					shortcuts.Add(shortcut);
					continue;
				}
				string folderPath = Path.Combine(folder, folderKey);
				shortcuts.Add(new StartFolderShortcut(shortcut.Name, shortcut.Path, shortcut.Program, shortcut.HasArguments,
					folderKey, GetFolderDisplayName(folderPath, folderKey)));
			}
		}
		return shortcuts;
	}

	private static string GetFolderDisplayName(string folderPath, string fallback)
	{
		return FolderNameCache.GetOrAdd(folderPath, _ =>
		{
			string? name = InstalledAppCatalog.GetDisplayName(folderPath);
			return string.IsNullOrWhiteSpace(name) ? fallback : name;
		});
	}

	private static StartFolderShortcut? ReadShortcut(FileInfo link)
	{
		DateTime written = link.LastWriteTimeUtc;
		if (Cache.TryGetValue(link.FullName, out var cached) && cached.Written == written)
			return cached.Shortcut;

		string target;
		string arguments;
		if (link.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
		{
			target = ReadInternetShortcutUrl(link) ?? "";
			arguments = "";
		}
		else
		{
			(target, _, arguments) = ShortcutResolver.ResolveShortcut(link.FullName);
		}
		StartFolderShortcut? shortcut = null;
		if (target.Length > 0)
		{
			// An unavailable target can reappear without the shortcut itself changing.
			if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
				!target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !File.Exists(target))
				return null;
			string name = InstalledAppCatalog.GetDisplayName(link.FullName) ?? Path.GetFileNameWithoutExtension(link.Name);
			shortcut = new StartFolderShortcut(name, link.FullName, target, !string.IsNullOrWhiteSpace(arguments));
		}
		Cache[link.FullName] = (written, shortcut);
		return shortcut;
	}

	private static string? ReadInternetShortcutUrl(FileInfo link)
	{
		try
		{
			foreach (string line in File.ReadLines(link.FullName))
			{
				string trimmed = line.Trim();
				if (trimmed.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
				{
					string url = trimmed.Substring(4).Trim();
					if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
						url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
						return url;
				}
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
		{
		}
		return null;
	}
}
