using Glimbar.Core.Activities;
using Glimbar.Scene;

namespace Glimbar.Rendering;

internal readonly record struct CardPanelModeState(
	bool ForceSlim,
	bool OpenRequested,
	bool HudVisible,
	HudKind HudKind,
	bool Covered,
	bool HiddenUntilHover,
	MaximizedIslandMode MaximizedWindowMode,
	bool HasMediaSession,
	bool AnimateIdleFace,
	IslandActivity PrimaryActivity,
	IslandActivity CompanionActivity,
	bool OverlayActive,
	bool AllowExpansionWithoutMedia,
	bool ShowMediaWhenHidden = false,
	bool MediaPlaying = false,
	bool FullscreenHudOnly = false);
