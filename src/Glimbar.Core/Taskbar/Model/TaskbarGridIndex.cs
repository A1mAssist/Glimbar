using System;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarGridIndex
{
	public static int GetClampedSlotIndex(double x, double y, int columns, double cellWidth, double cellHeight, int slotCount)
	{
		if (slotCount <= 0 || columns <= 0 || cellWidth <= 0.0 || cellHeight <= 0.0)
		{
			return -1;
		}
		int rows = (slotCount + columns - 1) / columns;
		int column = Math.Clamp((int)Math.Floor(x / cellWidth), 0, columns - 1);
		int row = Math.Clamp((int)Math.Floor(y / cellHeight), 0, rows - 1);
		return Math.Min(row * columns + column, slotCount - 1);
	}
}
