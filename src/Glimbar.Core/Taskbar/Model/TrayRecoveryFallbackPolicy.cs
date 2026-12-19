using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public readonly record struct TrayRecoveryWindow(nint Handle, int ProcessId, string ClassName, bool HasArea);

public static class TrayRecoveryFallbackPolicy
{
	public static nint SelectOwnerWindow(IReadOnlyList<TrayRecoveryWindow> windows)
	{
		if (windows.Count == 1)
		{
			return windows[0].Handle;
		}
		HashSet<int> chromiumMainProcesses = new();
		foreach (TrayRecoveryWindow window in windows)
		{
			if (window.ClassName.Equals("Chrome_WidgetWin_1", StringComparison.Ordinal))
			{
				chromiumMainProcesses.Add(window.ProcessId);
			}
		}
		foreach (TrayRecoveryWindow window in windows)
		{
			if (!window.HasArea
				&& window.ClassName.Equals("Chrome_WidgetWin_0", StringComparison.Ordinal)
				&& chromiumMainProcesses.Contains(window.ProcessId))
			{
				return window.Handle;
			}
		}
		return 0;
	}
}
