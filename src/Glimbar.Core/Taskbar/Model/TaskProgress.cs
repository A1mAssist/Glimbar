using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public record struct TaskProgress(TaskProgressKind Kind, float Fraction)
{
	public static readonly TaskProgress None;

	public const int MaxProgressValue = 65534;

	private const int BusyFlag = 1;
	private const int RunningFlag = 2;
	private const int FailedFlag = 4;
	private const int PausedFlag = 8;

	public static TaskProgress FromShellProgress(int flags, int value)
	{
		float fraction = MathF.Round(Math.Clamp(value, 0, MaxProgressValue) * 100f / MaxProgressValue) / 100f;
		if ((flags & FailedFlag) != 0) return new(TaskProgressKind.Failed, fraction);
		if ((flags & PausedFlag) != 0) return new(TaskProgressKind.Paused, fraction);
		if ((flags & RunningFlag) != 0) return new(TaskProgressKind.Running, fraction);
		if ((flags & BusyFlag) != 0) return new(TaskProgressKind.Busy, 0);
		return value > 0 ? new(TaskProgressKind.Running, fraction) : None;
	}

	public static TaskProgress AggregateWindowProgress(IReadOnlyList<TaskWindow> windows)
	{
		TaskProgress result = None;
		for (int i = 0; i < windows.Count; i++)
		{
			var progress = windows[i].Progress;
			if (progress.Kind > result.Kind || (progress.Kind == result.Kind && progress.Fraction < result.Fraction))
				result = progress;
		}
		return result;
	}
}
