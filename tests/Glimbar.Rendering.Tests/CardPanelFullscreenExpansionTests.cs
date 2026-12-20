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

	[Fact]
	public void FullscreenCardDoesNotFlashCompactLayerWhileClosing()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetFullscreen(true);
		controller.MaximizedWindowMode = MaximizedIslandMode.Hidden;
		controller.SetCovered(true);
		controller.SnapToTargets();
		Assert.Equal(IslandMode.Hidden, controller.Mode);

		controller.SetOpenRequested(true);
		AdvanceUntilSettled(controller);
		Assert.Equal(IslandMode.Expanded, controller.Mode);
		Assert.Equal(0f, controller.CompactOpacity);

		controller.SetOpenRequested(false);
		Assert.Equal(IslandMode.Hidden, controller.Mode);
		float maxCompactOpacity = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
			maxCompactOpacity = MathF.Max(maxCompactOpacity, controller.CompactOpacity);
		}
		Assert.True(maxCompactOpacity <= 0.0001f, $"compact layer reached {maxCompactOpacity:0.000} while closing");
		Assert.Equal(IslandMode.Hidden, controller.Mode);
	}

	[Fact]
	public void NormalCardStillCrossfadesIntoCompactLayerWhileClosing()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SnapToTargets();
		controller.SetOpenRequested(true);
		AdvanceUntilSettled(controller);
		Assert.Equal(IslandMode.Expanded, controller.Mode);

		controller.SetOpenRequested(false);
		float maxCompactOpacity = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
			maxCompactOpacity = MathF.Max(maxCompactOpacity, controller.CompactOpacity);
		}
		Assert.True(maxCompactOpacity > 0.5f, $"compact layer only reached {maxCompactOpacity:0.000}");
		Assert.Equal(IslandMode.Idle, controller.Mode);
	}

	private static void AdvanceUntilSettled(CardPanelController controller)
	{
		for (int frame = 0; frame < 300 && controller.IsAnimating; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
		}
		Assert.False(controller.IsAnimating);
	}
}
