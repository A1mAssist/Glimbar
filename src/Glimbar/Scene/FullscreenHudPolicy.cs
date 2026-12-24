using Glimbar.Core.Notifications;

namespace Glimbar.Scene;

internal static class FullscreenHudPolicy
{
	public static bool IsDirectFeedback(HudKind kind) => kind is
		HudKind.Volume or HudKind.Brightness or HudKind.MicMuted or HudKind.MicLive or
		HudKind.InputSwitch or HudKind.LockKey or HudKind.LowBattery or HudKind.PeripheralLowBattery;

	public static bool IsAlert(HudKind kind, NotificationSourceKind? source) => kind switch
	{
		HudKind.Notification => source is NotificationSourceKind.System or NotificationSourceKind.AppAlert,
		HudKind.Reminder or HudKind.TimerDone => true,
		_ => false
	};

	public static bool CanOverrideFullscreen(HudKind kind, NotificationSourceKind? source, bool notificationsInFullscreen) =>
		IsDirectFeedback(kind) || (notificationsInFullscreen && IsAlert(kind, source));
}
