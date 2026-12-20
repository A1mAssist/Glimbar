using Glimbar.Rendering.Painters;
using Glimbar.Services.Integrations;
using Xunit;

namespace Glimbar.Tests;

public sealed class MediaLatencyTests
{
	[Fact]
	public void OnlyLatestUncancelledRefreshMayPublish()
	{
		Assert.True(MediaSession.RefreshResultIsCurrent(7, 7, cancelled: false));
		Assert.False(MediaSession.RefreshResultIsCurrent(7, 8, cancelled: false));
		Assert.False(MediaSession.RefreshResultIsCurrent(7, 7, cancelled: true));
	}

	[Theory]
	[InlineData(true, false, 1.0, true)]
	[InlineData(true, true, 0.1, false)]
	[InlineData(true, true, 0.5, true)]
	[InlineData(false, true, 1.0, false)]
	public void VisualizerSnapsOnlyWhenPlaybackStartsAfterAGap(
		bool playing, bool wasPlaying, double elapsedSeconds, bool expected)
	{
		Assert.Equal(expected, MediaPainter.ShouldSnapVisualizer(
			playing, wasPlaying, nowSeconds: 10.0, lastDrawSeconds: 10.0 - elapsedSeconds));
	}
}
