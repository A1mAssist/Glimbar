namespace Glimbar.Core.Notifications;

public static class NotificationDeliveryPolicy
{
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
			return !(sessionLocked || (fullscreen && !fullScreenEnabled) || (focusAssist && !ownFocusAssist));
		return true;
	}
}
