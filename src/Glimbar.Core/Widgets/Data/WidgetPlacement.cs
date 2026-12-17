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
		var occupied = taken.Select(point => new WidgetRect(point.X, point.Y, WidgetWidth, WidgetHeight)).ToArray();
		return WidgetLayoutEngine.FindFreeSpot(new WidgetRect(left, top, width, height), occupied, WidgetWidth, WidgetHeight,
			Margin, Margin);
	}
}
