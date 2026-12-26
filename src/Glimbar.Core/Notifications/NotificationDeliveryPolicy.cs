namespace Glimbar.Core.Notifications;

public enum NotificationDelivery { Silent, Show, MissedInFullscreen }

public static class NotificationDeliveryPolicy
{
	public static NotificationDelivery RouteAlert(bool silenced, bool focusAssist, bool ownFocusAssist, bool locked,
		bool fullscreen, bool hasFreeIsland, bool hasFullscreenTarget, bool allowFullscreen, bool smartScreens)
	{
		if (silenced || locked || (focusAssist && !ownFocusAssist)) return NotificationDelivery.Silent;
		if (hasFreeIsland && (!fullscreen || smartScreens || allowFullscreen)) return NotificationDelivery.Show;
		if (!fullscreen || !hasFullscreenTarget) return NotificationDelivery.Silent;
		return allowFullscreen ? NotificationDelivery.Show : NotificationDelivery.MissedInFullscreen;
	}

	public static bool UseFullscreenIsland(bool smartScreens, bool hasFreeIsland, bool allowFullscreen) =>
		allowFullscreen && !(smartScreens && hasFreeIsland);

	/// <summary>
	/// History always keeps a notice. This decides whether it may also pop over the island.
	/// System mirror and app alerts stay quiet during focus time, lock screen and full-screen apps
	/// unless Glimbar owns focus assist or the user opted into full-screen alerts;
	/// Glimbar's own notices keep their existing behaviour apart from never popping over hidden windows.
	/// </summary>
	public static bool ShouldShowHud(NotificationSourceKind source, bool focusAssist, bool ownFocusAssist,
		bool sessionLocked, bool fullscreen, bool fullScreenEnabled, bool islandHidden)
	{
		if (islandHidden)
			return false;
		if (source is NotificationSourceKind.System or NotificationSourceKind.AppAlert)
			return RouteAlert(false, focusAssist, ownFocusAssist, sessionLocked, fullscreen, !fullscreen,
				fullscreen, fullScreenEnabled, false) == NotificationDelivery.Show;
		return true;
	}
}
