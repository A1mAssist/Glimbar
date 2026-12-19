using Glimbar.Core.Common;
using Glimbar.Rendering;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CompactMediaPillWidthTests
{
	[Fact]
	public void RoundedCompactArtworkInsetIsTheWideValueThePainterDrawsWith()
	{
		var controller = new CardPanelController(new IslandMetrics());

		// At 100 % round corners the drawn inset is ClampStart(6, ComputeReveal(36, 0, 36, false, 1), 6) = 12.
		Assert.Equal(12f, controller.CompactArtworkInset, precision: 3);
	}

	[Fact]
	public void HugWidthMeasuredWithTheDrawnInsetKeepsRoomForTitleAndArtist()
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		var layout = new CompactMediaPillLayout(controller.CompactArtworkInset, metrics.CompactArtSize, 21.6f,
			metrics.CompactArtInset + 4f, metrics.CompactTitleWidth);

		const float titleWidth = 120f;
		const float artistWidth = 60f;
		float width = layout.DesiredWidth(titleWidth, artistWidth);
		controller.SetCompactMediaTitleWidth(width);

		Assert.True(layout.TryResolveTextWidth(titleWidth, artistWidth,
			layout.AvailableTextWidth(controller.CompactMediaTitleWidth), titleComplete: true,
			out _, out bool showArtist));
		Assert.True(showArtist);
		Assert.Equal(87.6f + titleWidth + CompactMediaPillLayout.LabelGap + artistWidth,
			controller.CompactMediaTitleWidth, precision: 2);
	}

	[Fact]
	public void TitleInPillWidthNeverDropsBelowTheOrdinaryCompactWidth()
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);

		controller.SetCompactMediaTitleWidth(160f);
		Assert.Equal(metrics.CompactWidth, controller.CompactMediaTitleWidth);

		controller.SetCompactMediaTitleWidth(metrics.CompactTitleWidth + 40f);
		Assert.Equal(metrics.CompactTitleWidth, controller.CompactMediaTitleWidth);
	}
}
