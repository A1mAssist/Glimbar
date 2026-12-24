using Glimbar.Core.Rules;

namespace Glimbar.Core.Security;

public record struct PlacementFacts(Cover Cover, RuleBehaviour? Rule, bool ForegroundIsGame, bool ExclusiveFullscreen, bool GamerOverlay, bool StripShowsAnything, bool StripEverywhere, bool HideInFullscreen, bool HiddenByUser, bool StripOverFullscreen = false, bool ForegroundIsFullscreen = false, bool TransientHud = false);
