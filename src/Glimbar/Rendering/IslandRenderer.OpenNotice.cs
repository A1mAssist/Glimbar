using System.Collections.Generic;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public record struct OpenNotice(IReadOnlyList<string> Title, IReadOnlyList<string> Body, float Height);
}
