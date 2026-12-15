using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public record struct FlyoutSource(string Key, string Name, SKImage? Image, bool Running);
}
