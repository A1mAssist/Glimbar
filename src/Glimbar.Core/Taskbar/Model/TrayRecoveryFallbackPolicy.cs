using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public readonly record struct TrayRecoveryWindow(nint Handle, int ProcessId, string ClassName, string Title, bool HasArea);

public static class TrayRecoveryFallbackPolicy
{
	public static nint SelectOwnerWindow(IReadOnlyList<TrayRecoveryWindow> windows, nint rememberedWindow)
	{
		if (rememberedWindow != 0)
		{
			foreach (TrayRecoveryWindow window in windows)
			{
				if (window.Handle == rememberedWindow)
				{
					return rememberedWindow;
				}
			}
		}
		return SelectOwnerWindow(windows);
	}

	public static nint SelectOwnerWindow(IReadOnlyList<TrayRecoveryWindow> windows)
	{
		if (windows.Count == 1)
		{
			return windows[0].Handle;
		}
		// Chromium-based apps register their tray callback on the main browser
		// window, not on the hidden helper windows with the same class prefix.
		nint titledMainWindow = 0;
		nint untitledMainWindow = 0;
		foreach (TrayRecoveryWindow window in windows)
		{
			if (!window.HasArea || !window.ClassName.Equals("Chrome_WidgetWin_1", StringComparison.Ordinal))
			{
				continue;
			}
			if (window.Title.Length > 0)
			{
				if (titledMainWindow != 0)
				{
					return 0;
				}
				titledMainWindow = window.Handle;
			}
			else
			{
				if (untitledMainWindow != 0)
				{
					return 0;
				}
				untitledMainWindow = window.Handle;
			}
		}
		return titledMainWindow != 0 ? titledMainWindow : untitledMainWindow;
	}
}
