namespace Glimbar.Core.Common;

public static class ScreenOverlap
{
	public static bool FitsHorizontally(int x, int width, int left, int right, bool rightToLeft)
	{
		if (!rightToLeft)
		{
			return x + width <= right;
		}
		return x - width < left;
	}
}
