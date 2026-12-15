using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetPlacement
{
	public const double WidgetWidth = 260.0;
	public const double WidgetHeight = 160.0;
	public const double Margin = 24.0;

	public static (double X, double Y) FindFreePosition(IReadOnlyList<(double X, double Y)> taken, double left, double top, double width, double height)
	{
		for (double x = left + width - Margin - WidgetWidth; x >= left + Margin; x -= WidgetWidth + Margin)
		{
			for (double y = top + Margin; y + WidgetHeight <= top + height; y += WidgetHeight + Margin)
			{
				if (taken.All(point => Math.Abs(point.X - x) >= WidgetWidth || Math.Abs(point.Y - y) >= WidgetHeight))
				{
					return (x, y);
				}
			}
		}
		return (left + Margin, top + Margin);
	}
}
