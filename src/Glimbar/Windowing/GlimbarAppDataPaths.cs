using System;
using System.IO;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static class GlimbarAppDataPaths
{
	private static readonly string RoamingRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
	public static readonly string RoamingDirectory = Path.Combine(RoamingRoot, "Glimbar");
	private static readonly string LocalDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
	public static string SettingsFile => Path.Combine(RoamingDirectory, "settings.json");
	public static string LogFile => Path.Combine(RoamingDirectory, "glimbar.log");

	public static string GetEffectiveLogPath()
	{
		if (!WindowsPackageIdentity.IsPackaged || WindowsPackageIdentity.PackageFamilyName.Length == 0) return LogFile;
		var redirected = Path.Combine(LocalDirectory, "Packages", WindowsPackageIdentity.PackageFamilyName,
			"LocalCache", "Roaming", "Glimbar", "glimbar.log");
		return File.Exists(redirected) ? redirected : LogFile;
	}
}
