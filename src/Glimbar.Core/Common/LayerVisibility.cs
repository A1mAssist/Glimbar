using System;
using System.Collections.Generic;
using Glimbar.Core.Wallpaper;

namespace Glimbar.Core.Common;

public static class LayerVisibility
{
	public const double CoverageThreshold = 0.8;

	public static int FindCoveringIndex(IReadOnlyList<LayerWindow> layers, ScreenRect bounds)
	{
		for (int index = 0; index < layers.Count; index++)
		{
			if (CoversMostOf(layers[index], bounds))
			{
				return index;
			}
		}
		return -1;
	}

	public static bool CoversMostOf(LayerWindow layer, ScreenRect bounds)
	{
		if (!layer.Shown || bounds.IsEmpty || layer.Bounds.IsEmpty)
		{
			return false;
		}
		int overlapWidth = Math.Min(layer.Bounds.Right, bounds.Right) - Math.Max(layer.Bounds.Left, bounds.Left);
		int overlapHeight = Math.Min(layer.Bounds.Bottom, bounds.Bottom) - Math.Max(layer.Bounds.Top, bounds.Top);
		if (overlapWidth > 0 && overlapHeight > 0)
		{
			return (double)overlapWidth * (double)overlapHeight >= CoverageThreshold * (double)bounds.Width * (double)bounds.Height;
		}
		return false;
	}

	public static LayerPlace ResolvePlacement(bool isVisible, LayerWindow self, IReadOnlyList<LayerWindow> layers, ScreenRect bounds)
	{
		if (!isVisible || !CoversMostOf(self, bounds))
		{
			return LayerPlace.Hidden;
		}
		if (FindCoveringIndex(layers, bounds) < 0)
		{
			return LayerPlace.InView;
		}
		return LayerPlace.Under;
	}
}
