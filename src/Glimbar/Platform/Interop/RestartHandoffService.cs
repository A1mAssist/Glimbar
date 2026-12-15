using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class RestartHandoffService
{
	private const string RestartSwitch = "--restart-after";

	private const int PreviousInstanceTimeoutMilliseconds = 20_000;

	public static int RestartCount { get; private set; }

	public static bool TryStartReplacementInstance()
	{
		string? processPath = Environment.ProcessPath;
		if (processPath == null)
		{
			return false;
		}
		try
		{
			string nextRestartCount = (RestartCount + 1).ToString(CultureInfo.InvariantCulture);
			using Process? process = Process.Start(new ProcessStartInfo(processPath, $"{RestartSwitch} {Environment.ProcessId} {nextRestartCount}")
			{
				UseShellExecute = false
			});
			return process != null;
		}
		catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
		{
			AppLogger.Log("Glimbar could not start itself again: " + exception.Message);
			return false;
		}
	}

	public static string[] ConsumeHandoff(string[] arguments)
	{
		if (arguments.Length < 3 || arguments[0] != RestartSwitch)
		{
			return arguments;
		}

		// A complete handoff always consumes all three arguments, even if its numbers are invalid.
		if (!int.TryParse(arguments[1], NumberStyles.None, CultureInfo.InvariantCulture, out int previousProcessId) ||
			!int.TryParse(arguments[2], NumberStyles.None, CultureInfo.InvariantCulture, out int restartCount))
		{
			return arguments[3..];
		}

		RestartCount = restartCount;
		try
		{
			using Process previousInstance = Process.GetProcessById(previousProcessId);
			if (!previousInstance.WaitForExit(PreviousInstanceTimeoutMilliseconds))
			{
				AppLogger.Log($"Started again, but the Glimbar before this one has not ended in {PreviousInstanceTimeoutMilliseconds / 1000} s.");
			}
		}
		catch (ArgumentException)
		{
			return arguments[3..];
		}
		catch (Exception error) when (error is InvalidOperationException or Win32Exception)
		{
			AppLogger.Log("Restart: could not wait for the previous instance, continuing to the mutex check: " + error.Message);
		}

		return arguments[3..];
	}
}
