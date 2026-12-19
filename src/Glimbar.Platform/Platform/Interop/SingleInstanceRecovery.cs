using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;

namespace Glimbar.Platform.Interop;

internal static class SingleInstanceRecovery
{
	private const double StartupGraceSeconds = 15.0;
	private static readonly string[] HelperSwitches =
	[
		"--console-input", "--nightlight-helper", "--write-dump", "--taskbar-guard", "--wallpaper-check",
		"--start-menu-check", "--tile", "--untile", "--shelf", "--notify"
	];

	internal static bool TryTakeOver(Mutex instanceMutex, ExistingInstanceAnswer answer)
	{
		List<Process> candidates = FindOtherMainProcesses();
		try
		{
			bool respondingWindow = false;
			bool young = false;
			DateTime now = DateTime.UtcNow;
			foreach (Process process in candidates)
			{
				try
				{
					process.Refresh();
					respondingWindow |= string.Equals(process.MainWindowTitle, "Glimbar", StringComparison.Ordinal) && process.Responding;
					young |= now - process.StartTime.ToUniversalTime() < TimeSpan.FromSeconds(StartupGraceSeconds);
				}
				catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
				{
				}
			}

			ExistingInstanceAction action = SingleInstanceRecoveryPolicy.Decide(answer, respondingWindow, young);
			if (action == ExistingInstanceAction.UseExisting)
			{
				PlatformLog.Log("Another desktop instance is already running; leaving it alone.");
				return false;
			}
			if (action == ExistingInstanceAction.LeaveStarting)
			{
				PlatformLog.Log("Another desktop instance is still starting; leaving it alone.");
				return false;
			}

			if (candidates.Count > 0)
			{
				List<int> ended = [];
				foreach (Process process in candidates)
				{
					try
					{
						process.Kill();
						ended.Add(process.Id);
					}
					catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
					{
						PlatformLog.Log($"Another desktop instance (PID {process.Id}) could not be ended: {exception.Message}");
					}
				}
				PlatformLog.Log("Another desktop instance was not responding; ended stale PID(s) " + string.Join(", ", ended));
			}

			try
			{
				if (instanceMutex.WaitOne(TimeSpan.FromSeconds(4)))
				{
					PlatformLog.Log("Recovered the single-instance lock from the stale instance.");
					return true;
				}
			}
			catch (AbandonedMutexException)
			{
				PlatformLog.Log("Recovered the single-instance lock from the ended instance.");
				return true;
			}
			PlatformLog.Log("Another desktop instance still holds the single-instance lock after recovery.");
			return false;
		}
		finally
		{
			foreach (Process process in candidates)
				process.Dispose();
		}
	}

	private static List<Process> FindOtherMainProcesses()
	{
		List<Process> result = [];
		string processName = Process.GetCurrentProcess().ProcessName;
		HashSet<int> helpers = FindHelperProcessIds(processName + ".exe");
		foreach (Process process in Process.GetProcessesByName(processName))
		{
			if (process.Id == Environment.ProcessId || helpers.Contains(process.Id))
			{
				process.Dispose();
				continue;
			}
			result.Add(process);
		}
		return result;
	}

	private static HashSet<int> FindHelperProcessIds(string fileName)
	{
		HashSet<int> ids = [];
		try
		{
			using ManagementObjectSearcher searcher = new($"SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = '{fileName}'");
			using ManagementObjectCollection results = searcher.Get();
			foreach (ManagementObject item in results)
			{
				using (item)
				{
					int id = Convert.ToInt32(item["ProcessId"], CultureInfo.InvariantCulture);
					string commandLine = item["CommandLine"] as string ?? "";
					if (IsHelperCommandLine(commandLine))
						ids.Add(id);
				}
			}
		}
		catch (Exception exception) when (exception is ManagementException or COMException or UnauthorizedAccessException or IOException)
		{
			PlatformLog.Log("Single-instance recovery could not inspect helper processes: " + exception.Message);
		}
		return ids;
	}

	private static bool IsHelperCommandLine(string commandLine)
	{
		foreach (string item in HelperSwitches)
		{
			if (commandLine.Contains(item, StringComparison.OrdinalIgnoreCase))
				return true;
		}
		return false;
	}
}
