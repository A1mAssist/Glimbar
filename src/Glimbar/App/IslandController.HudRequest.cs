using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record HudRequest(HudKind Kind, float Seconds, string Message);
}
