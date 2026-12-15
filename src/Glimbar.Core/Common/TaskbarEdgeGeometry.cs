using System;

namespace Glimbar.Core.Common;

public static class TaskbarEdgeGeometry
{
	public enum Edge
	{
		Bottom,
		Left,
		Right
	}

	public static int GetDistanceToEdge(Edge edge, (int Left, int Top, int Right, int Bottom) screen, (int Left, int Top, int Right, int Bottom) given)
	{
		return Math.Max(0, edge switch
		{
			Edge.Left => given.Left - screen.Left,
			Edge.Right => screen.Right - given.Right,
			_ => screen.Bottom - given.Bottom,
		});
	}

	public static (int Left, int Top, int Right, int Bottom) GetStripRect(Edge edge, (int Left, int Top, int Right, int Bottom) screen, (int Left, int Top, int Right, int Bottom) given)
	{
		if (GetDistanceToEdge(edge, screen, given) == 0)
		{
			return default;
		}
		return edge switch
		{
			Edge.Left => (Left: screen.Left, Top: screen.Top, Right: given.Left, Bottom: screen.Bottom),
			Edge.Right => (Left: given.Right, Top: screen.Top, Right: screen.Right, Bottom: screen.Bottom),
			_ => (Left: screen.Left, Top: given.Bottom, Right: screen.Right, Bottom: screen.Bottom),
		};
	}

	public static bool OverlapsWorkArea(Edge edge, (int Left, int Top, int Right, int Bottom) work, (int Left, int Top, int Right, int Bottom) strip)
	{
		return edge switch
		{
			Edge.Left => work.Left < strip.Right - 1,
			Edge.Right => work.Right > strip.Left + 1,
			_ => work.Bottom > strip.Top + 1,
		};
	}

	public static (int Left, int Top, int Right, int Bottom) ClipWorkArea(Edge edge, (int Left, int Top, int Right, int Bottom) work, (int Left, int Top, int Right, int Bottom) strip)
	{
		switch (edge)
		{
			case Edge.Left:
				work.Left = Math.Max(work.Left, strip.Right);
				break;
			case Edge.Right:
				work.Right = Math.Min(work.Right, strip.Left);
				break;
			default:
				work.Bottom = Math.Min(work.Bottom, strip.Top);
				break;
		}
		return work;
	}
}
