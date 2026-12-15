using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.UiSupport;

namespace Glimbar.Widgets;

internal sealed class WheelScrollViewer : ScrollViewer
{
	protected override void OnMouseWheel(MouseWheelEventArgs e)
	{
		if (!e.Handled)
		{
			e.Handled = true;
			if (!(ScrollableHeight <= 0.0))
			{
				double scrollDelta = GpuAdapterLoadTracker.ComputeAdapterLoad(e.Delta, SystemParameters.WheelScrollLines, ViewportHeight);
				ScrollToVerticalOffset(Math.Clamp(VerticalOffset + scrollDelta, 0.0, ScrollableHeight));
			}
		}
	}
}
