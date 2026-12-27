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
		// Borderless games cover the monitor but still support a desktop overlay.
		bool stripRequested = game
			? !facts.ExclusiveFullscreen
			: noRule && (facts.ExclusiveFullscreen || facts.StripEverywhere || (fullscreen && facts.StripOverFullscreen));
		bool blocked = facts.HiddenByUser || facts.Rule == RuleBehaviour.Hide;
		bool useStrip = !blocked && stripRequested && facts.GamerOverlay && facts.StripShowsAnything;
		bool fullscreenWithoutStrip = fullscreen && !useStrip;
		bool keepVisible = facts.Rule is RuleBehaviour.Normal or RuleBehaviour.Slim;
		bool fullscreenWouldHide = !useStrip && (fullscreenGame || (fullscreen && facts.HideInFullscreen && !keepVisible));
		bool revealTransientHud = !blocked && facts.TransientHud && fullscreenWouldHide;

		return new Placement(
			Overlay: useStrip,
			ForceSlim: facts.Rule == RuleBehaviour.Slim,
			Covered: (facts.Cover == Cover.Covered || fullscreenWithoutStrip) && facts.Rule != RuleBehaviour.Normal,
			Hide: blocked || (fullscreenWouldHide && !revealTransientHud),
			HudOnly: revealTransientHud);
	}
}
