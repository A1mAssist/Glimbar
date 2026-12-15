using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarNumberKeyNavigation
{
	private const uint _digitKeyMin = 48u;

	private const uint _digitKeyMax = 57u;

	private const int _digitSlotCount = 9;

	public static bool IsDigitKey(uint keyCode)
	{
		if (keyCode >= _digitKeyMin)
		{
			return keyCode <= _digitKeyMax;
		}
		return false;
	}

	public static bool ShouldEnableNumberKeys(bool numberKeysEnabled, bool hasPrimaryOverlay)
	{
		return numberKeysEnabled & hasPrimaryOverlay;
	}

	public static int? GetShortcutSlotIndex(uint keyCode, bool windowsDown, bool shift, bool control, bool alt)
	{
		if ((!windowsDown | shift | control | alt) || !IsDigitKey(keyCode))
		{
			return null;
		}
		return keyCode == _digitKeyMin ? _digitSlotCount : (int)(keyCode - _digitKeyMin - 1);
	}

	public static TaskbarApp? GetAppAtSlot(IReadOnlyList<TaskbarApp> apps, int slotIndex)
	{
		if (slotIndex < 0 || slotIndex >= apps.Count)
		{
			return null;
		}
		return apps[slotIndex];
	}

	public static TaskbarAppAction? GetSlotAction(IReadOnlyList<TaskbarApp> apps, int slotIndex)
	{
		TaskbarApp? app = GetAppAtSlot(apps, slotIndex);
		if (app is null)
		{
			return null;
		}
		return TrayAppResolver.ResolveClickAction(app);
	}

	public static TaskbarAppAction PreferActivationOverMinimize(TaskbarAppAction action)
	{
		if (action.Kind != TaskbarAppActionKind.Minimize)
		{
			return action;
		}
		return new TaskbarAppAction(TaskbarAppActionKind.Activate, action.Window);
	}
}
