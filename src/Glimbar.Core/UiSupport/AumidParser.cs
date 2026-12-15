using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public static class AumidParser
{
	private const string _notifyIconAumidPrefix = "NotifyIconGeneratedAumid_";

	private const int _maxSuffixLength = 20;

	public static bool TryParseAppUserModelId(string? appId, out Guid appGuid, out string targetPath)
	{
		appGuid = Guid.Empty;
		targetPath = "";
		if (string.IsNullOrEmpty(appId) || appId[0] != '{')
		{
			return false;
		}
		int closingBrace = appId.IndexOf('}');
		if (closingBrace < 2 || closingBrace + 2 >= appId.Length || appId[closingBrace + 1] is not ('/' or '\\'))
		{
			return false;
		}
		if (!Guid.TryParse(appId.AsSpan(1, closingBrace - 1), out appGuid))
		{
			return false;
		}
		targetPath = appId[(closingBrace + 2)..].Replace('/', '\\');
		return targetPath.Length > 0;
	}

	public static bool IsExecutablePath([NotNullWhen(true)] string? path)
	{
		if (!string.IsNullOrWhiteSpace(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0)
		{
			return Path.IsPathFullyQualified(path);
		}
		return false;
	}

	public static string? ParseNotifyIconId(string? path)
	{
		if (path == null || !path.StartsWith(_notifyIconAumidPrefix, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string suffix = path[_notifyIconAumidPrefix.Length..];
		return suffix.Length is > 0 and <= _maxSuffixLength && suffix.All(char.IsAsciiDigit) ? suffix : null;
	}

	public static bool HasSupportedExtension(string? path)
	{
		if (IsDriveQualifiedPath(path))
		{
			if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
			{
				return path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase);
			}
			return true;
		}
		return false;
	}

	public static bool IsExistingExecutable([NotNullWhen(true)] string? path) =>
		IsDriveQualifiedPath(path) && IsExecutablePath(path);

	public static bool IsToastActivatorId(string? value)
	{
		if (value != null && !value.Contains('!'))
		{
			if (!value.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase))
			{
				return value.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase);
			}
			return true;
		}
		return false;
	}

	private static bool IsDriveQualifiedPath([NotNullWhen(true)] string? path)
	{
		if (path != null && path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' && !path.Contains("..", StringComparison.Ordinal))
		{
			return path.IndexOfAny(Path.GetInvalidPathChars()) < 0;
		}
		return false;
	}
}
