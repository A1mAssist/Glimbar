using Glimbar.Scene;

namespace Glimbar.Rendering;

public record struct Hit(IslandHit Kind, int Index = 0)
{
	public static readonly Hit None = new Hit(IslandHit.None);
}
