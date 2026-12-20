using System;
using System.ComponentModel;
using System.Diagnostics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;

namespace Glimbar.Platform.Interop;

internal static class ShellPanelLauncher
{
	private const string ActionCenterUri = "ms-actioncenter:";

	private const string ControlCenterUri = "ms-actioncenter:controlcenter/&showFooter=true";

	private const string TestWindows10QuickVariable = "GLIMBAR_TEST_WINDOWS10_QUICK";

	private const string TestPanelModeVariable = "GLIMBAR_TEST_SHELL_PANELS";

	internal static bool IsWindows11OrLater()
	{
		return Environment.GetEnvironmentVariable(TestWindows10QuickVariable) != "1"
			&& Environment.OSVersion.Version.Build >= QuickPartLayout.Windows11MinBuild;
	}

	internal static ushort GetNotificationCenterFallbackKey()
	{
		return IsWindows11OrLater() ? KeyboardInputSender.NKey : KeyboardInputSender.AKey;
	}

	public static void OpenNotificationCenter()
	{
		if (!TryLaunchUri(ActionCenterUri))
		{
			ushort fallbackKey = GetNotificationCenterFallbackKey();
			PlatformLog.Log($"Shell panels: {ActionCenterUri} fallback sends Win+{(fallbackKey == KeyboardInputSender.AKey ? "A" : "N")}");
			KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, fallbackKey);
		}
	}

	public static void OpenQuickSettings()
	{
		if (IsWindows11OrLater())
		{
			if (!KeyboardInputSender.TrySendMarkedChord(91, 65))
			{
				TryLaunchUri(ControlCenterUri);
			}
		}
		else if (!TryLaunchUri(ActionCenterUri))
		{
			KeyboardInputSender.TrySendMarkedChord(91, 65);
		}
	}

	public static void OpenPanelOrNotificationCenter(string panelUri)
	{
		if (!TryLaunchUri(panelUri))
		{
			OpenNotificationCenter();
		}
	}

	private static bool TryLaunchUri(string uri)
	{
		if (Environment.GetEnvironmentVariable(TestPanelModeVariable) == "record")
		{
			PlatformLog.Log($"Shell panels: test record mode would open {uri}");
			return true;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(uri)
			{
				UseShellExecute = true
			});
			return true;
		}
		catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
		{
			PlatformLog.Log($"Shell panels: {uri} was not taken ({exception.Message}); the shortcut is pressed instead");
			return false;
		}
	}

}
