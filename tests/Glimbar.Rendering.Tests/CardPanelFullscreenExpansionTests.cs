using Glimbar.Core.Media.Lyrics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CardPanelFullscreenExpansionTests
{
	[Theory]
	[InlineData(IslandMode.Slim)]
	[InlineData(IslandMode.Overlay)]
	[InlineData(IslandMode.Hidden)]
	public void FullscreenCardStartsAtItsFinalSizeEvenAfterReopen(IslandMode closedMode)
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetFullscreen(true);
		switch (closedMode)
		{
			case IslandMode.Slim:
				controller.SetForceSlim(true);
				break;
			case IslandMode.Overlay:
				controller.SetOverlayActive(true);
				break;
			case IslandMode.Hidden:
				controller.SetHiddenUntilHover(true);
				break;
		}
		controller.SnapToTargets();
		Assert.Equal(closedMode, controller.Mode);

		for (int opening = 0; opening < 2; opening++)
		{
			controller.SetOpenRequested(true);
			Assert.Equal(IslandMode.Expanded, controller.Mode);
			SpringVector target = controller.PanelLayoutSize;
			Assert.Equal(target.X, controller.Width, precision: 3);
			Assert.Equal(target.Y, controller.Height, precision: 3);
			controller.AdvanceAnimations(1f / 60f);
			Assert.Equal(target.X, controller.Width, precision: 3);
			Assert.Equal(target.Y, controller.Height, precision: 3);

			controller.SetOpenRequested(false);
			controller.SnapToTargets();
			Assert.Equal(closedMode, controller.Mode);
		}
	}

	[Fact]
	public void NormalCompactExpansionStillAnimatesFromTheClosedPill()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetForceSlim(true);
		controller.SnapToTargets();

		controller.SetOpenRequested(true);

		SpringVector target = controller.PanelLayoutSize;
		Assert.True(controller.Width < target.X);
		Assert.True(controller.Height < target.Y);
		controller.AdvanceAnimations(1f / 60f);
		Assert.True(controller.Width < target.X);
		Assert.True(controller.Height < target.Y);
	}
}
