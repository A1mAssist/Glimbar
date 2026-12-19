using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class CompactMediaPillLayoutTests
{
	private static CompactMediaPillLayout Layout => new(
		ArtworkInset: 6f,
		ArtworkSize: 24f,
		VisualizerWidth: 21.6f,
		VisualizerRightInset: 10f,
		MaximumWidth: 280f);

	[Fact]
	public void ShortTitleAndArtistHugContentWithEqualGaps()
	{
		CompactMediaPillLayout layout = Layout;
		float width = layout.DesiredWidth(measuredTitleWidth: 45.2f, measuredArtistWidth: 71.3f);

		Assert.Equal(205.1f, width, precision: 2);
		Assert.True(layout.TryResolveTextWidth(45.2f, 71.3f, layout.AvailableTextWidth(width), titleComplete: true,
			out float textWidth, out bool showArtist));
		Assert.True(showArtist);
		Assert.Equal(123.5f, textWidth, precision: 2);

		float center = layout.TextCenterX(pillLeft: 0f, width);
		float textLeft = center - textWidth * 0.5f;
		float artworkRight = layout.ArtworkInset + layout.ArtworkSize;
		float visualizerLeft = width - layout.VisualizerRightInset - layout.VisualizerWidth;
		Assert.Equal(CompactMediaPillLayout.IconGap, textLeft - artworkRight, precision: 2);
		Assert.Equal(CompactMediaPillLayout.IconGap, visualizerLeft - (textLeft + textWidth), precision: 2);
	}

	[Fact]
	public void MinimumWidthKeepsExtraSpaceCentered()
	{
		CompactMediaPillLayout layout = Layout;
		float width = layout.DesiredWidth(measuredTitleWidth: 16f, measuredArtistWidth: 0f);

		Assert.Equal(CompactMediaPillLayout.MinimumWidth, width);
		float textLeft = layout.TextCenterX(0f, width) - 8f;
		float artworkRight = layout.ArtworkInset + layout.ArtworkSize;
		float visualizerLeft = width - layout.VisualizerRightInset - layout.VisualizerWidth;
		Assert.Equal(textLeft - artworkRight, visualizerLeft - (textLeft + 16f), precision: 2);
	}

	[Fact]
	public void ArtistIsOmittedWhenThePairDoesNotFitButTitleStillCentersAlone()
	{
		CompactMediaPillLayout layout = Layout;
		float width = layout.DesiredWidth(measuredTitleWidth: 150f, measuredArtistWidth: 100f);

		Assert.Equal(231.6f, width, precision: 2);
		Assert.True(layout.TryResolveTextWidth(150f, 100f, layout.AvailableTextWidth(width), titleComplete: true,
			out float textWidth, out bool showArtist));
		Assert.False(showArtist);
		Assert.Equal(150f, textWidth, precision: 2);
	}

	[Fact]
	public void ArtistShowsWhenThePairFitsExactlyAtTheCap()
	{
		CompactMediaPillLayout layout = Layout;
		float available = layout.AvailableTextWidth(layout.MaximumWidth);

		Assert.True(layout.TryResolveTextWidth(120f, 71.4f, available, titleComplete: true,
			out float textWidth, out bool showArtist));
		Assert.True(showArtist);
		Assert.Equal(198.4f, textWidth, precision: 2);
		Assert.Equal(280f, layout.DesiredWidth(120f, 71.4f), precision: 2);
	}

	[Fact]
	public void OverlongTitleCapsThePillAndNeverShowsArtist()
	{
		CompactMediaPillLayout layout = Layout;

		Assert.Equal(280f, layout.DesiredWidth(measuredTitleWidth: 260f, measuredArtistWidth: 40f), precision: 2);
		Assert.True(layout.TryResolveTextWidth(60f, 20f, availableWidth: 120f, titleComplete: false,
			out float textWidth, out bool showArtist));
		Assert.Equal(60f, textWidth, precision: 2);
		Assert.False(showArtist);
	}

	[Fact]
	public void AnimatedExpansionDoesNotRevealTextHiddenAtTheCompactWidth()
	{
		CompactMediaPillLayout layout = Layout;
		float compactWidth = layout.DesiredWidth(measuredTitleWidth: 150f, measuredArtistWidth: 100f);
		float compactAvailable = layout.AvailableTextWidth(compactWidth);
		float expandedAvailable = layout.AvailableTextWidth(animatedPillWidth: 400f, settledPillWidth: compactWidth);

		Assert.True(layout.TryResolveTextWidth(150f, 100f, compactAvailable, titleComplete: true,
			out _, out bool showArtistAtRest));
		Assert.False(showArtistAtRest);
		Assert.Equal(compactAvailable, expandedAvailable, precision: 2);
		Assert.True(layout.TryResolveTextWidth(150f, 100f, expandedAvailable, titleComplete: true,
			out _, out bool showArtistWhileOpening));
		Assert.False(showArtistWhileOpening);
		// The old live-width check would have admitted the artist during the expanded transition.
		Assert.True(layout.TryResolveTextWidth(150f, 100f, layout.AvailableTextWidth(400f), titleComplete: true,
			out _, out bool showArtistAtExpandedWidth));
		Assert.True(showArtistAtExpandedWidth);
	}

	[Fact]
	public void MissingTitleFallsBackToTheCompactMinimum()
	{
		CompactMediaPillLayout layout = Layout;

		Assert.Equal(CompactMediaPillLayout.MinimumWidth, layout.DesiredWidth(0f, 80f));
		Assert.False(layout.TryResolveTextWidth(0f, 80f, 198.4f, titleComplete: true, out _, out _));
	}
}
