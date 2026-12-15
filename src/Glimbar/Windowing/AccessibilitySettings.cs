using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static class AccessibilitySettings
{
	private struct HighContrastInfo
	{
		public uint Size;

		public uint Flags;

		public nint DefaultScheme;
	}

	private const uint GetHighContrast = 66u;

	private const uint GetClientAreaAnimation = 4162u;

	private const uint HighContrastOn = 1u;

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	private static extern bool QueryHighContrastInfo(uint action, uint param, ref HighContrastInfo info, uint winIni);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
	private static extern bool QueryClientAreaAnimation(uint action, uint param, out bool enabled, uint winIni);

	public static int GetTextScalePercent()
	{
		try
		{
			using RegistryKey? accessibility = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Accessibility");
			return (accessibility?.GetValue("TextScaleFactor") is int percent && percent >= 100 && percent <= 225) ? percent : 100;
		}
		catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
		{
			AppLogger.Log("Accessibility: Windows text size unreadable: " + exception.Message);
			return 100;
		}
	}

	public static bool IsHighContrastEnabled()
	{
		HighContrastInfo info = new HighContrastInfo
		{
			Size = (uint)Marshal.SizeOf<HighContrastInfo>()
		};
		return QueryHighContrastInfo(GetHighContrast, info.Size, ref info, 0) && (info.Flags & HighContrastOn) != 0;
	}

	public static bool AreAnimationsDisabled() =>
		QueryClientAreaAnimation(GetClientAreaAnimation, 0, out var enabled, 0) && !enabled;
}
