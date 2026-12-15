namespace Glimbar.Core.Security;

public static class OcclusionRule
{
	public static bool IsVisible(bool hasOwner, bool isCloaked, bool isMinimized)
	{
		return !hasOwner | isCloaked | isMinimized;
	}

	public static int ResolveZOrder(bool hasOwner, bool isCloaked, int currentIndex, int fallbackIndex)
	{
		if (!(!hasOwner | isCloaked))
		{
			if (currentIndex == 0)
			{
				return fallbackIndex;
			}
			return currentIndex;
		}
		return 0;
	}
}
