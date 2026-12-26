using Glimbar.Scene;

namespace Glimbar.Windowing;

internal record struct StartAnchor(int buttonLeft, int buttonRight, int barTop, int screenLeft, int screenRight, int screenTop)
{
	public int ButtonLeft { get; set; } = buttonLeft;

	public int ButtonRight { get; set; } = buttonRight;

	public int BarTop { get; set; } = barTop;
	public int? MenuBottom { get; init; }

	public int ScreenLeft { get; set; } = screenLeft;

	public int ScreenRight { get; set; } = screenRight;

	public int ScreenTop { get; set; } = screenTop;

	public IslandSide Edge { get; set; } = IslandSide.Top;

	public int ButtonTop { get; set; } = 0;

	public int BarLeft { get; set; } = 0;

	public int BarRight { get; set; } = 0;

	public int ScreenBottom { get; set; } = 0;

	public void Deconstruct(
		out int buttonLeft,
		out int buttonRight,
		out int barTop,
		out int screenLeft,
		out int screenRight,
		out int screenTop)
	{
		buttonLeft = ButtonLeft;
		buttonRight = ButtonRight;
		barTop = BarTop;
		screenLeft = ScreenLeft;
		screenRight = ScreenRight;
		screenTop = ScreenTop;
	}
}
