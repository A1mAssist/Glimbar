namespace Glimbar.Core.Widgets.Data;

public static class WidgetPressGesture
{
	public static bool Invert(bool active) => !active;

	public static bool CanClick(bool active, bool pressed) => !active || !pressed;

	public static WidgetPress ResolveGesture(bool pressed, bool moved, bool hasWidget, bool canMove)
	{
		if (pressed)
		{
			return moved ? WidgetPress.Click : WidgetPress.Nothing;
		}
		if (moved && !hasWidget)
		{
			return WidgetPress.Click;
		}
		return canMove ? WidgetPress.Move : WidgetPress.Nothing;
	}

	public static (double X, double Y) SelectDropPoint(bool hasCopyTarget, (double X, double Y)? copyOnThisScreen, (double X, double Y) dropped) =>
		hasCopyTarget && copyOnThisScreen is { } copy ? copy : dropped;
}
