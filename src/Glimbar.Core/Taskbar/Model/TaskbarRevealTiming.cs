using System;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarRevealTiming
{
	public const long MinRequestIntervalMs = 1500L;

	public const long MinRevealIntervalMs = 10000L;

	public const long ProcessStartGraceMs = 12000L;

	public const long IdleRevealIntervalMs = 900000L;

	public const long UserIdleThresholdMs = 30000L;

	public static bool IsIdleRevealDue(long sinceRevealMs, long userIdleMs)
	{
		if (sinceRevealMs >= IdleRevealIntervalMs)
		{
			return userIdleMs >= UserIdleThresholdMs;
		}
		return false;
	}

	public static long GetRemainingStartupGraceMs(long processAgeMs)
	{
		if (processAgeMs < ProcessStartGraceMs)
		{
			return ProcessStartGraceMs - Math.Max(0L, processAgeMs);
		}
		return 0L;
	}

	public static bool ShouldRequestWorkAreaUpdate(
		bool reportsMatch, bool revealInProgress, bool force, bool workerActive, bool inCooldown,
		long sinceRequestMs, long sinceRevealMs)
	{
		if (reportsMatch && !revealInProgress)
		{
			return false;
		}
		if ((!force | workerActive | inCooldown) || sinceRequestMs < MinRequestIntervalMs)
		{
			return false;
		}
		if (reportsMatch)
		{
			return sinceRevealMs >= MinRevealIntervalMs;
		}
		return true;
	}
}
