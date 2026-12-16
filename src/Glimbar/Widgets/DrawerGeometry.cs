using System;
using Glimbar.Windowing;

namespace Glimbar.Widgets;

internal static class DrawerGeometry
{
	internal static NativeRect CreateRect(double x, double y, double width, double height)
	{
		int left = (int)Math.Round(x);
		int top = (int)Math.Round(y);
		return new NativeRect
		{
			Left = left,
			Top = top,
			Right = left + (int)Math.Round(width),
			Bottom = top + (int)Math.Round(height)
		};
	}
}
