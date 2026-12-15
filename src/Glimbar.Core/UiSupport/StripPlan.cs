using Glimbar.Core.Diagnostics;

namespace Glimbar.Core.UiSupport;

public record struct StripPlan(OverlayItem Items, bool Bars, float Width)
{
	public static readonly StripPlan Empty = new StripPlan(OverlayItem.None, false, 0f);
}
