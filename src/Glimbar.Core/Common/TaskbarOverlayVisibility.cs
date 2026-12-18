namespace Glimbar.Core.Common;

public static class TaskbarOverlayVisibility
{
	public static bool IsOnMonitor(
		(int Left, int Top, int Right, int Bottom) first,
		(int Left, int Top, int Right, int Bottom) second) =>
		first.Left == second.Left && first.Top == second.Top &&
		first.Right == second.Right && first.Bottom == second.Bottom;

	public static bool IsWindowObscuring(
		TaskbarEdgeGeometry.Edge edge,
		(int Left, int Top, int Right, int Bottom) barMonitor,
		(int Left, int Top, int Right, int Bottom) foregroundBounds,
		int expandedThickness,
		bool fullscreenOrGame,
		bool tracksFullscreenContent,
		bool currentOcclusionFullscreen)
	{
		if (!fullscreenOrGame || !tracksFullscreenContent)
			return false;
		return currentOcclusionFullscreen ||
			WindowStatePredicate.IsDockedToEdge(edge, foregroundBounds, barMonitor, expandedThickness);
	}

	public static bool IsBarVisible(
		bool hasLocalWindow,
		bool obscuredByLocalWindow,
		bool foregroundInFront,
		bool foregroundKept,
		bool isPrimaryBar,
		bool hasVisibleIslandContent)
	{
		if (hasLocalWindow)
			return obscuredByLocalWindow;
		return foregroundKept || (foregroundInFront && (!isPrimaryBar || hasVisibleIslandContent));
	}
}
