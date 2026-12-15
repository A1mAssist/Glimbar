using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Microsoft.Win32;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal static class TaskbarPinStore
{
	private const string _appsFolderPrefix = "shell:AppsFolder\\";

	private const string _taskbandRegistryPath = "HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Taskband";

	private static ulong _lastFavoritesHash;

	private static bool _hasSnapshot;

	public static string GetWindowsTaskbarPinsDirectory()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft\\Internet Explorer\\Quick Launch\\User Pinned\\TaskBar");
	}

	public static IReadOnlyList<TaskbarPin> ReadPins()
	{
		try
		{
			string[] shortcutNames = (Directory.Exists(GetWindowsTaskbarPinsDirectory()) ? Directory.GetFiles(GetWindowsTaskbarPinsDirectory(), "*.lnk").Select(Path.GetFileName).OfType<string>()
				.ToArray() : Array.Empty<string>());
			List<TaskbarPin> pins = new List<TaskbarPin>();
			HashSet<string> seenKeys = new HashSet<string>();
			foreach (WindowsPin windowsPin in PinnedWindowReader.ReadPins(ReadFavoritesBlob(), shortcutNames))
			{
				TaskbarPin taskbarPin = (windowsPin.IsPackaged ? new TaskbarPin("shell:AppsFolder\\" + windowsPin.Name, ShellItemResolver.GetDisplayName("shell:AppsFolder\\" + windowsPin.Name) ?? PackagedAppDisplayName.GetDisplayName(windowsPin.Name), "") : new TaskbarPin(Path.Combine(GetWindowsTaskbarPinsDirectory(), windowsPin.Name), Path.GetFileNameWithoutExtension(windowsPin.Name), ""));
				string appKey = GetFirstPinnedAppKey(taskbarPin);
				if (appKey == null || appKey.Length <= 0 || seenKeys.Add(appKey))
				{
					pins.Add(taskbarPin);
				}
			}
			return pins;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Taskbar: Windows' pins could not be read: " + exception.Message);
			return Array.Empty<TaskbarPin>();
		}
	}

	private static byte[]? ReadFavoritesBlob()
	{
		try
		{
			return Registry.GetValue("HKEY_CURRENT_USER\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Taskband", "Favorites", null) as byte[];
		}
		catch (Exception exception) when (exception is SecurityException || exception is IOException || exception is UnauthorizedAccessException)
		{
			return null;
		}
	}

	public static bool HasPinsChanged()
	{
		byte[] favorites = ReadFavoritesBlob() ?? Array.Empty<byte>();
		ulong favoritesHash = 14695981039346656037uL;
		foreach (byte number in favorites)
		{
			favoritesHash = (favoritesHash ^ number) * 1099511628211L;
		}
		bool changed = _hasSnapshot && favoritesHash != _lastFavoritesHash;
		_lastFavoritesHash = favoritesHash;
		_hasSnapshot = true;
		return changed;
	}

	public static string GetGlimbarPinsDirectory()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "Pinned");
	}

	public static TaskbarPin? CreatePin(string path)
	{
		try
		{
			if (path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
			{
				return new TaskbarPin(path, ShellItemResolver.GetDisplayName(path) ?? PackagedAppDisplayName.GetDisplayName(path.Substring("shell:AppsFolder\\".Length)), "");
			}
			if (!File.Exists(path))
			{
				return null;
			}
			string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(path);
			if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
			{
				string? description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
				return new TaskbarPin(path, string.IsNullOrEmpty(description) ? fileNameWithoutExtension : description, "");
			}
			if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || IsUnderPinnedFolders(path))
			{
				return new TaskbarPin(path, fileNameWithoutExtension, "");
			}
			Directory.CreateDirectory(GetGlimbarPinsDirectory());
			string pinnedPath = Path.Combine(GetGlimbarPinsDirectory(), Path.GetFileName(path));
			int suffix = 2;
			while (File.Exists(pinnedPath))
			{
				string pinnedFolder = GetGlimbarPinsDirectory();
				pinnedPath = Path.Combine(pinnedFolder, $"{fileNameWithoutExtension} ({suffix}).lnk");
				suffix++;
			}
			File.Copy(path, pinnedPath);
			return new TaskbarPin(pinnedPath, fileNameWithoutExtension, "");
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException || exception is NotSupportedException)
		{
			AppLogger.Log("Taskbar: an app dropped on the bar could not be pinned: " + exception.Message);
			return null;
		}
	}

	private static bool IsUnderPinnedFolders(string path)
	{
		string parentDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
		return new string[4]
		{
			Environment.GetFolderPath(Environment.SpecialFolder.Programs),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
			GetWindowsTaskbarPinsDirectory(),
			GetGlimbarPinsDirectory()
		}.Any((string pinnedFolder) => pinnedFolder.Length > 0 && (parentDirectory + Path.DirectorySeparatorChar).StartsWith(pinnedFolder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
	}

	public static string GetDisplayName(TaskbarPin pin)
	{
		if (!pin.Path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			return pin.Name;
		}
		return PackagedAppDisplayName.GetDisplayNameForFamily(pin.Name, pin.Path.Substring("shell:AppsFolder\\".Length));
	}

	public static string? GetPackagedDisplayName(string appId)
	{
		if (!appId.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return PackagedAppDisplayName.GetDisplayName(appId.Substring("shell:AppsFolder\\".Length));
	}

	public static (IReadOnlyList<PinnedApp> Pins, IReadOnlyDictionary<string, string> Aliases) BuildPinnedApps(IReadOnlyList<TaskbarPin> pins)
	{
		List<PinnedApp> pinnedApps = new List<PinnedApp>(pins.Count);
		Dictionary<string, string> aliases = new Dictionary<string, string>();
		foreach (TaskbarPin pin in pins)
		{
			var (appKey, program) = ResolvePinTarget(pin.Path);
			if (pin.Key.Length > 0)
			{
				appKey = TrayAppResolver.GetAppKey(pin.Key, null);
			}
			if (appKey.Length != 0)
			{
				pinnedApps.Add(new PinnedApp(appKey, pin.Path, GetDisplayName(pin)));
				string programKey = TrayAppResolver.GetAppKey(null, program);
				if (programKey.Length > 0 && programKey != appKey)
				{
					aliases.TryAdd(programKey, appKey);
				}
			}
		}
		return (Pins: pinnedApps, Aliases: aliases);
	}

	public static string GetFirstPinnedAppKey(TaskbarPin pin)
	{
		return BuildPinnedApps([pin]).Pins.FirstOrDefault()?.AppKey ?? "";
	}

	private static (string Key, string Program) ResolvePinTarget(string path)
	{
		if (path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
		{
			string packagedAppId = path.Substring("shell:AppsFolder\\".Length);
			return new ValueTuple<string, string>(item2: KnownFolderPath.ResolveExecutablePath(packagedAppId, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), KnownFolderResolver.GetFolderPath), item1: TrayAppResolver.GetAppKey(packagedAppId, null));
		}
		if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			string normalizedPath = AppLaunchPathResolver.NormalizeSquirrelExecutablePath(path, File.Exists) ?? path;
			return (Key: TrayAppResolver.GetAppKey(null, normalizedPath), Program: normalizedPath);
		}
		var (target, appId, arguments) = ShortcutResolver.ResolveShortcut(path);
		string resolvedTarget = AppLaunchPathResolver.ResolveSquirrelUpdateTarget(target, arguments) ?? target;
		return (Key: TrayAppResolver.GetAppKey(appId, (resolvedTarget.Length > 0) ? resolvedTarget : path), Program: resolvedTarget);
	}
}
