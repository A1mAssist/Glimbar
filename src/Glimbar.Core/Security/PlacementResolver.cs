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
		// Fully hide a fullscreen game, including during reminders; other fullscreen apps
		// keep the slim strip unless hiding them was explicitly requested.
		bool hide = fullscreenGame || !facts.Reminding && (facts.HiddenByUser || facts.Rule == RuleBehaviour.Hide
			|| (fullscreenWithoutStrip && facts.HideInFullscreen && !keepVisible));

		return new Placement(
			Overlay: useStrip && !facts.Reminding,
			ForceSlim: facts.Rule == RuleBehaviour.Slim,
			Covered: (facts.Cover == Cover.Covered || fullscreenWithoutStrip) && facts.Rule != RuleBehaviour.Normal,
			Hide: hide);
	}
}
