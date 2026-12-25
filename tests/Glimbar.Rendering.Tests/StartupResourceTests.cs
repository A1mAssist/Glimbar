using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class StartupResourceTests
{
	[Theory]
	[InlineData(45, 4096, false)]
	[InlineData(89, 650, false)]
	[InlineData(90, 1024, true)]
	[InlineData(82, 512, true)]
	public void OnlyTrimInLowMemoryConditions(uint load, ulong availableMb, bool expected)
	{
		Assert.False(ProcessMemoryReader.HasLowHeadroom(default));
		Assert.Equal(expected, ProcessMemoryReader.HasLowHeadroom(new MemoryStatusEx
		{
			TotalPhysicalBytes = 8UL << 30, AvailablePhysicalBytes = availableMb << 20, MemoryLoadPercent = load
		}));
	}
}
