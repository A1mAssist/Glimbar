using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public class WindowsSessionEndTests
{
	[Fact]
	public void CloseAppFlagIsServicingClose()
	{
		Assert.True(WindowsSessionEnd.IsServicingClose(WindowsSessionEnd.CloseApp));
	}

	[Theory]
	[InlineData(0u)]
	[InlineData(0x40000000u)]
	[InlineData(0x80000000u)]
	public void OtherSessionEndFlagsAreNotServicingClose(uint flags)
	{
		Assert.False(WindowsSessionEnd.IsServicingClose(flags));
	}

	[Fact]
	public void CloseAppIsDetectedInCombinedFlags()
	{
		Assert.True(WindowsSessionEnd.IsServicingClose(WindowsSessionEnd.CloseApp | 0x80000000u));
	}
}
