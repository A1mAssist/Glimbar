using System;
using System.IO;
using System.Text;

namespace Glimbar.Core.Taskbar.Model;

/// <summary>
/// Expands %VARIABLE% tokens in Start menu link paths. A process started without the
/// usual shell environment can lack variables such as ALLUSERSPROFILE even though the
/// folder exists, so well-known folders fall back to the shell's own location.
/// </summary>
public static class StartMenuPinPath
{
	public static string Expand(string? path) => Expand(path, Environment.GetEnvironmentVariable);

	public static string Expand(string? path, Func<string, string?> lookup)
	{
		if (string.IsNullOrEmpty(path) || !path.Contains('%'))
			return path ?? "";

		var result = new StringBuilder(path.Length + 16);
		int index = 0;
		while (index < path.Length)
		{
			int open = path.IndexOf('%', index);
			int close = open < 0 ? -1 : path.IndexOf('%', open + 1);
			if (close < 0)
			{
				result.Append(path, index, path.Length - index);
				break;
			}
			result.Append(path, index, open - index);
			string name = path[(open + 1)..close];
			string? value = name.Length == 0 ? null : lookup(name);
			if (string.IsNullOrEmpty(value))
				value = KnownFolder(name);
			if (string.IsNullOrEmpty(value))
				result.Append(path, open, close - open + 1);
			else
				result.Append(value);
			index = close + 1;
		}
		return result.ToString();
	}

	private static string? KnownFolder(string name) => name.ToUpperInvariant() switch
	{
		"ALLUSERSPROFILE" or "PROGRAMDATA" => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
		"APPDATA" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
		"LOCALAPPDATA" => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"USERPROFILE" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
		"PUBLIC" => Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)),
		_ => null
	};
}
