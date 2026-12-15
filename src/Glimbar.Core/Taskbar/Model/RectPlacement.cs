using System;
using Glimbar.Core.Common;

namespace Glimbar.Core.Taskbar.Model;

public static class RectPlacement
{
	public static bool IsCenterInside(ScreenRect window, ScreenRect bounds)
	{
		int centerX = window.Left + window.Width / 2;
		int centerY = window.Top + window.Height / 2;
		if (centerX >= bounds.Left && centerX < bounds.Right && centerY >= bounds.Top)
		{
			return centerY < bounds.Bottom;
		}
		return false;
	}

	public static ScreenRect RecenterIfOutside(ScreenRect window, ScreenRect bounds)
	{
		if (IsCenterInside(window, bounds))
		{
			return window;
		}
		int width = Math.Min(window.Width, bounds.Width);
		int height = Math.Min(window.Height, bounds.Height);
		int left = bounds.Left + (bounds.Width - width) / 2;
		int top = bounds.Top + (bounds.Height - height) / 2;
		return new ScreenRect(left, top, left + width, top + height);
	}
}
