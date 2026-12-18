using System;
using System.Windows;
using System.Windows.Controls;

namespace Glimbar.Windowing;

internal sealed class ChoiceCardPanel : Panel
{
	private const double HorizontalGap = 8.0;
	private const double VerticalGap = 8.0;

	private readonly double _minItemWidth;
	private readonly int _maxColumns;
	private readonly double _naturalWidth;

	public ChoiceCardPanel(int count, ChoiceCardMetrics metrics)
	{
		_minItemWidth = metrics.MinItemWidth;
		_maxColumns = Math.Max(1, Math.Min(metrics.MaxColumns, Math.Max(1, count)));
		_naturalWidth = metrics.NaturalWidth;
	}

	private int ColumnsFor(double width)
	{
		int count = InternalChildren.Count;
		if (count <= 0)
			return 1;
		int columns = (int)Math.Floor((Math.Max(width, _minItemWidth) + HorizontalGap) / (_minItemWidth + HorizontalGap));
		return Math.Clamp(columns, 1, Math.Min(_maxColumns, count));
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		int count = InternalChildren.Count;
		if (count == 0)
			return new Size(0.0, 0.0);
		bool unbounded = double.IsInfinity(availableSize.Width);
		double width = unbounded ? _naturalWidth : Math.Max(_minItemWidth, availableSize.Width);
		int columns = ColumnsFor(width);
		double itemWidth = Math.Max(1.0, (width - (columns - 1) * HorizontalGap) / columns);
		double itemHeight = 0.0;
		for (int index = 0; index < count; index++)
		{
			UIElement child = InternalChildren[index];
			child.Measure(new Size(itemWidth, double.PositiveInfinity));
			itemHeight = Math.Max(itemHeight, child.DesiredSize.Height);
		}
		int rows = (int)Math.Ceiling(count / (double)columns);
		return new Size(width, rows * itemHeight + Math.Max(0, rows - 1) * VerticalGap);
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		int count = InternalChildren.Count;
		if (count == 0 || finalSize.Width <= 0.0)
			return finalSize;
		int columns = ColumnsFor(finalSize.Width);
		double itemWidth = Math.Max(1.0, (finalSize.Width - (columns - 1) * HorizontalGap) / columns);
		double rowHeight = 0.0;
		for (int index = 0; index < count; index++)
			rowHeight = Math.Max(rowHeight, InternalChildren[index].DesiredSize.Height);
		for (int index = 0; index < count; index++)
		{
			int row = index / columns;
			int column = index % columns;
			InternalChildren[index].Arrange(new Rect(
				column * (itemWidth + HorizontalGap),
				row * (rowHeight + VerticalGap),
				itemWidth,
				rowHeight));
		}
		return finalSize;
	}
}
