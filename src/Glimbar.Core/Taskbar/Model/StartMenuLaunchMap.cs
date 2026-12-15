using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class StartMenuLaunchMap
{
	private const string _appsFolderPrefix = "shell:AppsFolder\\";

	public static IReadOnlyDictionary<string, string> AddLaunchAliases(IReadOnlyCollection<string> pinnedPaths, IReadOnlyDictionary<string, string> launchMap, IEnumerable<(string Key, string Launch)> running)
	{
		return AddRunningAppAliases(pinnedPaths, launchMap, running.Select(((string Key, string Launch) launchEntry) => (Key: launchEntry.Key, Launch: launchEntry.Launch, "")));
	}

	public static IReadOnlyDictionary<string, string> AddRunningAppAliases(IReadOnlyCollection<string> pinnedPaths, IReadOnlyDictionary<string, string> launchMap, IEnumerable<(string Key, string Launch, string Program)> running)
	{
		HashSet<string> pinned = pinnedPaths.Select(TrayAppResolver.NormalizeAppKey).Where(key => key.Length > 0).ToHashSet();
		Dictionary<string, string>? updated = null;
		foreach (var (key, launch, program) in running)
		{
			string appKey = TrayAppResolver.NormalizeAppKey(key);
			if (appKey.Length == 0 || pinned.Contains(appKey) || launchMap.ContainsKey(appKey))
			{
				continue;
			}
			string launchKey = ResolveLaunchKey(launch);
			if (launchKey.Length == 0 || launchKey == appKey)
			{
				continue;
			}
			string? target = pinned.Contains(launchKey) ? launchKey : launchMap.GetValueOrDefault(launchKey);
			if (target is null || (IsBareName(appKey) && IsBareName(target) && SameExecutableName(launch, program)))
			{
				continue;
			}
			updated ??= new Dictionary<string, string>(launchMap);
			updated[appKey] = target;
		}
		return updated ?? launchMap;
	}

	private static bool IsBareName(string name)
	{
		if (name.Length > 0 && !name.Contains('\\'))
		{
			return !name.Contains('/');
		}
		return false;
	}

	private static bool SameExecutableName(string? left, string? right)
	{
		if (!string.IsNullOrWhiteSpace(right))
		{
			return TrayAppResolver.NormalizeAppKey(left) == TrayAppResolver.NormalizeAppKey(right);
		}
		return false;
	}

	private static string ResolveLaunchKey(string? launch)
	{
		if (string.IsNullOrWhiteSpace(launch))
		{
			return "";
		}
		if (!launch.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			return TrayAppResolver.GetAppKey(null, launch);
		}
		return TrayAppResolver.GetAppKey(launch.Substring("shell:AppsFolder\\".Length), null);
	}
}
