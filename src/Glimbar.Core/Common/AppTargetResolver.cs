using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.Common;

public static class AppTargetResolver
{
	private const string _shellAppsPrefix = "shell:AppsFolder\\";

	public static bool IsResolvableTarget(string target)
	{
		if (string.IsNullOrWhiteSpace(target))
		{
			return false;
		}
		if (target.StartsWith(_shellAppsPrefix, StringComparison.OrdinalIgnoreCase))
		{
			var appId = target.AsSpan(_shellAppsPrefix.Length);
			return !appId.IsEmpty && !appId.Contains('!');
		}
		if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || target.Contains("://", StringComparison.Ordinal))
		{
			return false;
		}
		return Path.IsPathFullyQualified(target);
	}

	public static string? ChooseTarget(IReadOnlyList<string> candidates, Func<string, string?> targetOf, string? program, Func<string, bool> isProgram)
	{
		if (candidates.Count == 1)
		{
			return candidates[0];
		}
		if (candidates.Count > 1)
		{
			var ordered = candidates.OrderBy(CountPathSeparators).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
			return program is null ? ordered[0] : ordered.FirstOrDefault(path => PathsEqual(targetOf(path), program)) ?? ordered[0];
		}
		if (program == null || !isProgram(program))
		{
			return null;
		}
		return program;
	}

	private static int CountPathSeparators(string path)
	{
		return path.Count(character => character is '/' or '\\');
	}

	private static bool PathsEqual(string? leftPath, string right)
	{
		return leftPath is not null && string.Equals(leftPath.TrimEnd('\\', '/'), right.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
	}
}
