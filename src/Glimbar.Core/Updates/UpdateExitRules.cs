using System;

namespace Glimbar.Core.Updates;

public static class UpdateExitRules
{
	public static bool ShouldApplyOnExit(bool demoMode, bool autoUpdate, bool managedCopy, bool hasPendingApply,
		string? shutdownReason, bool sessionEnding)
	{
		if (demoMode || !autoUpdate || !managedCopy || hasPendingApply || sessionEnding) return false;
		if (string.IsNullOrEmpty(shutdownReason)) return false;
		return !shutdownReason.Contains("restart", StringComparison.OrdinalIgnoreCase) &&
			!shutdownReason.Contains("rescue", StringComparison.OrdinalIgnoreCase) &&
			!shutdownReason.Contains("installing an update", StringComparison.OrdinalIgnoreCase);
	}
}
