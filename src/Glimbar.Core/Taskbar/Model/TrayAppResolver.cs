using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.Core.Integrations;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayAppResolver
{
	private const string _appsFolderPrefix = "shell:AppsFolder\\";

	private const string _appIdPrefix = "Appid:";

	public static string GetAppKey(string? appId, string? program)
	{
		return NormalizeAppKey(string.IsNullOrWhiteSpace(appId) ? program : appId);
	}

	public static nint? FindPreferredWindowHandle(IReadOnlyList<TaskWindow> windows, Func<nint, bool> isEligible)
	{
		return FindPreferredWindowHandle(windows, isEligible, static (test, handle) => test(handle));
	}

	public static nint? FindPreferredWindowHandle<T>(IReadOnlyList<TaskWindow> windows, T state, Func<T, nint, bool> isEligible)
	{
		for (int index = 0; index < windows.Count; index++)
		{
			var window = windows[index];
			if (window.IsActive && isEligible(state, window.Handle))
				return window.Handle;
		}
		for (int index = windows.Count - 1; index >= 0; index--)
		{
			if (isEligible(state, windows[index].Handle))
			{
				return windows[index].Handle;
			}
		}
		return null;
	}

	public static string? ResolveLaunchPath(string? processAppId, string? windowAppId, string? executablePath, Func<string, bool>? inAppsFolder = null)
	{
		if (!string.IsNullOrWhiteSpace(processAppId))
		{
			return _appsFolderPrefix + processAppId;
		}
		if (string.IsNullOrWhiteSpace(windowAppId))
		{
			return executablePath;
		}
		if (IsApplicationFrameHost(executablePath))
		{
			return _appsFolderPrefix + windowAppId.Trim();
		}
		if (IsChromiumWebAppId(windowAppId) || IsPackagedTarget(windowAppId))
		{
			string target = _appsFolderPrefix + windowAppId.Trim();
			if (inAppsFolder is null || inAppsFolder(target))
			{
				return target;
			}
		}
		return executablePath;
	}

	private static bool IsPackagedTarget(string? target)
	{
		if (!string.IsNullOrWhiteSpace(target))
		{
			return NoticeLaunchTarget.Resolve(target, null, null).Kind == NoticeLaunchKind.Packaged;
		}
		return false;
	}

	public static bool IsChromiumWebAppId(string? appId)
	{
		return appId?.Contains("._crx_", StringComparison.OrdinalIgnoreCase) ?? false;
	}

	public static bool IsApplicationFrameHost(string? executablePath)
	{
		return string.Equals(Path.GetFileName(executablePath), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
	}

	public static IReadOnlyList<TaskbarApp> GroupWindowsWithPins(IReadOnlyList<PinnedApp> pins, IReadOnlyList<TaskWindow> windows)
	{
		Dictionary<string, List<TaskWindow>> windowsByKey = new Dictionary<string, List<TaskWindow>>();
		List<string> windowOrder = new List<string>();
		foreach (TaskWindow window in windows)
		{
			string windowKey = NormalizeAppKey(window.AppKey);
			if (!windowsByKey.TryGetValue(windowKey, out var group))
			{
				group = (windowsByKey[windowKey] = new List<TaskWindow>());
				windowOrder.Add(windowKey);
			}
			group.Add(window);
		}
		List<TaskbarApp> apps = new List<TaskbarApp>();
		HashSet<string> pinnedKeys = new HashSet<string>();
		foreach (PinnedApp pin in pins)
		{
			string pinKey = NormalizeAppKey(pin.AppKey);
			if (pinnedKeys.Add(pinKey))
			{
				apps.Add(new TaskbarApp(pinKey, pin.Name, pin.LaunchPath, windowsByKey.GetValueOrDefault(pinKey) ?? new List<TaskWindow>(), true));
			}
		}
		foreach (string appKey in windowOrder)
		{
			if (!pinnedKeys.Contains(appKey))
			{
				List<TaskWindow> appWindows = windowsByKey[appKey];
				apps.Add(new TaskbarApp(appKey, appWindows[0].Title, null, appWindows, false));
			}
		}
		return apps;
	}

	public static TaskbarAppAction ResolveClickAction(TaskbarApp app)
	{
		IReadOnlyList<TaskWindow> windows = app.Windows;
		if (windows.Count == 0)
		{
			return new TaskbarAppAction(TaskbarAppActionKind.Launch, 0);
		}
		int activeIndex = FindActiveWindowIndex(windows);
		if (activeIndex >= 0)
		{
			if (windows.Count != 1)
			{
				return new TaskbarAppAction(TaskbarAppActionKind.Activate, windows[(activeIndex + 1) % windows.Count].Handle);
			}
			return new TaskbarAppAction(TaskbarAppActionKind.Minimize, windows[0].Handle);
		}
		TaskWindow target = windows.FirstOrDefault((TaskWindow window) => !window.IsMinimized) ?? windows[0];
		return new TaskbarAppAction(TaskbarAppActionKind.Activate, target.Handle);
	}

	public static nint? GetActivationTargetIfInactive(TaskbarApp app)
	{
		IReadOnlyList<TaskWindow> windows = app.Windows;
		if (windows.Count == 0 || FindActiveWindowIndex(windows) >= 0)
		{
			return null;
		}
		return (windows.FirstOrDefault((TaskWindow window) => !window.IsMinimized) ?? windows[0]).Handle;
	}

	private static int FindActiveWindowIndex(IReadOnlyList<TaskWindow> windows)
	{
		for (int index = 0; index < windows.Count; index++)
		{
			if (windows[index].IsActive && !windows[index].IsMinimized)
			{
				return index;
			}
		}
		return -1;
	}

	public static string NormalizeAppKey(string? key)
	{
		return (key ?? "").Trim().ToLowerInvariant();
	}

	private static string? ExtractAppId(string? automationId)
	{
		if (automationId is null || !automationId.StartsWith(_appIdPrefix, StringComparison.Ordinal))
		{
			return null;
		}
		string appId = automationId.Substring(_appIdPrefix.Length).Trim();
		return appId.Length > 0 ? appId : null;
	}

	public static string? GetAppKeyFromAutomationId(string? automationId)
	{
		return ExtractAppId(automationId) is string appId ? GetAppKey(appId, null) : null;
	}

	public static IReadOnlyList<string> GetAppKeysFromAutomationId(string? automationId, string localAppData)
	{
		string? appId = ExtractAppId(automationId);
		if (appId is null)
		{
			return Array.Empty<string>();
		}
		string appKey = GetAppKey(appId, null);
		string? path = AppLaunchPathResolver.ResolveSquirrelAppIdPath(appId, localAppData);
		if (path is not null)
		{
			return Array.AsReadOnly<string>([appKey, GetAppKey(null, path)]);
		}
		return [appKey];
	}
}
