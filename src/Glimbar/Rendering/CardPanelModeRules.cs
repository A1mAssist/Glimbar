using Glimbar.Core.Activities;
using Glimbar.Scene;

namespace Glimbar.Rendering;

internal static class CardPanelModeRules
{
	public static IslandMode DetermineMode(CardPanelModeState state)
	{
		if (state.FullscreenHudOnly)
		{
			return state.HudVisible ? IslandMode.Hud : IslandMode.Hidden;
		}

		if (state.HudVisible && IsExpansionBlockingHud(state.HudKind))
		{
			return IslandMode.Hud;
		}

		if (state.OpenRequested && state.AllowExpansionWithoutMedia)
		{
			return IslandMode.Expanded;
		}

		if (state.HudVisible)
		{
			return IslandMode.Hud;
		}

		if (state.ForceSlim && !state.OpenRequested)
		{
			return IslandMode.Slim;
		}

		if (state.OverlayActive)
		{
			return IslandMode.Overlay;
		}

		if (state.OpenRequested)
		{
			return IslandMode.Idle;
		}

		if (state.HudVisible)
		{
			return IslandMode.Hud;
		}

		bool mediaPlaying = state.ShowMediaWhenHidden && state.HasMediaSession && state.MediaPlaying
			&& (state.PrimaryActivity == IslandActivity.Media || state.CompanionActivity == IslandActivity.Media);
		bool liveActivity = IsLiveActivity(state.PrimaryActivity) || IsLiveActivity(state.CompanionActivity);
		if (state.HiddenUntilHover && !liveActivity && !mediaPlaying)
		{
			return IslandMode.Hidden;
		}

		if (state.Covered && state.MaximizedWindowMode == MaximizedIslandMode.Slim)
		{
			return IslandMode.Slim;
		}
		if (state.Covered && state.MaximizedWindowMode == MaximizedIslandMode.Hidden)
		{
			return IslandMode.Hidden;
		}

		return state.PrimaryActivity != IslandActivity.None && !IsIdleFaceVisible(state) || mediaPlaying
			? IslandMode.Compact
			: IslandMode.Idle;
	}

	private static bool IsLiveActivity(IslandActivity activity)
	{
		return activity is IslandActivity.Call or IslandActivity.Recording or IslandActivity.Download
			or IslandActivity.Export or IslandActivity.Agent;
	}

	public static bool IsExpansionBlockingHud(HudKind hudKind)
	{
		return hudKind is HudKind.Notification
			or HudKind.Welcome
			or HudKind.TimerDone
			or HudKind.Copied
			or HudKind.Reminder;
	}

	public static bool IsNotificationSizedHud(HudKind hudKind)
	{
		return hudKind is HudKind.Notification or HudKind.Welcome;
	}

	public static bool IsIdleFaceVisible(CardPanelModeState state)
	{
		return state.AnimateIdleFace
			&& state.HasMediaSession
			&& state.PrimaryActivity == IslandActivity.Media
			&& state.CompanionActivity == IslandActivity.None;
	}
}
