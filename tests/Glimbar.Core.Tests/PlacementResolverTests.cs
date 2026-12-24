using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class PlacementResolverTests
{
	private static readonly PlacementFacts FullscreenGame = new(
		Cover.Fullscreen,
		Rule: null,
		ForegroundIsGame: true,
		ExclusiveFullscreen: false,
		GamerOverlay: true,
		StripShowsAnything: true,
		StripEverywhere: false,
		HideInFullscreen: false,
		HiddenByUser: false,
		ForegroundIsFullscreen: true);

	[Fact]
	public void FullscreenGameStaysHiddenWithoutTransientHud()
	{
		Placement placement = PlacementResolver.Resolve(FullscreenGame);

		Assert.True(placement.Hide);
		Assert.False(placement.HudOnly);
		Assert.False(placement.Overlay);
	}

	[Fact]
	public void VolumeOrBrightnessHudCanRevealAFullscreenGame()
	{
		Placement placement = PlacementResolver.Resolve(FullscreenGame with { TransientHud = true });

		Assert.False(placement.Hide);
		Assert.True(placement.HudOnly);
		Assert.False(placement.Overlay);
		Assert.True(placement.Covered);
	}

	[Fact]
	public void ManualHideAndHideRulesStillWinOverTransientHud()
	{
		Placement hidden = PlacementResolver.Resolve(FullscreenGame with { TransientHud = true, HiddenByUser = true });
		Assert.True(hidden.Hide);
		Assert.False(hidden.HudOnly);

		Placement ruleHidden = PlacementResolver.Resolve(FullscreenGame with { TransientHud = true, Rule = RuleBehaviour.Hide });
		Assert.True(ruleHidden.Hide);
		Assert.False(ruleHidden.HudOnly);
	}

	[Fact]
	public void HiddenFullscreenAppsCanAlsoRevealTransientHud()
	{
		PlacementFacts hiddenFullscreenApp = FullscreenGame with
		{
			ForegroundIsGame = false,
			ForegroundIsFullscreen = false,
			HideInFullscreen = true,
			TransientHud = true
		};
		Placement placement = PlacementResolver.Resolve(hiddenFullscreenApp);

		Assert.False(placement.Hide);
		Assert.True(placement.HudOnly);
		Placement manuallyHidden = PlacementResolver.Resolve(hiddenFullscreenApp with { HiddenByUser = true });
		Assert.True(manuallyHidden.Hide);
		Assert.False(manuallyHidden.HudOnly);
		Placement ruleHidden = PlacementResolver.Resolve(hiddenFullscreenApp with { Rule = RuleBehaviour.Hide });
		Assert.True(ruleHidden.Hide);
		Assert.False(ruleHidden.HudOnly);
	}
}
