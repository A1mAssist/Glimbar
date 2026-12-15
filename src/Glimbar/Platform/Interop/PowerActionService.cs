using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class PowerActionService
{
	private const uint LogOff = 0u;

	private const uint PlannedShutdown = 2147483648u;

	public static void LockSession()
	{
		InvokePowerAction("lock", () => LockWorkStation());
	}

	public static void SignOut()
	{
		InvokePowerAction("sign out", () => ExitWindowsEx(LogOff, PlannedShutdown));
	}

	public static void Sleep()
	{
		InvokePowerAction("sleep", () => SetSuspendState(false, false, false));
	}

	public static void Restart()
	{
		RunShutdown("/r /t 0");
	}

	public static void ShutDown()
	{
		if (!RunShutdown("/s /hybrid /t 0"))
		{
			RunShutdown("/s /t 0");
		}
	}

	private static void InvokePowerAction(string actionName, Func<bool> action)
	{
		AppLogger.Log("Start: " + actionName);
		if (!action())
		{
			AppLogger.Log($"Start: {actionName} was refused ({Marshal.GetLastWin32Error()})");
		}
	}

	private static bool RunShutdown(string arguments)
	{
		AppLogger.Log("Start: shutdown " + arguments);
		try
		{
			using Process? process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true
			});
			if (process == null)
			{
				return false;
			}
			if (!process.WaitForExit(5000))
			{
				return true;
			}
			if (process.ExitCode == 0)
			{
				return true;
			}
			AppLogger.Log($"Start: shutdown {arguments} answered {process.ExitCode}");
			return false;
		}
		catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
		{
			AppLogger.Log("Start: shutdown did not start: " + exception.Message);
			return false;
		}
	}

	[DllImport("user32.dll", EntryPoint = "LockWorkStation", SetLastError = true)]
	private static extern bool LockWorkStation();

	[DllImport("user32.dll", EntryPoint = "ExitWindowsEx", SetLastError = true)]
	private static extern bool ExitWindowsEx(uint flags, uint reason);

	[DllImport("powrprof.dll", EntryPoint = "SetSuspendState", SetLastError = true)]
	private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
}
