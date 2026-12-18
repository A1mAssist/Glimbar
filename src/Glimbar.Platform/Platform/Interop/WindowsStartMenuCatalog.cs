using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Platform.Interop;

internal sealed record StartMenuCatalogItem
{
	public string Name { get; }

	public InstalledApp? App { get; }

	public IReadOnlyList<InstalledApp>? Apps { get; }

	public bool IsFolder => Apps is not null;

	public StartMenuCatalogItem(InstalledApp app)
	{
		Name = app.Name;
		App = app;
	}

	public StartMenuCatalogItem(string name, IReadOnlyList<InstalledApp> apps)
	{
		Name = name;
		Apps = apps;
	}
}

/// <summary>
/// Mirrors Windows' All apps folders: shortcuts under Start Menu Programs fold into
/// app folders while Store apps and standalone shortcuts stay unique top-level items.
/// </summary>
internal static class WindowsStartMenuCatalog
{
	private const string AppsFolderPrefix = "shell:AppsFolder\\";
	private const string WindowsToolsAppPath = AppsFolderPrefix + "Microsoft.Windows.AdministrativeTools";
	private const string WindowsToolsGroupKey = "\0WindowsTools";
	private static readonly HashSet<string> _windowsToolsFolders = new(StringComparer.OrdinalIgnoreCase)
	{
		"Accessories",
		"Administrative Tools",
		"System Tools",
		"Windows PowerShell"
	};

	public static IReadOnlyList<StartMenuCatalogItem> Build(
		IReadOnlyList<InstalledApp> installedApps,
		IReadOnlyList<StartFolderShortcut> shortcuts)
	{
		Dictionary<string, InstalledApp> byName = new(StringComparer.CurrentCultureIgnoreCase);
		Dictionary<string, InstalledApp> byExecutable = new(StringComparer.OrdinalIgnoreCase);
		foreach (InstalledApp app in installedApps)
		{
			byName.TryAdd(app.Name, app);
			if (AppNameMatcher.GetExecutableStem(app.ShellPath) is { } stem)
				byExecutable.TryAdd(stem, app);
		}
		HashSet<string> placedAtRoot = new(StringComparer.OrdinalIgnoreCase);
		HashSet<string> inFolders = new(StringComparer.OrdinalIgnoreCase);
		InstalledApp? FindKnown(StartFolderShortcut shortcut)
		{
			if (byName.TryGetValue(shortcut.Name, out InstalledApp? named))
				return named;
			if (!shortcut.HasArguments && AppNameMatcher.GetExecutableStem(shortcut.Program) is { } stem &&
				byExecutable.TryGetValue(stem, out InstalledApp? byProgram))
				return byProgram;
			return null;
		}
		InstalledApp? Match(StartFolderShortcut shortcut)
		{
			InstalledApp? known = FindKnown(shortcut);
			return known is not null && !placedAtRoot.Contains(known.ShellPath) && !inFolders.Contains(known.ShellPath)
				? known
				: null;
		}

		List<InstalledApp> rootExtras = new();
		foreach (StartFolderShortcut shortcut in shortcuts)
		{
			if (shortcut.Folder.Length != 0)
				continue;
			if (Match(shortcut) is { } matched)
			{
				placedAtRoot.Add(matched.ShellPath);
				continue;
			}
			if (IsLaunchableShortcut(shortcut))
				rootExtras.Add(new InstalledApp(shortcut.Name, shortcut.Path));
		}

		Dictionary<string, List<StartFolderShortcut>> groups = new(StringComparer.OrdinalIgnoreCase);
		foreach (StartFolderShortcut shortcut in shortcuts)
		{
			if (shortcut.Folder.Length == 0)
				continue;
			string key = _windowsToolsFolders.Contains(shortcut.Folder) ? WindowsToolsGroupKey : shortcut.Folder;
			if (!groups.TryGetValue(key, out List<StartFolderShortcut>? entries))
				groups[key] = entries = new List<StartFolderShortcut>();
			entries.Add(shortcut);
		}

		InstalledApp? windowsToolsApp = installedApps.FirstOrDefault(app =>
			string.Equals(app.ShellPath, WindowsToolsAppPath, StringComparison.OrdinalIgnoreCase));
		List<StartMenuCatalogItem> items = new();
		foreach (var group in groups)
		{
			bool windowsTools = group.Key == WindowsToolsGroupKey;
			string folderName = windowsTools
				? windowsToolsApp?.Name ?? GetFolderName(group.Value, "Administrative Tools", "Windows Tools")
				: GetFolderName(group.Value, group.Key, group.Key);
			List<InstalledApp> children = new();
			HashSet<string> childPaths = new(StringComparer.OrdinalIgnoreCase);
			HashSet<string> childNames = new(StringComparer.CurrentCultureIgnoreCase);
			foreach (StartFolderShortcut shortcut in group.Value)
			{
				InstalledApp? app = Match(shortcut);
				if (app is null)
				{
					if (FindKnown(shortcut) is not null)
						continue;
					if (!IsLaunchableShortcut(shortcut))
						continue;
					app = new InstalledApp(shortcut.Name, shortcut.Path);
				}
				if (!childPaths.Add(app.ShellPath) || !childNames.Add(app.Name))
					continue;
				inFolders.Add(app.ShellPath);
				children.Add(app);
			}
			if (children.Count == 0)
				continue;
			if (windowsTools && windowsToolsApp is not null)
				inFolders.Add(windowsToolsApp.ShellPath);
			items.Add(new StartMenuCatalogItem(folderName, StartMenuAppAlphabet.Sort(children, app => app.Name)));
		}

		HashSet<string> topLevelPaths = new(StringComparer.OrdinalIgnoreCase);
		HashSet<string> topLevelNames = new(StringComparer.CurrentCultureIgnoreCase);
		foreach (InstalledApp app in installedApps)
		{
			if (inFolders.Contains(app.ShellPath) || !topLevelPaths.Add(app.ShellPath) || !topLevelNames.Add(app.Name))
				continue;
			items.Add(new StartMenuCatalogItem(app));
		}
		foreach (InstalledApp app in rootExtras)
		{
			if (!topLevelPaths.Add(app.ShellPath) || !topLevelNames.Add(app.Name))
				continue;
			items.Add(new StartMenuCatalogItem(app));
		}
		return StartMenuAppAlphabet.Sort(items, item => item.Name);
	}

	private static string GetFolderName(IReadOnlyList<StartFolderShortcut> shortcuts, string physicalName, string fallback)
	{
		foreach (StartFolderShortcut shortcut in shortcuts)
		{
			if (!string.IsNullOrWhiteSpace(shortcut.FolderDisplayName) &&
				!string.Equals(shortcut.FolderDisplayName, physicalName, StringComparison.OrdinalIgnoreCase))
				return shortcut.FolderDisplayName;
		}
		foreach (StartFolderShortcut shortcut in shortcuts)
		{
			if (!string.IsNullOrWhiteSpace(shortcut.FolderDisplayName))
				return shortcut.FolderDisplayName;
		}
		return fallback;
	}

	private static bool IsLaunchableShortcut(StartFolderShortcut shortcut)
	{
		if (string.IsNullOrWhiteSpace(shortcut.Name) || !StartMenuShortcutFilter.IsEligibleShortcutName(shortcut.Name))
			return false;
		return shortcut.Program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
			shortcut.Program.EndsWith(".msc", StringComparison.OrdinalIgnoreCase);
	}
}
