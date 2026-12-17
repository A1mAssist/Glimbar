using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Glimbar.App;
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
			AppLogger.Log($"Shell panels: {ActionCenterUri} fallback sends Win+{(fallbackKey == KeyboardInputSender.AKey ? "A" : "N")}");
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

	public static void ToggleDesktop()
	{
		if (!TryToggleDesktop())
		{
			KeyboardInputSender.TrySendMarkedChord(91, 68);
		}
	}

	private static bool TryLaunchUri(string uri)
	{
		if (Environment.GetEnvironmentVariable(TestPanelModeVariable) == "record")
		{
			AppLogger.Log($"Shell panels: test record mode would open {uri}");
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
			AppLogger.Log($"Shell panels: {uri} was not taken ({exception.Message}); the shortcut is pressed instead");
			return false;
		}
	}

	private static bool TryToggleDesktop()
	{
		object? shell = null;
		try
		{
			Type? typeFromProgID = Type.GetTypeFromProgID("Shell.Application");
			if (typeFromProgID is null)
			{
				return false;
			}
			shell = Activator.CreateInstance(typeFromProgID);
			if (shell == null)
			{
				return false;
			}
			typeFromProgID.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, shell, null);
			return true;
		}
		catch (Exception exception) when (exception is COMException || exception is TargetInvocationException || exception is MissingMethodException || exception is InvalidCastException)
		{
			AppLogger.Log("Shell panels: the shell's ToggleDesktop was not taken (" + exception.Message + "); Win+D is pressed instead");
			return false;
		}
		finally
		{
			if (shell != null && Marshal.IsComObject(shell))
			{
				Marshal.ReleaseComObject(shell);
			}
		}
	}
}
