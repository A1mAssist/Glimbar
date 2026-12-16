using Glimbar.Scene;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private record struct PlainWeatherLines(string Temperature, string Sky, string Place, string Range, GlimbarIcon? Icon);
}
