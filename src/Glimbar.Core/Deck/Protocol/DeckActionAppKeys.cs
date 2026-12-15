using System;
using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public static class DeckActionAppKeys
{
	private const ushort _keyAlt = 18;

	private const ushort _keyEnter = 13;

	private const ushort _keyShift = 16;

	private const ushort _keyLeftWindows = 91;

	private const ushort _keyF = 70;

	private const ushort _keyF11 = 122;

	private static readonly HashSet<string> _browserProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"chrome",
		"msedge",
		"firefox",
		"brave",
		"opera",
		"vivaldi",
		"arc",
		"zen"
	};

	private static readonly HashSet<string> _mediaProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"vlc",
		"mpv",
		"mpvnet",
		"kodi",
		"plex",
		"netflix",
		"stremio"
	};

	private static readonly HashSet<string> _excludedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "AppleTV" };

	private const string _applicationFrameHost = "ApplicationFrameHost";

	public static bool TitleContainsProcess(string processName, string title)
	{
		if (processName.Length > 0)
		{
			return title.Contains(processName, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	public static bool IsLaunchableApp(string processName, bool enabled)
	{
		if (enabled)
		{
			return !_excludedProcesses.Contains(processName);
		}
		return false;
	}

	public static bool ShouldLaunchWithKeys(string processName, bool enabled, string title)
	{
		if (enabled)
		{
			if (!TitleContainsProcess(processName, title))
			{
				return !IsKnownProcess(processName);
			}
			return true;
		}
		return false;
	}

	private static bool IsKnownProcess(string processName)
	{
		if (!_browserProcesses.Contains(processName) && !_mediaProcesses.Contains(processName) && !_excludedProcesses.Contains(processName))
		{
			return processName == "ApplicationFrameHost";
		}
		return true;
	}

	public static IReadOnlyList<ushort[]> GetLaunchKeys(string processName)
	{
		if (_excludedProcesses.Contains(processName))
		{
			return Array.Empty<ushort[]>();
		}
		if (_browserProcesses.Contains(processName))
		{
			return Array.AsReadOnly<ushort[]>(new ushort[2][]
			{
				new ushort[1] { 70 },
				new ushort[1] { 122 }
			});
		}
		if (_mediaProcesses.Contains(processName))
		{
			return Array.AsReadOnly<ushort[]>(new ushort[2][]
			{
				new ushort[1] { 70 },
				new ushort[1] { 122 }
			});
		}
		if (processName == "ApplicationFrameHost")
		{
			return Array.AsReadOnly<ushort[]>(new ushort[2][]
			{
				new ushort[3] { 91, 16, 13 },
				new ushort[1] { 122 }
			});
		}
		return Array.AsReadOnly<ushort[]>(new ushort[2][]
		{
			new ushort[1] { 122 },
			new ushort[2] { 18, 13 }
		});
	}
}
