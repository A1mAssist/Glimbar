using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public record struct TextShape(SKTextBlob? Blob, float Width);
}
