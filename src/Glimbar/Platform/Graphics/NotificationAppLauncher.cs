using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Integrations;

namespace Glimbar.Platform.Graphics;

internal static class NotificationAppLauncher
{
	public enum AppActivateOption
	{
		None
	}

	[ComImport]
	[Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
	private class ApplicationActivationManager
	{
	}

	[ComImport]
	[Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IApplicationActivationManager
	{
		[PreserveSig]
		int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [MarshalAs(UnmanagedType.LPWStr)] string? arguments, AppActivateOption options, out uint processId);

		[PreserveSig]
		int ActivateForFile([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, nint itemArray, [MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);

		[PreserveSig]
		int ActivateForProtocol([MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, nint itemArray, out uint processId);
	}

	private const int AllowAnyForegroundProcess = -1;

	private const int ShowWindowRestore = 9;

	public static void OpenNotificationSender(NoticeLaunchTarget target, string senderName)
	{
		if (!target.CanOpen)
		{
			return;
		}
		AllowSetForegroundWindow(-1);
		AppLogger.Log("Opening " + senderName + " from its notification");
		if ((target.Kind == NoticeLaunchKind.Packaged && TryActivatePackagedApp(target.AppUserModelId)) || (target.Kind == NoticeLaunchKind.Program && TryBringProgramToForeground(target.Target)))
		{
			return;
		}
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo
			{
				FileName = target.ShellPath,
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Open sender failed for " + senderName + ": " + exception.Message);
		}
	}

	private static bool TryBringProgramToForeground(string programPath)
	{
		Process[] processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(programPath));
		try
		{
			foreach (Process process in processes)
			{
				nint mainWindowHandle = process.MainWindowHandle;
				if (mainWindowHandle != 0)
				{
					if (IsIconic(mainWindowHandle))
					{
						ShowWindow(mainWindowHandle, 9);
					}
					return SetForegroundWindow(mainWindowHandle);
				}
			}
			return false;
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
		{
			AppLogger.Log($"Bringing {Path.GetFileName(programPath)} forward failed: {exception.Message}; starting it.");
			return false;
		}
		finally
		{
			foreach (Process process in processes)
			{
				process.Dispose();
			}
		}
	}

	private static bool TryActivatePackagedApp(string appUserModelId)
	{
		try
		{
			IApplicationActivationManager activationManager = (IApplicationActivationManager)new ApplicationActivationManager();
			try
			{
				int hresult = activationManager.ActivateApplication(appUserModelId, null, AppActivateOption.None, out _);
				if (hresult >= 0)
				{
					return true;
				}
				AppLogger.Log($"Activating {appUserModelId} failed (0x{hresult:X8}); trying the Apps folder.");
				return false;
			}
			finally
			{
				Marshal.ReleaseComObject(activationManager);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Activating {appUserModelId} failed: {exception.Message}; trying the Apps folder.");
			return false;
		}
	}

	[DllImport("user32.dll", EntryPoint = "AllowSetForegroundWindow")]
	private static extern bool AllowSetForegroundWindow(int processId);

	[DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
	private static extern bool SetForegroundWindow(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "IsIconic")]
	private static extern bool IsIconic(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ShowWindow")]
	private static extern bool ShowWindow(nint hwnd, int command);
}
