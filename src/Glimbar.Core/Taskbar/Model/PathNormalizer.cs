using System;

namespace Glimbar.Core.Taskbar.Model;

public static class PathNormalizer
{
	public static bool IsNetworkPath(string path, Func<char, bool> isNetworkDrive)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}
		if (path.StartsWith("\\\\?\\", StringComparison.Ordinal))
		{
			if (!path.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase))
			{
				if (path.Length > 6 && path[5] == ':')
				{
					return IsNetworkDriveLetter(path[4], isNetworkDrive);
				}
				return false;
			}
			return true;
		}
		if (path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
		{
			return true;
		}
		if (path.Length > 2 && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
		{
			return IsNetworkDriveLetter(path[0], isNetworkDrive);
		}
		return false;
	}

	private static bool IsNetworkDriveLetter(char letter, Func<char, bool> isNetworkDrive)
	{
		if (!char.IsAsciiLetter(letter))
		{
			return false;
		}
		try
		{
			return isNetworkDrive(letter);
		}
		catch (Exception)
		{
			return false;
		}
	}
}
