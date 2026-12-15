using System.Diagnostics;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Tests;

public sealed class WallpaperPresentationTests
{
	[Theory]
	[InlineData("decoder stopped", true, false, false, "playback failed")]
	[InlineData(null, false, true, true, "no frame")]
	[InlineData(null, true, true, false, "no frame copied")]
	[InlineData(null, true, false, true, "no frame after waking")]
	[InlineData(null, true, false, false, null)]
	public void CheckRequiresSuccessfulPlaybackAndRequestedFrames(string? error, bool hasFrame,
		bool missingCopy, bool missingWakeFrame, string? expected)
	{
		Assert.Equal(expected, WallpaperCheckCommand.GetFailure(error, hasFrame, missingCopy, missingWakeFrame));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(1)]
	[InlineData(-1)]
	[InlineData(7 * 24 * 3600)]
	public void MediaClockRetainsWholeSecondsDuringLongPlayback(int seconds)
	{
		Assert.Equal(seconds * Stopwatch.Frequency,
			LiveWallpaperPlayer.ToStopwatchTicks(seconds * TimeSpan.TicksPerSecond));
	}

	[Fact]
	public void PrerollOnlyDiscardsFramesWithinFiveSecondsOfResumePoint()
	{
		long minimum = TimeSpan.FromSeconds(10).Ticks;
		Assert.False(LiveWallpaperPlayer.IsPrerollFrame(minimum, minimum));
		Assert.True(LiveWallpaperPlayer.IsPrerollFrame(minimum - 1, minimum));
		Assert.True(LiveWallpaperPlayer.IsPrerollFrame(minimum / 2, minimum));
		Assert.False(LiveWallpaperPlayer.IsPrerollFrame(minimum / 2 - 1, minimum));
	}

	[Fact]
	public void LateFramesAreDroppedOnlyWhenThereIsAnotherPicture()
	{
		Assert.False(LiveWallpaperPlayer.ShouldDropFrame(21, 10, 1));
		Assert.False(LiveWallpaperPlayer.ShouldDropFrame(20, 10, 2));
		Assert.True(LiveWallpaperPlayer.ShouldDropFrame(21, 10, 2));
	}

	[Theory]
	[InlineData(640, 360, 1, 2560, true)]
	[InlineData(640, 360, 1, 2576, true)]
	[InlineData(640, 360, 1, 2559, false)]
	[InlineData(640, 360, 0, 2560, false)]
	[InlineData(640, 0, 1, 2560, false)]
	[InlineData(int.MaxValue, 1, 1, int.MaxValue, false)]
	public void CaptureRequiresAnAddressAndAtLeastFourBytesPerPixel(int width, int height, int address, int stride, bool valid)
	{
		Assert.Equal(valid, LiveWallpaperPlayer.CanCopyFrame(width, height, address, stride));
	}
}
