namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarCompactRule
{
	public const double MaxHeightRatio = 0.25;

	public const double MinWidthRatio = 1.0 / 3.0;

	public static bool HasTaskbarProportions(int width, int height, int monitorWidth, int monitorHeight)
	{
		if ((double)height <= (double)monitorHeight * MaxHeightRatio)
		{
			return (double)width >= (double)monitorWidth * MinWidthRatio;
		}
		return false;
	}
}
