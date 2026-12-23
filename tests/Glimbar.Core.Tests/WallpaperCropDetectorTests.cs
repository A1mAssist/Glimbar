using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class WallpaperCropDetectorTests
{
	[Theory]
	[InlineData(0, true)]
	[InlineData(10, true)]
	[InlineData(11, false)]
	public void CountsCornersOnceAndHonoursBothAlphaThresholds(int missing, bool bordered)
	{
		const int width = 24, height = 28; // 100 samples in the outer ring.
		var pixels = new byte[width * height * 4];
		for (int y = 0; y < height; y++)
		for (int x = 0; x < width; x++)
		{
			int depth = Math.Min(Math.Min(x, width - 1 - x), Math.Min(y, height - 1 - y));
			pixels[(y * width + x) * 4 + 3] = depth switch
			{
				0 => y == 0 && x < missing ? (byte)8 : (byte)255,
				1 => 16,
				_ => x is >= 8 and < 16 && y is >= 10 and < 18 ? (byte)128 : (byte)0
			};
		}
		Assert.Equal(bordered, WallpaperCropDetector.HasTransparentBorder(pixels, width, height));
		Assert.Equal(bordered ? (8, 10, 8) : (0, 0, 24), WallpaperCropDetector.DetectCrop(pixels, width, height));
	}
}
