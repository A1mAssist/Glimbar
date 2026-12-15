using System;

namespace Glimbar.Core.Common;

public static class VisibilityPolicy
{
	public const double HiddenGraceSeconds = 0.6;

	public const int OverlapTolerancePixels = 8;

	public const double ShownGraceSeconds = 0.3;

	public static bool ShouldShowOverShell(bool taskbarVisible, bool shellForeground, bool startMenuOpen)
	{
		if (!taskbarVisible & shellForeground)
		{
			return !startMenuOpen;
		}
		return false;
	}

	public static bool ShouldKeepShowing(bool visible, bool pointerOnBar, bool pointerAtEdge)
	{
		if (!pointerOnBar)
		{
			return visible & pointerAtEdge;
		}
		return true;
	}

	public static bool ShouldShowForWindow(bool overlapsVertically, bool overlapsHorizontally, bool inAltTab, bool hasOwner)
	{
		if (!(overlapsVertically | overlapsHorizontally))
		{
			return inAltTab & hasOwner;
		}
		return true;
	}

	public static bool RangesOverlapVertically(int topA, int bottomA, int topB, int bottomB)
	{
		if (topA <= topB + 8)
		{
			return bottomA >= bottomB - 8;
		}
		return false;
	}

	public static bool ShouldShowForForeground(bool isForeground, bool isAltTab, bool? isImmersive, bool isShell)
	{
		if (isForeground && !isShell)
		{
			return (isImmersive != false) | isAltTab;
		}
		return false;
	}

	public static bool RangesOverlapHorizontally(int leftA, int rightA, int leftB, int rightB)
	{
		if (Math.Abs(leftA - leftB) > 8)
		{
			return Math.Abs(rightA - rightB) <= 8;
		}
		return true;
	}

	public static bool ShouldDelayHide(bool barShown, double sinceShownSeconds, double sinceHiddenSeconds)
	{
		if (barShown && sinceShownSeconds < 0.3)
		{
			return sinceHiddenSeconds >= 0.6;
		}
		return false;
	}
}
