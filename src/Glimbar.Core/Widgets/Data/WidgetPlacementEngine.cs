using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetPlacementEngine
{
	public static WidgetRect ResolveDrop(WidgetRect desired, WidgetRect workArea,
		IReadOnlyList<WidgetRect> others, double uiScale, bool snap = true)
	{
		desired = WidgetSnapEngine.Clamp(desired, workArea);
		if (others.Any(other => desired.Overlaps(other, 0.5)))
		{
			var free = WidgetLayoutEngine.FindFreeSpot(workArea, others, desired.Width, desired.Height,
				WidgetLayoutEngine.DefaultMargin * uiScale, WidgetSnapEngine.DefaultGap * uiScale,
				(desired.Left, desired.Top));
			return desired.WithPosition(free.X, free.Y);
		}

		if (!snap) return desired;
		WidgetRect snapped = WidgetSnapEngine.SnapMove(desired, workArea, others,
			threshold: WidgetSnapEngine.DefaultThreshold * uiScale,
			releaseThreshold: WidgetSnapEngine.DefaultReleaseThreshold * uiScale,
			gap: WidgetSnapEngine.DefaultGap * uiScale).Bounds;
		return others.Any(other => snapped.Overlaps(other, 0.5)) ? desired : snapped;
	}
}
