using System;

namespace Glimbar.Core.Common;

public static class WindowStatePredicate
{
	public static bool IsVisibleOrRelatedWindow(bool isVisible, int windowId, int shellWindowId, int desktopWindowId)
	{
		if (!isVisible)
		{
			if (windowId != 0)
			{
				if (windowId != shellWindowId)
				{
					return windowId == desktopWindowId;
				}
				return true;
			}
			return false;
		}
		return true;
	}

	public static bool ShouldTrackWindow(bool isVisible, int windowId, int shellWindowId, int desktopWindowId, bool isTopmost, bool allowTopmost = false)
	{
		if (!allowTopmost)
		{
			if (!IsVisibleOrRelatedWindow(isVisible, windowId, shellWindowId, desktopWindowId))
			{
				if (isTopmost)
				{
					return desktopWindowId != 0;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	public static bool IsDockedToEdge(TaskbarEdgeGeometry.Edge edge, (int Left, int Top, int Right, int Bottom) window, (int Left, int Top, int Right, int Bottom) screen, int thickness)
	{
		if (((edge == TaskbarEdgeGeometry.Edge.Bottom) ? (Math.Min(window.Right, screen.Right) - Math.Max(window.Left, screen.Left)) : (Math.Min(window.Bottom, screen.Bottom) - Math.Max(window.Top, screen.Top))) <= 0)
		{
			return false;
		}
		return edge switch
		{
			TaskbarEdgeGeometry.Edge.Left => Math.Min(window.Right, screen.Left + thickness) - Math.Max(window.Left, screen.Left),
			TaskbarEdgeGeometry.Edge.Right => Math.Min(window.Right, screen.Right) - Math.Max(window.Left, screen.Right - thickness),
			_ => Math.Min(window.Bottom, screen.Bottom) - Math.Max(window.Top, screen.Bottom - thickness),
		} * 2 > thickness;
	}
}
