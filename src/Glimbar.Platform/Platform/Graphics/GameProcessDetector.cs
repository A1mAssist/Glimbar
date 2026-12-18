using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class GameProcessDetector
{
	private static readonly string[] _gameInstallPathFragments = new string[15]
	{
		"\\steamapps\\common\\",
		"\\epic games\\",
		"\\xboxgames\\",
		"\\riot games\\",
		"\\battle.net\\",
		"\\gog games\\",
		"\\gog galaxy\\games\\",
		"\\ea games\\",
		"\\electronic arts\\",
		"\\ubisoft\\ubisoft game launcher\\games\\",
		"\\rockstar games\\",
		"\\amazon games\\library\\",
		"\\itch\\apps\\",
		"\\hoyoplay\\games\\",
		"\\genshin impact\\"
	};

	private static readonly HashSet<string> _knownGameProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"crosvm",
		"googleplaygames",
		"hd-player",
		"bluestacks",
		"dnplayer",
		"ldplayer",
		"mumuplayer",
		"mumunxmain",
		"nox",
		"noxvmhandle",
		"memu",
		"gameloop",
		"androidemulator",
		"robloxplayerbeta",
		"minecraft.windows",
		"fortniteclient-win64-shipping",
		"valorant-win64-shipping",
		"leagueoflegends",
		"league of legends",
		"osu!",
		"overwatch",
		"cs2",
		"dota2",
		"gta5",
		"rocketleague",
		"r5apex",
		"eldenring"
	};

	private static readonly string[] _excludedPathFragments = new string[19]
	{
		"\\steam\\steam.exe",
		"\\steamwebhelper",
		"\\epicgameslauncher",
		"\\battle.net\\battle.net",
		"\\battle.net\\agent",
		"\\riot games\\riot client\\",
		"\\riotclient",
		"\\eadesktop",
		"\\ea desktop\\",
		"\\ubisoftconnect",
		"\\upc.exe",
		"\\rockstar games\\launcher\\",
		"\\galaxyclient",
		"\\amazon games\\app\\",
		"\\hoyoplay\\launcher",
		"\\wallpaper_engine\\",
		"\\blender\\",
		"unrealeditor",
		"\\steamvr\\"
	};

	private static readonly Dictionary<(int Pid, string Name), bool> _gameProcessCache = new Dictionary<(int, string), bool>();

	private static readonly object _cacheLock = new object();

	[ThreadStatic]
	private static char[]? _imagePathBuffer;

	public static bool IsGameProcess(int processId, string processName, nint hwnd = 0)
	{
		if (processId <= 0)
		{
			return false;
		}
		if (MinecraftWindowDetector.IsMinecraftTitle(processName))
		{
			if (hwnd != 0)
			{
				return IsMinecraftWindow(hwnd);
			}
			return false;
		}
		lock (_cacheLock)
		{
			if (_gameProcessCache.TryGetValue((processId, processName), out var cachedResult))
			{
				return cachedResult;
			}
			bool isGame = MatchesGameNameOrPath(processId, processName);
			if (_gameProcessCache.Count > 256)
			{
				_gameProcessCache.Clear();
			}
			_gameProcessCache[(processId, processName)] = isGame;
			return isGame;
		}
	}

	private static bool MatchesGameNameOrPath(int processId, string processName)
	{
		if (_knownGameProcessNames.Contains(processName))
		{
			return true;
		}
		string imagePath = GetProcessImagePath(processId).ToLowerInvariant();
		if (imagePath.Length == 0)
		{
			return false;
		}
		if (_excludedPathFragments.Any(imagePath.Contains))
		{
			return false;
		}
		if (imagePath.Contains("\\google\\play games\\"))
		{
			return true;
		}
		return _gameInstallPathFragments.Any(imagePath.Contains);
	}

	private static bool IsMinecraftWindow(nint window)
	{
		char[] buffer = new char[128];
		int classLength = Win32NativeApi.GetClassName(window, buffer, buffer.Length);
		string className = ((classLength > 0) ? new string(buffer, 0, classLength) : "");
		int titleLength = WindowTitleReader.Read(window, buffer);
		string title = ((titleLength > 0) ? new string(buffer, 0, titleLength) : "");
		return MinecraftWindowDetector.IsMinecraftClass(className, title);
	}

	private static string GetProcessImagePath(int processId)
	{
		return QueryProcessImagePath(processId);
	}

	internal static string QueryProcessImagePath(int processId)
	{
		nint processHandle = Win32NativeApi.OpenProcess(4096u, false, (uint)processId);
		if (processHandle == 0)
		{
			return "";
		}
		try
		{
			char[] pathBuffer = _imagePathBuffer ??= new char[1024];
			uint length = (uint)pathBuffer.Length;
			return Win32NativeApi.QueryFullProcessImageName(processHandle, 0u, pathBuffer, ref length) ? new string(pathBuffer, 0, (int)length) : "";
		}
		finally
		{
			Win32NativeApi.CloseHandle(processHandle);
		}
	}
}
