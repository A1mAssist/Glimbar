using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public static class BrowserCatalog
{
	private static readonly (string Id, string Process)[] _knownBrowsers = new (string, string)[3]
	{
		("308046b0af4a39cb", "firefox"),
		("microsoft.microsoftedge", "msedge"),
		("thebrowsercompany.arc", "arc")
	};

	public static bool IsBrowserSession(string appId, string processName, string windowTitle)
	{
		string normalizedProcess = NormalizeProcessName(processName);
		if (normalizedProcess.Length == 0)
		{
			return false;
		}
		string title = windowTitle.ToLowerInvariant();
		foreach (string browserProcess in GetProcessNames(appId))
		{
			if (browserProcess == normalizedProcess)
			{
				return true;
			}
		}
		string? extensionId = GetExtensionId(appId);
		if (extensionId != null)
		{
			return MatchesExtension(title, extensionId);
		}
		return false;
	}

	private static bool MatchesExtension(string title, string extensionToken)
	{
		if (title.Contains(extensionToken, StringComparison.Ordinal))
		{
			return true;
		}
		int separator = extensionToken.LastIndexOf('_');
		string prefix = extensionToken.Substring(0, separator);
		string suffix = extensionToken.Substring(separator + 1);
		if (suffix.Length > 0 && title.Contains(prefix + "_", StringComparison.Ordinal))
		{
			return title.Contains("__" + suffix, StringComparison.Ordinal);
		}
		return false;
	}

	public static IReadOnlyList<string> GetProcessNames(string appId)
	{
		string normalized = appId.Trim().ToLowerInvariant();
		if (normalized.Length == 0)
		{
			return Array.Empty<string>();
		}
		List<string> processes = new List<string>();
		foreach (var (idPrefix, processName) in _knownBrowsers)
		{
			if (normalized.StartsWith(idPrefix, StringComparison.Ordinal))
			{
				processes.Add(processName);
			}
		}
		int appSeparator = normalized.IndexOf('!');
		if (appSeparator >= 0)
		{
			processes.Add(NormalizeProcessName(normalized.Substring(appSeparator + 1)));
			return processes;
		}
		int extensionMarker = normalized.IndexOf("._crx_", StringComparison.Ordinal);
		if (extensionMarker > 0)
		{
			processes.Add(NormalizeProcessName(normalized.Substring(0, extensionMarker)));
			return processes;
		}
		processes.Add(NormalizeProcessName(normalized));
		return processes;
	}

	public static string? GetExtensionId(string appId)
	{
		string normalized = appId.Trim().ToLowerInvariant();
		int appSeparator = normalized.IndexOf('!');
		if (appSeparator <= 0)
		{
			return null;
		}
		string extensionId = normalized.Substring(0, appSeparator);
		if (!extensionId.Contains('_'))
		{
			return null;
		}
		return extensionId;
	}

	private static string NormalizeProcessName(string processName)
	{
		string normalized = processName.Trim().ToLowerInvariant();
		int pathSeparator = normalized.LastIndexOfAny(new char[2] { '\\', '/' });
		if (pathSeparator >= 0)
		{
			normalized = normalized.Substring(pathSeparator + 1);
		}
		if (normalized.EndsWith(".exe", StringComparison.Ordinal))
		{
			normalized = normalized.Substring(0, normalized.Length - 4);
		}
		return normalized;
	}
}
