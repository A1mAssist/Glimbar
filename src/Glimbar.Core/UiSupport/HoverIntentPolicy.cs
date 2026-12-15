namespace Glimbar.Core.UiSupport;

public static class HoverIntentPolicy
{
	public const long MinimumSustainMilliseconds = 4000L;

	public const int MinimumStreakCount = 2;

	public static int AdvanceStreak(int streak, long elapsedMs)
	{
		if (elapsedMs < 4000)
		{
			return 0;
		}
		return streak + 1;
	}

	public static bool HasSustainedIntent(int streak, bool isHovered)
	{
		if (!isHovered)
		{
			return streak >= 2;
		}
		return false;
	}
}
