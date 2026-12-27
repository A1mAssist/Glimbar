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

	[Theory]
	[InlineData(null, true, false, false)]
	[InlineData(null, true, false, true)]
	[InlineData(RuleBehaviour.Game, false, false, false)]
	[InlineData(null, true, true, false)]
	[InlineData(RuleBehaviour.Game, false, true, true)]
	public void FullscreenGameKeepsEnabledStrip(RuleBehaviour? rule, bool detected, bool exclusive, bool hideOtherFullscreenApps)
	{
		var game = FullscreenGame with
		{
			Rule = rule, ForegroundIsGame = detected,
			ExclusiveFullscreen = exclusive, HideInFullscreen = hideOtherFullscreenApps
		};

		var placement = PlacementResolver.Resolve(game);
		Assert.True(placement.Overlay);
		Assert.False(placement.Hide);
		Assert.False(placement.HudOnly);
		Assert.Equal(placement, PlacementResolver.Resolve(game with { TransientHud = true }));
	}

	[Theory]
	[InlineData(true, false, true)]
	[InlineData(true, true, false)]
	[InlineData(false, false, true)]
	[InlineData(false, true, false)]
	public void FullscreenGameWithoutUsableStripOnlyRevealsTransientHud(bool exclusive, bool enabled, bool metrics)
	{
		var game = FullscreenGame with
		{
			ExclusiveFullscreen = exclusive, GamerOverlay = enabled, StripShowsAnything = metrics,
			StripEverywhere = true, StripOverFullscreen = true
		};
		Placement hidden = PlacementResolver.Resolve(game);
		Assert.True(hidden.Hide);
		Assert.False(hidden.HudOnly);
		Assert.False(hidden.Overlay);

		Placement placement = PlacementResolver.Resolve(game with { TransientHud = true });

		Assert.False(placement.Hide);
		Assert.True(placement.HudOnly);
		Assert.False(placement.Overlay);
		Assert.True(placement.Covered);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ManualHideAndHideRulesStillWinOverTransientHud(bool exclusive)
	{
		var game = FullscreenGame with { ExclusiveFullscreen = exclusive, TransientHud = true };
		Placement hidden = PlacementResolver.Resolve(game with { HiddenByUser = true });
		Assert.True(hidden.Hide);
		Assert.False(hidden.Overlay);
		Assert.False(hidden.HudOnly);

		Placement ruleHidden = PlacementResolver.Resolve(game with { Rule = RuleBehaviour.Hide });
		Assert.True(ruleHidden.Hide);
		Assert.False(ruleHidden.Overlay);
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
