using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Clipboard;

public static class PixelRectMath
{
	public static PixelRect ToRelativeBounds(PixelRect target, PixelRect sourceBounds)
	{
		return new PixelRect(target.Left - sourceBounds.Left, target.Top - sourceBounds.Top, target.Width, target.Height);
	}

	public static PixelRect GetOverlappingOrNearestBounds(PixelRect target, IReadOnlyList<PixelRect> candidates)
	{
		PixelRect? overlapBounds = null;
		foreach (PixelRect candidate in candidates)
		{
			if (!(GetCoverageRatio(target, candidate) <= 0.0))
			{
				overlapBounds = overlapBounds is PixelRect bounds ? Union(bounds, candidate) : candidate;
			}
		}
		if (overlapBounds is PixelRect combined)
		{
			return combined;
		}
		if (candidates.Count != 0)
		{
			return candidates.MinBy(candidate => GapSquared(target, candidate));
		}
		return target;
	}

	private static PixelRect Union(PixelRect first, PixelRect second)
	{
		int left = Math.Min(first.Left, second.Left);
		int top = Math.Min(first.Top, second.Top);
		return new PixelRect(left, top, Math.Max(first.Right, second.Right) - left, Math.Max(first.Bottom, second.Bottom) - top);
	}

	private static double GapSquared(PixelRect first, PixelRect second)
	{
		double horizontalGap = Math.Max(0, Math.Max(second.Left - first.Right, first.Left - second.Right));
		double verticalGap = Math.Max(0, Math.Max(second.Top - first.Bottom, first.Top - second.Bottom));
		return horizontalGap * horizontalGap + verticalGap * verticalGap;
	}

	public static double GetCoverageRatio(PixelRect target, PixelRect coveringBounds)
	{
		if (target.Width <= 0 || target.Height <= 0)
		{
			return 0.0;
		}
		int overlapWidth = Math.Max(0, Math.Min(target.Right, coveringBounds.Right) - Math.Max(target.Left, coveringBounds.Left));
		int overlapHeight = Math.Max(0, Math.Min(target.Bottom, coveringBounds.Bottom) - Math.Max(target.Top, coveringBounds.Top));
		return (double)overlapWidth * (double)overlapHeight / ((double)target.Width * (double)target.Height);
	}
}
