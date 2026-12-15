using System;
using System.IO;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Taskbar.Model;

public static class AppLaunchPathResolver
{
	private const string _squirrelUpdateExeName = "Update.exe";

	public static string? NormalizeSquirrelExecutablePath(string? executablePath, Func<string, bool> fileExists)
	{
		if (string.IsNullOrEmpty(executablePath))
		{
			return executablePath;
		}
		string? versionDirectory = Path.GetDirectoryName(executablePath);
		if (versionDirectory == null || !SquirrelAppFolderRegex.GetRegex().IsMatch(Path.GetFileName(versionDirectory)))
		{
			return executablePath;
		}
		string? appRoot = Path.GetDirectoryName(versionDirectory);
		if (appRoot == null || !fileExists(Path.Combine(appRoot, "Update.exe")))
		{
			return executablePath;
		}
		return Path.Combine(appRoot, Path.GetFileName(executablePath));
	}

	public static string? ResolveSquirrelUpdateTarget(string updaterPath, string arguments)
	{
		if (!string.Equals(Path.GetFileName(updaterPath), "Update.exe", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		Match match = ProcessStartArgumentRegex.GetRegex().Match(arguments);
		if (!match.Success)
		{
			return null;
		}
		string executableName = (match.Groups["quoted"].Success ? match.Groups["quoted"].Value : match.Groups["bare"].Value);
		if (executableName.Length == 0 || executableName.IndexOfAny(new char[3] { '\\', '/', ':' }) >= 0)
		{
			return null;
		}
		return Path.Combine(Path.GetDirectoryName(updaterPath) ?? "", executableName);
	}

	public static string? ResolveSquirrelAppIdPath(string appId, string localAppData)
	{
		Match match = SquirrelPackageRegex.GetRegex().Match(appId);
		if (!match.Success)
		{
			return null;
		}
		return Path.Combine(localAppData, match.Groups["folder"].Value, match.Groups["program"].Value + ".exe");
	}

	public static (string Program, string Arguments)? GetSquirrelFallbackCommand(string executablePath, Func<string, bool> fileExists)
	{
		string? appRoot = GetSquirrelAppRoot(executablePath);
		if (appRoot == null || fileExists(executablePath))
		{
			return null;
		}
		string updaterPath = Path.Combine(appRoot, "Update.exe");
		if (!fileExists(updaterPath))
		{
			return null;
		}
		return (updaterPath, "--processStart \"" + Path.GetFileName(executablePath) + "\"");
	}

	public static bool AreDifferentVersionsOfSameSquirrelApp(string firstPath, string secondPath)
	{
		string? firstRoot = GetSquirrelAppRoot(firstPath);
		if (firstRoot != null)
		{
			string? secondRoot = GetSquirrelAppRoot(secondPath);
			if (secondRoot != null && firstRoot.Equals(secondRoot, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(firstPath).Equals(Path.GetFileName(secondPath), StringComparison.OrdinalIgnoreCase))
			{
				return !firstPath.Equals(secondPath, StringComparison.OrdinalIgnoreCase);
			}
		}
		return false;
	}

	private static string? GetSquirrelAppRoot(string executablePath)
	{
		if (!executablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string? directoryName = Path.GetDirectoryName(executablePath);
		if (directoryName == null || !SquirrelAppFolderRegex.GetRegex().IsMatch(Path.GetFileName(directoryName)))
		{
			return null;
		}
		return Path.GetDirectoryName(directoryName);
	}
}
