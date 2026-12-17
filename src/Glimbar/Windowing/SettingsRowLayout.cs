using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Glimbar.Windowing;

internal static class SettingsRowLayout
{
	private const double MinLabelWidth = 160;
	private const double ColumnGap = 24;
	private const double RowGap = 10;

	public static void Attach(Grid row, FrameworkElement label, UIElement control)
	{
		var element = control as FrameworkElement;
		var alignment = element?.HorizontalAlignment ?? HorizontalAlignment.Stretch;
		var margin = element?.Margin ?? default;
		var parts = ShrinkableParts(control).ToArray();
		bool stacked = false;
		row.SizeChanged += Resize;

		double NaturalWidth()
		{
			if (parts.Length > 0 && parts[0].Part == element)
				return parts[0].Width;

			// Measure the original control, even if the previous layout narrowed its children.
			foreach (var (part, width) in parts)
				part.Width = width;
			control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			return control.DesiredSize.Width;
		}

		void Resize(object sender, SizeChangedEventArgs args)
		{
			if (!args.WidthChanged || row.ActualWidth <= 0)
				return;

			FrameworkElement? fit = control as FrameworkElement;
			bool fillWhenStacked = fit is { Tag: "fit-when-stacked" };
			bool fitContentWhenStacked = fit is { Tag: "fit-content-when-stacked" };
			if (fit != null && (fillWhenStacked || fitContentWhenStacked) && !double.IsNaN(fit.Width))
				fit.Width = double.NaN;
			double naturalWidth = NaturalWidth();
			bool stack = row.ActualWidth < naturalWidth + ColumnGap + MinLabelWidth;
			double available = Math.Max(0, row.ActualWidth - margin.Left - margin.Right);
			foreach (var (part, width) in parts)
				part.Width = stack ? Math.Min(width, available) : width;
			if (fillWhenStacked)
				fit!.Width = stack ? available : double.NaN;
			else if (fitContentWhenStacked)
				fit!.Width = stack ? Math.Min(naturalWidth, available) : double.NaN;

			if (stack == stacked)
				return;
			stacked = stack;
			Grid.SetRow(control, stack ? 1 : 0);
			Grid.SetColumn(control, stack ? 0 : 1);
			Grid.SetColumnSpan(label, stack ? 2 : 1);
			label.Margin = new Thickness(0, 0, stack ? 0 : ColumnGap, 0);
			if (element != null)
			{
				element.HorizontalAlignment = stack ? HorizontalAlignment.Left : alignment;
				element.Margin = stack ? new Thickness(margin.Left, margin.Top + RowGap, margin.Right, margin.Bottom) : margin;
			}
		}
	}

	private static IEnumerable<(FrameworkElement Part, double Width)> ShrinkableParts(UIElement root)
	{
		if (root is FrameworkElement { Tag: "shrink-when-stacked" } part && !double.IsNaN(part.Width))
			yield return (part, part.Width);
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
			foreach (var item in ShrinkableParts(child))
				yield return item;
	}
}
