using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Windowing;
using Windows.Management.Deployment;

namespace Glimbar.Platform.Windows;

internal static class PackageDisplayNameResolver
{
	private static readonly ConcurrentDictionary<string, string> DisplayNames = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private const int FamilyNameCapacity = 256;

	public static string GetDisplayName(string appId)
	{
		if (string.IsNullOrWhiteSpace(appId))
		{
			return "";
		}
		if (DisplayNames.TryGetValue(appId, out string? cachedName))
		{
			return cachedName;
		}
		string displayName = ResolveDisplayName(appId);
		if (DisplayNames.Count >= 256)
		{
			DisplayNames.Clear();
		}
		DisplayNames[appId] = displayName;
		return displayName;
	}

	private static string ResolveDisplayName(string appId)
	{
		try
		{
			if (appId.Contains('\\'))
			{
				if (!File.Exists(appId))
				{
					return SensorActivityReader.GetFriendlyName(appId);
				}
				FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(appId);
				string description = (versionInfo.FileDescription ?? "").Trim();
				if (description.Length == 0)
				{
					description = (versionInfo.ProductName ?? "").Trim();
				}
				if (description.Length == 0 || description.StartsWith("Microsoft® Windows®", StringComparison.Ordinal))
				{
					return SensorActivityReader.GetFriendlyName(appId);
				}
				return description;
			}
			if (appId.Contains('_'))
			{
				return FindPackageDisplayName(appId) ?? SensorActivityReader.GetFriendlyName(appId);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Sensor app name for " + SensorActivityReader.GetFriendlyName(appId) + ": " + exception.Message);
		}
		return SensorActivityReader.GetFriendlyName(appId);
	}

	private static string? FindPackageDisplayName(string packageFamilyName)
	{
		string? displayName = new PackageManager().FindPackagesForUser("", packageFamilyName).FirstOrDefault()?.DisplayName?.Trim();
		if (!string.IsNullOrEmpty(displayName) && !displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
		{
			return displayName;
		}
		return null;
	}

	public static string GetProcessAppId(int processId, string fallbackName)
	{
		if (processId <= 0)
		{
			return fallbackName;
		}
		nint processHandle = Win32NativeApi.OpenProcess(4096u, false, (uint)processId);
		if (processHandle == 0)
		{
			return fallbackName;
		}
		try
		{
			char[] familyName = new char[FamilyNameCapacity];
			uint familyNameLength = (uint)familyName.Length;
			if (GetPackageFamilyName(processHandle, ref familyNameLength, familyName) == 0 && familyNameLength > 1)
			{
				return new string(familyName, 0, (int)(familyNameLength - 1));
			}
			char[] imagePath = new char[1024];
			uint imagePathLength = (uint)imagePath.Length;
			return (Win32NativeApi.QueryFullProcessImageName(processHandle, 0u, imagePath, ref imagePathLength) && imagePathLength != 0) ? new string(imagePath, 0, (int)imagePathLength) : fallbackName;
		}
		finally
		{
			Win32NativeApi.CloseHandle(processHandle);
		}
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetPackageFamilyName")]
	private static extern int GetPackageFamilyName(nint packageIdentity, ref uint length, [Out] char[] packageFamilyName);
}
