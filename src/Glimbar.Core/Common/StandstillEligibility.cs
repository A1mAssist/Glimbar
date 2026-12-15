namespace Glimbar.Core.Common;

public static class StandstillEligibility
{
	public static bool IsEligible(bool hasForegroundWindow, bool isFullscreen, bool hasOtherWindow, bool otherWindowVisible, bool isPaused)
	{
		if (!(hasForegroundWindow | isFullscreen))
		{
			if (hasOtherWindow)
			{
				if (!otherWindowVisible)
				{
					return !isPaused;
				}
				return true;
			}
			return false;
		}
		return true;
	}
}
