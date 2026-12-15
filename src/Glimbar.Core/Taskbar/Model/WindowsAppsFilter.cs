using System;
using System.Collections.Generic;
using System.IO;

namespace Glimbar.Core.Taskbar.Model;

public static class WindowsAppsFilter
{
	public const long LaunchDebounceMs = 1500L;

	public static bool CanLaunchTrayAppAsFallback(string? executablePath, string? windowsDirectory, string? currentProcessPath)
	{
		if (string.IsNullOrWhiteSpace(executablePath) || string.IsNullOrWhiteSpace(windowsDirectory))
		{
			return false;
		}
		if (!Path.IsPathFullyQualified(executablePath))
		{
			return false;
		}
		if (IsUnderDirectory(executablePath, windowsDirectory))
		{
			return false;
		}
		if (executablePath.Contains("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return !string.Equals(executablePath, currentProcessPath, StringComparison.OrdinalIgnoreCase);
	}

	public static bool IsWithinLaunchDebounce(long elapsedMs)
	{
		if (elapsedMs >= 0)
		{
			return elapsedMs < LaunchDebounceMs;
		}
		return false;
	}

	public static TaskbarApp? FindMatchingApp(IEnumerable<TaskbarApp> apps, string program, IReadOnlyDictionary<string, string> launchMap)
	{
		string appKey = TrayAppResolver.GetAppKey(null, program);
		string launchKey = (launchMap.TryGetValue(appKey, out string? alias) ? TrayAppResolver.NormalizeAppKey(alias) : appKey);
		TaskbarApp? fallback = null;
		foreach (TaskbarApp app in apps)
		{
			string candidateKey = TrayAppResolver.NormalizeAppKey(app.AppKey);
			if (candidateKey == appKey || candidateKey == launchKey)
			{
				if (app.Windows.Count > 0)
				{
					return app;
				}
				fallback ??= app;
			}
		}
		return fallback;
	}

	private static bool IsUnderDirectory(string path, string directory)
	{
		string alias = directory.TrimEnd(new char[2] { '\\', '/' }) + "\\";
		return path.StartsWith(alias, StringComparison.OrdinalIgnoreCase);
	}
}
