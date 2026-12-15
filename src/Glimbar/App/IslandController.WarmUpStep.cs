using Glimbar.Scene;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record WarmUpStep(CardPanel Panel, bool WithSampleData);
}
