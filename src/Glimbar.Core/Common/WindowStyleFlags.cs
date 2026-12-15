using System;

namespace Glimbar.Core.Common;

public static class WindowStyleFlags
{
	public const int BoundsTolerancePixels = 2;

	private const long _altTabExclusionMask = 12845056L;

	private const long _frameStyleMask = 196608L;

	private const long _excludedStyleMask = 131072L;

	private const long _layeredStyleMask = 524288L;

	public static bool IsAltTabWindow(bool visible, long extendedStyle)
	{
		if (visible)
		{
			if ((extendedStyle & 0xC40000) == 0L)
			{
				if ((extendedStyle & 0x30000) != 0L)
				{
					return (extendedStyle & 0x80000) == 0;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	public static bool CanMinimizeWindow(long extendedStyle)
	{
		return (extendedStyle & 0x20000) == 0;
	}

	public static bool IsWindowWithinBounds(int windowLeft, int windowTop, int windowRight, int windowBottom, int boundsLeft, int boundsTop, int boundsRight, int boundsBottom)
	{
		if (windowLeft <= boundsLeft + 2 && windowTop <= boundsTop + 2 && windowRight >= boundsRight - 2)
		{
			return windowBottom >= boundsBottom - 2;
		}
		return false;
	}

	public static bool AreRectsNearlyEqual(int leftA, int topA, int rightA, int bottomA, int leftB, int topB, int rightB, int bottomB)
	{
		if (Math.Abs(leftA - leftB) <= 2 && Math.Abs(topA - topB) <= 2 && Math.Abs(rightA - rightB) <= 2)
		{
			return Math.Abs(bottomA - bottomB) <= 2;
		}
		return false;
	}
}
