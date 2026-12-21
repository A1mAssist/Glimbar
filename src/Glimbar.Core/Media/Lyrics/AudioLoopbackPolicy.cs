using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public static class AudioLoopbackPolicy
{
	public const int ProcessLoopbackMinimumBuild = 20348;

	public static bool SupportsProcessLoopback(int windowsBuild) => windowsBuild >= ProcessLoopbackMinimumBuild;

	public static int SelectTargetProcess(IReadOnlyList<int>? processIds)
	{
		if (processIds == null)
			return 0;
		foreach (int processId in processIds)
		{
			if (processId > 0)
				return processId;
		}
		return 0;
	}

	public static bool ShouldAttemptProcess(bool requested, bool supported, bool lastFailed, long nowTicks, long retryAtTicks) =>
		requested && supported && (!lastFailed || nowTicks >= retryAtTicks);
}
