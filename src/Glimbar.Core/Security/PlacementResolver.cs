using Glimbar.Core.Rules;

namespace Glimbar.Core.Security;

public static class PlacementResolver
{
	public static Placement Resolve(PlacementFacts facts)
	{
		bool fullscreen = facts.Cover == Cover.Fullscreen;
		bool noRule = facts.Rule is null;
		bool game = facts.Rule == RuleBehaviour.Game || (noRule && facts.ForegroundIsGame);
		bool fullscreenGame = game && (facts.ForegroundIsFullscreen || facts.ExclusiveFullscreen);
		bool stripRequested = game || (noRule && (facts.ExclusiveFullscreen || facts.StripEverywhere
			|| (fullscreen && facts.StripOverFullscreen)));
		bool useStrip = !fullscreenGame && stripRequested && facts.GamerOverlay && facts.StripShowsAnything;
		bool fullscreenWithoutStrip = fullscreen && !useStrip;
		bool keepVisible = facts.Rule is RuleBehaviour.Normal or RuleBehaviour.Slim;
		bool transientAllowed = facts.TransientHud && !facts.HiddenByUser && facts.Rule != RuleBehaviour.Hide;
		bool fullscreenWouldHide = fullscreenGame || (fullscreenWithoutStrip && facts.HideInFullscreen && !keepVisible);
		bool revealTransientHud = transientAllowed && fullscreenWouldHide;
		// Fullscreen games and explicitly hidden fullscreen apps stay hidden unless a
		// transient HUD has been approved for that surface. Manual hide and Hide rules win.
		bool hide = fullscreenGame
			? !revealTransientHud
			: facts.HiddenByUser || facts.Rule == RuleBehaviour.Hide
				|| (fullscreenWithoutStrip && facts.HideInFullscreen && !keepVisible && !transientAllowed);

		return new Placement(
			Overlay: useStrip,
			ForceSlim: facts.Rule == RuleBehaviour.Slim,
			Covered: (facts.Cover == Cover.Covered || fullscreenWithoutStrip) && facts.Rule != RuleBehaviour.Normal,
			Hide: hide,
			HudOnly: revealTransientHud);
	}
}
