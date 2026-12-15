namespace Glimbar.Core.Common;

public static class BarRevealPolicy
{
	public static bool ShouldRevealBar(double elapsedSeconds, double timeoutSeconds, bool pointerActive, bool targetPresent, bool suppressed, bool forceHidden)
	{
		if ((elapsedSeconds > timeoutSeconds) | forceHidden)
		{
			return false;
		}
		if (!pointerActive)
		{
			if (targetPresent)
			{
				return !suppressed;
			}
			return false;
		}
		return true;
	}
}
