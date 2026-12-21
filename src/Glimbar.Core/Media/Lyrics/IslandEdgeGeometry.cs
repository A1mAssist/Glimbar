using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Motion;

namespace Glimbar.Core.Media.Lyrics;

public static class IslandEdgeGeometry
{
	public const int DefaultVerticalPercent = 50;
	private const int EdgeTolerancePixels = 2;

	public static IslandEdge AdjustEdge(IslandEdge edge, PixelRect rect, IReadOnlyList<PixelRect> neighbors)
	{
		if (edge is IslandEdge.Top or IslandEdge.Bottom)
			return edge;

		foreach (PixelRect neighbor in neighbors)
		{
			if (neighbor == rect || neighbor.Top >= rect.Bottom || neighbor.Bottom <= rect.Top)
				continue;

			if (edge == IslandEdge.Left && Math.Abs(neighbor.Right - rect.Left) <= EdgeTolerancePixels)
				return IslandEdge.Top;
			if (edge == IslandEdge.Right && Math.Abs(neighbor.Left - rect.Right) <= EdgeTolerancePixels)
				return IslandEdge.Top;
		}
		return edge;
	}

	public static (int X, int Y, int CentreY) GetAnchor(
		IslandEdge edge, PixelRect rect, int width, int height, int inset, int verticalPercent)
	{
		int centreY = rect.Top + (int)Math.Round(rect.Height * Math.Clamp(verticalPercent, 0, 100) / 100.0);
		int y = Math.Clamp(centreY - height / 2, rect.Top, Math.Max(rect.Top, rect.Bottom - height));
		int x = edge == IslandEdge.Left ? rect.Left - inset : rect.Right - width + inset;
		return (x, y, centreY - y);
	}

	public static (int X, int Y, int CentreX) GetHorizontalAnchor(
		IslandEdge edge, PixelRect rect, int width, int height, int inset, int horizontalPercent)
	{
		int centreX = rect.Left + (int)Math.Round(rect.Width * Math.Clamp(horizontalPercent, 0, 100) / 100.0);
		int minX = rect.Left + inset;
		int maxX = Math.Max(minX, rect.Right - inset - width);
		int x = Math.Clamp(centreX - width / 2, minX, maxX);
		int y = edge == IslandEdge.Bottom ? rect.Bottom - inset - height : rect.Top + inset;
		return (x, y, centreX - x);
	}

	public static float ClampPosition(float position, float size, float extent, float margin) =>
		Math.Clamp(position - size / 2f, margin, Math.Max(margin, extent - margin - size));
}
