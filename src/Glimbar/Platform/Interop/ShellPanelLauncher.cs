using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Platform.Graphics;

namespace Glimbar.Platform.Interop;

internal static class ShellPanelLauncher
{
	private const string ActionCenterUri = "ms-actioncenter:";

	private const string ControlCenterUri = "ms-actioncenter:controlcenter/&showFooter=true";

	private static bool IsWindows11OrLater()
	{
		return Environment.OSVersion.Version.Build >= 22000;
	}

	public static void OpenNotificationCenter()
	{
		if (!TryLaunchUri(ActionCenterUri))
		{
			KeyboardInputSender.TrySendMarkedChord(91, 78);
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
