using System;
using System.IO;
using System.Security;
using Glimbar.App;
using Microsoft.Win32;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal static class AppUserModelRegistry
{
	private const string AppModelKey = "SOFTWARE\\Classes\\AppUserModelId";

	private const string NotifyIconKey = "Control Panel\\NotifyIconSettings";

	public static string? GetRegisteredIconPath(string appId)
	{
		if (!(ReadRegistryValue(Registry.CurrentUser, AppModelKey, appId, "IconUri") is string userIconPath) || !IsSupportedFile(userIconPath))
		{
			if (!(ReadRegistryValue(Registry.LocalMachine, AppModelKey, appId, "IconUri") is string machineIconPath) || !IsSupportedFile(machineIconPath))
			{
				return null;
			}
			return machineIconPath;
		}
		return userIconPath;
	}

	public static string? GetSettingsLogoPath()
	{
		string logoPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ImmersiveControlPanel\\images\\logo.png");
		if (!IsSupportedFile(logoPath))
		{
			return null;
		}
		return logoPath;
	}

	public static string? GetNotifyIconExecutablePath(string appId)
	{
		string? notifyIconId = AumidParser.ParseNotifyIconId(appId);
		if (notifyIconId == null)
		{
			return null;
		}
		string? executablePath = ReadRegistryValue(Registry.CurrentUser, NotifyIconKey, notifyIconId, "ExecutablePath") as string;
		if (executablePath == null)
		{
			return null;
		}
		if (AumidParser.TryParseAppUserModelId(executablePath, out Guid folderId, out string relativePath))
		{
			string? folder = KnownFolderResolver.GetFolderPath(folderId);
			executablePath = ((folder != null) ? Path.Combine(folder, relativePath) : "");
		}
		if (!AumidParser.IsExistingExecutable(executablePath) || !File.Exists(executablePath))
		{
			return null;
		}
		return executablePath;
	}

	public static string GetNonWindowsNotifyIconExecutablePath(string appId)
	{
		string? executablePath = GetNotifyIconExecutablePath(appId);
		if (executablePath == null || executablePath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase))
		{
			return "";
		}
		return executablePath;
	}

	public static byte[]? ReadNotifyIconSnapshot(string appId)
	{
		string? notifyIconId = AumidParser.ParseNotifyIconId(appId);
		if (notifyIconId == null)
		{
			return null;
		}
		return ReadRegistryValue(Registry.CurrentUser, NotifyIconKey, notifyIconId, "IconSnapshot") as byte[];
	}

	private static bool IsSupportedFile(string path)
	{
		if (AumidParser.HasSupportedExtension(path))
		{
			return File.Exists(path);
		}
		return false;
	}

	private static object? ReadRegistryValue(RegistryKey rootKey, string baseKeyPath, string appKeyName, string valueName)
	{
		try
		{
			using RegistryKey? baseKey = rootKey.OpenSubKey(baseKeyPath);
			using RegistryKey? appKey = baseKey?.OpenSubKey(appKeyName);
			return appKey?.GetValue(valueName);
		}
		catch (Exception exception) when (exception is SecurityException || exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException)
		{
			AppLogger.Log("Notifications: what Windows has on " + appKeyName + " could not be read: " + exception.Message);
			return null;
		}
	}
}
