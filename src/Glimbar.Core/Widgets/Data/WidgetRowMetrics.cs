using System;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetRowMetrics
{
	public const int MinVisibleRows = 2;
	public const int MaxVisibleRows = 10;
	public const float DefaultRowHeight = 38f;
	public const float RowGap = 18f;
	public const float BottomPadding = 16f;

	public static int ClampRowCount(int count) => Math.Clamp(count, MinVisibleRows, MaxVisibleRows);

	public static float GetListHeight(float rowHeight, int count)
	{
		int visibleRows = ClampRowCount(count);
		return Math.Max(rowHeight, DefaultRowHeight + (visibleRows - 1) * RowGap + BottomPadding);
	}

	public static int ClampOffset(int offset, int total, int visible) => Math.Clamp(offset, 0, Math.Max(0, total - visible));

	public static int ScrollIntoView(int index, int current, int total, int visible) => ClampOffset(index - current, total, visible);

	public static int OffsetForProgress(double progress, int total, int visible)
	{
		if (total <= visible)
		{
			return 0;
		}
		double center = Math.Clamp(progress, 0.0, 1.0) * total;
		return ClampOffset((int)Math.Round(center - visible / 2.0), total, visible);
	}

	public static (float Top, float Height) ComputeRowLayout(float rowHeight, int index, int total, int visible, float minHeight = 14f)
	{
		if (total <= visible || rowHeight <= 0f)
		{
			return (0f, rowHeight);
		}
		float thumbHeight = Math.Min(rowHeight, Math.Max(minHeight, rowHeight * visible / total));
		float top = (rowHeight - thumbHeight) * ClampOffset(index, total, visible) / (total - visible);
		return (top, thumbHeight);
	}
}
