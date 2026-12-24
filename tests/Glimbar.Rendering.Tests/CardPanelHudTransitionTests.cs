using Glimbar.Rendering;
using Glimbar.Scene;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CardPanelHudTransitionTests
{
	[Theory]
	[InlineData(IslandMode.Hidden)]
	[InlineData(IslandMode.Slim)]
	public void HudDoesNotRevealCompactMediaWhenReturningToClosedState(IslandMode closedMode)
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetMediaSessionAvailable(true);
		controller.SetMediaPlaying(true);
		if (closedMode == IslandMode.Hidden)
		{
			controller.SetHiddenUntilHover(true);
		}
		else
		{
			controller.MaximizedWindowMode = MaximizedIslandMode.Slim;
			controller.SetCovered(true);
		}
		controller.SnapToTargets();
		Assert.Equal(closedMode, controller.Mode);

		controller.UpdateHud(true, HudKind.InputSwitch);
		Assert.Equal(IslandMode.Hud, controller.Mode);
		float maxCompactWhileShowing = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			maxCompactWhileShowing = MathF.Max(maxCompactWhileShowing, controller.CompactOpacity);
			controller.AdvanceAnimations(1f / 60f);
		}
		Assert.Equal(1f, controller.HudProgress, precision: 3);
		Assert.True(maxCompactWhileShowing <= 0.0001f, $"compact layer reached {maxCompactWhileShowing:0.000} while showing HUD");

		controller.UpdateHud(false, HudKind.InputSwitch);
		Assert.Equal(closedMode, controller.Mode);
		float maxCompactWhileHiding = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			maxCompactWhileHiding = MathF.Max(maxCompactWhileHiding, controller.CompactOpacity);
			controller.AdvanceAnimations(1f / 60f);
		}
		Assert.True(maxCompactWhileHiding <= 0.0001f, $"compact layer reached {maxCompactWhileHiding:0.000} while hiding HUD");
		Assert.Equal(closedMode, controller.Mode);
	}

	[Fact]
	public void HudStillCrossfadesBackToVisibleCompactMedia()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetMediaSessionAvailable(true);
		controller.SetMediaPlaying(true);
		controller.SetHiddenUntilHover(true);
		controller.SetShowMediaWhenHidden(true);
		controller.SnapToTargets();
		Assert.Equal(IslandMode.Compact, controller.Mode);

		controller.UpdateHud(true, HudKind.InputSwitch);
		controller.SnapToTargets();
		Assert.Equal(IslandMode.Hud, controller.Mode);
		Assert.Equal(1f, controller.HudProgress, precision: 3);

		controller.UpdateHud(false, HudKind.InputSwitch);
		Assert.Equal(IslandMode.Compact, controller.Mode);
		float maxCompactOpacity = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
			maxCompactOpacity = MathF.Max(maxCompactOpacity, controller.CompactOpacity);
		}
		Assert.True(maxCompactOpacity > 0.5f, $"compact layer only reached {maxCompactOpacity:0.000}");
		Assert.Equal(IslandMode.Compact, controller.Mode);
	}

	[Theory]
	[InlineData(HudKind.Volume)]
	[InlineData(HudKind.InputSwitch)]
	[InlineData(HudKind.Notification)]
	public void ForceSlimStillShowsHudAndReturnsToSlim(HudKind kind)
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetForceSlim(true);
		controller.SnapToTargets();
		Assert.Equal(IslandMode.Slim, controller.Mode);

		controller.UpdateHud(true, kind);
		Assert.Equal(IslandMode.Hud, controller.Mode);
		controller.UpdateHud(false, kind);
		Assert.Equal(IslandMode.Slim, controller.Mode);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FullscreenHudOnlyShowsTransientHudAndThenReturnsToHidden(bool forceSlim)
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetForceSlim(forceSlim);
		controller.MaximizedWindowMode = MaximizedIslandMode.Slim;
		controller.SetCovered(true);
		controller.SetFullscreenHudOnly(true);
		controller.SnapToTargets();
		Assert.Equal(IslandMode.Hidden, controller.Mode);

		controller.UpdateHud(true, HudKind.Volume);
		Assert.Equal(IslandMode.Hud, controller.Mode);
		for (int frame = 0; frame < 300; frame++)
			controller.AdvanceAnimations(1f / 60f);
		Assert.Equal(1f, controller.HudProgress, precision: 3);

		controller.UpdateHud(false, HudKind.Volume);
		Assert.Equal(IslandMode.Hidden, controller.Mode);
		float maxCompactOpacity = 0f;
		for (int frame = 0; frame < 300; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
			maxCompactOpacity = MathF.Max(maxCompactOpacity, controller.CompactOpacity);
		}
		Assert.True(maxCompactOpacity <= 0.0001f, $"compact layer reached {maxCompactOpacity:0.000}");
		Assert.Equal(IslandMode.Hidden, controller.Mode);
	}
}
