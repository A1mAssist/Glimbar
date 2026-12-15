using System;

namespace Glimbar.Core.Agents.Activity;

public static class AppSessionLog
{
	public record struct SessionSnapshot(string Name, bool NonPackaged, long? Start, long? Stop)
	{
		public bool IsStarted => Start.HasValue && Stop == 0;
	}

	public record struct AppIdentity(string ExecutablePath, string PackageFamily);

	public static string? GetSessionId(string sessionKey)
	{
		int separator = sessionKey.LastIndexOf('#');
		if (separator < 0 || separator == sessionKey.Length - 1)
		{
			return null;
		}
		return sessionKey.Substring(separator + 1);
	}

	public static bool MatchesSession(string sessionKey, string processPath)
	{
		return string.Equals(sessionKey, processPath.Replace('\\', '#'), StringComparison.OrdinalIgnoreCase);
	}

	public static bool ShouldShowSession(SessionSnapshot snapshot, AppIdentity currentApp, Func<string, bool> isForeground, Func<string, bool?> isRunning)
	{
		if (!snapshot.IsStarted)
		{
			return false;
		}
		if (snapshot.NonPackaged)
		{
			if (currentApp.ExecutablePath.Length > 0 && MatchesSession(snapshot.Name, currentApp.ExecutablePath))
			{
				return false;
			}
			if (GetSessionId(snapshot.Name) == null)
			{
				return true;
			}
			return isForeground(snapshot.Name);
		}
		if (currentApp.PackageFamily.Length > 0 && string.Equals(snapshot.Name, currentApp.PackageFamily, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return isRunning(snapshot.Name) ?? true;
	}
}
