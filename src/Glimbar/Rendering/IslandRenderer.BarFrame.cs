using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public record struct BarFrame(SKCanvas Canvas, float Left, float Width, float Cy, float Progress, float Head, SKColor Color, float Seconds, float Hover, float HoverX, float Alpha)
	{
		public float Right => Left + Width;
	}
}
