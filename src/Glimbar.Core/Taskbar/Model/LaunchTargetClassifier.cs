using System;
using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class LaunchTargetClassifier
{
	private const string _appsFolderPrefix = "shell:AppsFolder\\";

	private static readonly string[] _launchableExtensions = new string[5]
	{
		".exe",
		".lnk",
		".bat",
		".cmd",
		".msc"
	};

	public static bool CanRunAsAdministrator(string target)
	{
		if (string.IsNullOrWhiteSpace(target))
		{
			return false;
		}
		if (target.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			string appId = target.Substring("shell:AppsFolder\\".Length);
			if (appId.Length > 0)
			{
				return !appId.Contains('!');
			}
			return false;
		}
		if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || target.Contains("://", StringComparison.Ordinal))
		{
			return false;
		}
		return _launchableExtensions.Any((string extension) => target.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
	}
}
