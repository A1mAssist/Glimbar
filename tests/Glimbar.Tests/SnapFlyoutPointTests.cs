using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class SnapFlyoutPointTests
{
	[Fact]
	public void DetectorExposesPointLookupThroughItsPublicSurface()
	{
		// The real answer depends on live shell windows; here we only pin the API the wheel hook uses.
		Assert.False(SnapFlyoutDetector.ContainsPoint(-1, -1));
	}
}
