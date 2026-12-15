using System.Buffers.Binary;
using Glimbar.App;

namespace Glimbar.Tests;

public sealed class WallpaperReaderTests
{
	[Fact]
	public void ProbeAcceptsFrameZeroAndIgnoresDuplicatesAndInvalidNumbers()
	{
		Assert.Empty(WallpaperFrameProbe.ParseFrameNumbers(null));
		Assert.True(WallpaperFrameProbe.ParseFrameNumbers("0, -1, 23, 23 , ,bad,2").SetEquals([0, 2, 23]));
	}

	[Fact]
	public void ApertureRejectsTruncationNegativeOffsetsAndIntegerOverflow()
	{
		Span<byte> data = stackalloc byte[16];
		data.Clear();
		BinaryPrimitives.WriteInt16LittleEndian(data[2..], 10);
		BinaryPrimitives.WriteInt16LittleEndian(data[6..], 4);
		BinaryPrimitives.WriteInt32LittleEndian(data[8..], 1910);
		BinaryPrimitives.WriteInt32LittleEndian(data[12..], 1076);
		Assert.Equal((10, 4, 1920, 1080), WallpaperAperture.Parse(data, 1920, 1080));
		Assert.Null(WallpaperAperture.Parse(data[..15], 1920, 1080));
		Assert.Null(WallpaperAperture.Parse(data, 1920, 1079));
		BinaryPrimitives.WriteInt16LittleEndian(data[6..], -1);
		Assert.Null(WallpaperAperture.Parse(data, 1920, 1080));
		BinaryPrimitives.WriteInt16LittleEndian(data[6..], 0);
		BinaryPrimitives.WriteInt32LittleEndian(data[8..], int.MaxValue);
		Assert.Null(WallpaperAperture.Parse(data, 1920, 1080));
	}
}
