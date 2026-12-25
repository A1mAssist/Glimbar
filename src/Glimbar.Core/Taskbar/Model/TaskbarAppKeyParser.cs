using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarAppKeyParser
{
	public const string WildcardKey = "*";

	public static string? BuildProgramKey(string? executablePath)
	{
		string fileName = GetFileNameLower(executablePath);
		if (fileName.Length != 0)
		{
			return "program:" + fileName;
		}
		return null;
	}

	public static bool IsTrayIconVisible(IReadOnlySet<string> visibleKeys, string? executablePath, Guid iconGuid, uint iconId) =>
		IsTrayIconVisible(visibleKeys, BuildTrayIconKey(executablePath, iconGuid, iconId), BuildProgramKey(executablePath));

	public static bool IsTrayIconVisible(IReadOnlySet<string> visibleKeys, string iconKey, string? programKey) =>
		visibleKeys.Contains(iconKey) || visibleKeys.Contains(WildcardKey) || (programKey != null && visibleKeys.Contains(programKey));

	public static string BuildTrayIconKey(string? executablePath, Guid iconGuid, uint iconId)
	{
		if (iconGuid == Guid.Empty)
		{
			return "file:" + GetFileNameLower(executablePath) + "|" + iconId;
		}
		return "id:" + iconGuid.ToString("D");
	}

	public static string? GetTrayIconKeyFromRegistryValues(string? executablePath, string? iconGuidText, int? iconId)
	{
		if (iconGuidText != null && iconGuidText.Length > 0)
		{
			if (!Guid.TryParse(iconGuidText, out var iconGuid))
			{
				if (iconId.HasValue)
				{
					return BuildFileKey(executablePath, iconId.Value);
				}
				return null;
			}
			if (iconGuid != Guid.Empty)
			{
				return "id:" + iconGuid.ToString("D");
			}
		}
		if (iconId.HasValue)
		{
			return BuildFileKey(executablePath, iconId.Value);
		}
		return null;
	}

	private static string? BuildFileKey(string? path, int iconId)
	{
		string fileName = GetFileNameLower(path);
		if (fileName.Length != 0)
		{
			return "file:" + fileName + "|" + (uint)iconId;
		}
		return null;
	}

	public static bool LooksLikeProgramPath(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}
		if (path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\')
		{
			return true;
		}
		if (path.StartsWith(@"\\", StringComparison.Ordinal))
		{
			return path.Length > 2;
		}
		if (path.Length > 4)
		{
			return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static string GetFileNameLower(string? path)
	{
		if (string.IsNullOrEmpty(path))
		{
			return "";
		}
		int separatorIndex = path.AsSpan().LastIndexOfAny('\\', '/');
		return ((separatorIndex >= 0) ? path.Substring(separatorIndex + 1) : path).ToLowerInvariant();
	}
}
