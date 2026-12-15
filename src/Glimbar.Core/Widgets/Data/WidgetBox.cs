namespace Glimbar.Core.Widgets.Data;

public record struct WidgetBox(float X, float Y, float Width, float Height)
{
	public float Right => X + Width;

	public float Bottom => Y + Height;
}
