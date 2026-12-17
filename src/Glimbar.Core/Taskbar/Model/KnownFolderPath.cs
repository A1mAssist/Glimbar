using System;
using System.IO;
using Glimbar.Core.UiSupport;

namespace Glimbar.Core.Taskbar.Model;

public static class KnownFolderPath
{
	public static string CanonicalizeExecutablePath(string? path, string localAppData, Func<Guid, string?> knownFolder)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return "";
		}
		string candidate = path.Trim();
		if (candidate.Length >= 2 && candidate[0] == '"' && candidate[^1] == '"')
		{
			candidate = candidate[1..^1].Trim();
		}
		if (candidate.Length == 0)
		{
			return "";
		}
		candidate = Environment.ExpandEnvironmentVariables(candidate);
		string resolved = ResolveExecutablePath(candidate, localAppData, knownFolder);
		if (resolved.Length == 0)
		{
			return "";
		}
		try
		{
			return Path.GetFullPath(resolved);
		}
		catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
		{
			return "";
		}
	}

	public static string ResolveExecutablePath(string appIdOrPath, string localAppData, Func<Guid, string?> knownFolder)
	{
		if (string.IsNullOrWhiteSpace(appIdOrPath))
		{
			return "";
		}
		string? squirrelPath = AppLaunchPathResolver.ResolveSquirrelAppIdPath(appIdOrPath, localAppData);
		if (squirrelPath != null)
		{
			return squirrelPath;
		}
		if (AumidParser.TryParseAppUserModelId(appIdOrPath, out Guid folderId, out string path))
		{
			string? folderPath = knownFolder(folderId);
			if (folderPath == null || folderPath.Length <= 0 || !AumidParser.IsExecutablePath(Path.Combine(folderPath, path)))
			{
				return "";
			}
			return Path.Combine(folderPath, path);
		}
		if (!AumidParser.IsExecutablePath(appIdOrPath))
		{
			return "";
		}
		return appIdOrPath;
	}
}
