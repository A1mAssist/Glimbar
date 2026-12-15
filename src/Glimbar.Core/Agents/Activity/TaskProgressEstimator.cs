using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Core.Agents.Activity;

public static class TaskProgressEstimator
{
	public static float? Estimate(IReadOnlyList<TaskWindow>? windows)
	{
		if (windows == null)
		{
			return null;
		}
		List<TaskWindow> list = new List<TaskWindow>();
		list.AddRange(windows.Where((TaskWindow taskWindow) => MediaSourceDetector.IsBrowserProcess(taskWindow.AppKey)));
		TaskProgress taskProgress = TaskProgress.AggregateWindowProgress(list.AsReadOnly());
		TaskProgressKind taskProgressKind = taskProgress.Kind;
		if ((uint)(taskProgressKind - 2) > 1u)
		{
			return null;
		}
		return taskProgress.Fraction;
	}
}
