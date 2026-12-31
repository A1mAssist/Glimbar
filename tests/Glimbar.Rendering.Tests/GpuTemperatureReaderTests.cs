using Glimbar.Platform.Interop;
using Vortice.DXGI;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class GpuTemperatureReaderTests
{
	[Theory]
	[InlineData(512UL << 20, 512L << 20)]
	[InlineData(4UL << 30, 4L << 30)]
	[InlineData(16UL << 30, 16L << 30)]
	[InlineData(ulong.MaxValue, 0L)]
	public void AdapterCapacityPreservesLargeVramAndIgnoresUnrepresentableSizes(ulong bytes, long expected)
	{
		var description = new AdapterDescription1 { DedicatedVideoMemory = bytes };
		Assert.Equal(expected, GpuTemperatureReader.DecodeDedicatedMemoryBytes(description));
	}
}
