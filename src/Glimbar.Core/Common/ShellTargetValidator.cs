using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Core.Common;

public static class ShellTargetValidator
{
	private const string _shellAppsPrefix = "shell:AppsFolder\\";

	public const string AppsFeaturesSettingsUri = "ms-settings:appsfeatures";

	private static readonly string[] _blockedShortcutNames = new string[11]
	{
		"cmd.exe",
		"powershell.exe",
		"powershell_ise.exe",
		"explorer.exe",
		"rundll32.exe",
		"msiexec.exe",
		"wscript.exe",
		"cscript.exe",
		"mshta.exe",
		"conhost.exe",
		"regsvr32.exe"
	};

	private static readonly string[] _blockedShellPrefixes = new string[3]
	{
		"{F38BF404-1D43-42F2-9305-67DE0B28FC23}",
		"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}",
		"{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}"
	};

	public static bool IsAllowedShortcut(StartFolderShortcut shortcut, string folder)
	{
		if (IsUnderFolder(shortcut.Program, folder))
		{
			if (shortcut.HasArguments)
			{
				return !_blockedShortcutNames.Contains(shortcut.Program.Substring(shortcut.Program.LastIndexOf('\\') + 1), StringComparer.OrdinalIgnoreCase);
			}
			return true;
		}
		return false;
	}

	public static bool IsAllowedTarget(string target, string? name, IEnumerable<StartFolderShortcut> shortcuts, string folder)
	{
		if (target.StartsWith(_shellAppsPrefix, StringComparison.OrdinalIgnoreCase) &&
			_blockedShellPrefixes.Any(prefix => target.AsSpan(_shellAppsPrefix.Length).StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase)))
		{
			return false;
		}
		if (TryGetPackageFamilyName(target) != null)
		{
			return true;
		}
		return !shortcuts.Any((StartFolderShortcut shortcut) => (string.Equals(shortcut.Path, target, StringComparison.OrdinalIgnoreCase) || string.Equals(shortcut.Name, name, StringComparison.CurrentCultureIgnoreCase)) && IsAllowedShortcut(shortcut, folder));
	}

	public static bool IsUnderFolder(string target, string folder)
	{
		if (folder.Length > 0)
		{
			return target.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	public static string? TryGetPackageFamilyName(string target)
	{
		string appId = target.StartsWith(_shellAppsPrefix, StringComparison.OrdinalIgnoreCase) ? target[_shellAppsPrefix.Length..] : target;
		int appSeparator = appId.IndexOf('!');
		if (appSeparator <= 0)
		{
			return null;
		}
		string familyName = appId[..appSeparator];
		if (familyName.Count(c => c == '_') != 1 || !familyName.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_'))
		{
			return null;
		}
		return familyName;
	}
}
