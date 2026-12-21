using System;
using System.Collections.Generic;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Rules;

public static class IslandControlAvoidance
{
	public const int DefaultGapPixels = 8;

	public static int FindLeft(
		int baseLeft,
		int islandLeftInWindow,
		int islandTop,
		int islandWidth,
		int islandHeight,
		IReadOnlyList<PixelRect> controls,
		int minLeft,
		int maxLeft,
		int gap = DefaultGapPixels)
	{
		int clampedBase = Clamp(baseLeft, minLeft, maxLeft);
		if (islandWidth <= 0 || islandHeight <= 0 || controls.Count == 0)
			return clampedBase;

		gap = Math.Max(0, gap);
		if (!Collides(clampedBase))
			return clampedBase;

		int bestLeft = clampedBase;
		int bestDistance = int.MaxValue;
		int bestOverlap = int.MaxValue;
		for (int i = 0; i <= controls.Count; i++)
		{
			for (int side = 0; side < 2; side++)
			{
				int candidate = i == controls.Count
					? (side == 0 ? minLeft : maxLeft)
					: Clamp(side == 0
						? controls[i].Left - gap - islandWidth - islandLeftInWindow
						: controls[i].Right + gap - islandLeftInWindow, minLeft, maxLeft);
				int distance = Math.Abs(candidate - clampedBase);
				if (Collides(candidate))
				{
					int overlap = OverlapScore(candidate);
					if (overlap >= bestOverlap && (overlap != bestOverlap || distance >= bestDistance))
						continue;
					bestOverlap = overlap;
					bestDistance = distance;
					bestLeft = candidate;
					continue;
				}
				if (distance < bestDistance || (distance == bestDistance && candidate < bestLeft))
				{
					bestDistance = distance;
					bestOverlap = 0;
					bestLeft = candidate;
				}
				break;
			}
		}
		return bestLeft;

		bool Collides(int windowLeft)
		{
			int left = windowLeft + islandLeftInWindow;
			int right = left + islandWidth;
			int top = islandTop;
			int bottom = top + islandHeight;
			foreach (PixelRect control in controls)
			{
				if (right > control.Left - gap && left < control.Right + gap
					&& bottom > control.Top - gap && top < control.Bottom + gap)
					return true;
			}
			return false;
		}

		int OverlapScore(int windowLeft)
		{
			int left = windowLeft + islandLeftInWindow;
			int right = left + islandWidth;
			int top = islandTop;
			int bottom = top + islandHeight;
			int score = 0;
			foreach (PixelRect control in controls)
			{
				int width = Math.Min(right, control.Right + gap) - Math.Max(left, control.Left - gap);
				int height = Math.Min(bottom, control.Bottom + gap) - Math.Max(top, control.Top - gap);
				if (width > 0 && height > 0)
					score += width * height;
			}
			return score;
		}
	}

	private static int Clamp(int value, int min, int max) =>
		max < min ? min : Math.Clamp(value, min, max);
}
