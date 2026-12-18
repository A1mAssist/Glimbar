using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Windows;

internal static class StartupProfiler
{
	private static readonly bool Enabled = Environment.GetEnvironmentVariable("GLIMBAR_STARTUP_TIMING") == "1";
	private static readonly DateTime ProcessStartedAt = Enabled ? Process.GetCurrentProcess().StartTime : DateTime.MinValue;
	private static readonly List<string> PendingCheckpoints = new();
	private static readonly HashSet<string> LoggedMilestones = new();

	public static void RecordCheckpoint(string description)
	{
		if (!Enabled)
		{
			return;
		}

		lock (PendingCheckpoints)
		{
			PendingCheckpoints.Add($"Startup: {description} at {(DateTime.Now - ProcessStartedAt).TotalMilliseconds:0} ms");
		}
	}

	public static bool RecordCheckpointAndContinue(string description)
	{
		RecordCheckpoint(description);
		return true;
	}

	public static void RecordMilestoneOnce(string description)
	{
		if (!Enabled)
		{
			return;
		}

		lock (LoggedMilestones)
		{
			if (!LoggedMilestones.Add(description))
			{
				return;
			}
		}

		PlatformLog.Log($"Startup: {description} at {(DateTime.Now - ProcessStartedAt).TotalMilliseconds:0} ms, " +
			$"{ProcessMemoryReader.GetPrivateWorkingSetBytes() / 1048576.0:0} MB in RAM");
	}

	public static void FlushCheckpoints()
	{
		if (!Enabled)
		{
			return;
		}

		lock (PendingCheckpoints)
		{
			foreach (string checkpoint in PendingCheckpoints)
			{
				PlatformLog.Log(checkpoint);
			}

			PendingCheckpoints.Clear();
		}
	}
}
