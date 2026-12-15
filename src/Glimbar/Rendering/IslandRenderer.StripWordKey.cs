using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public record struct StripWordKey(string Text, SKFont Font, SKColor Color, float ScaleX, float ScaleY, float PhaseX, float PhaseY);
}
