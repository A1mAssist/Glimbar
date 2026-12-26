namespace Glimbar.App;

public sealed partial record AppSettings
{
	public bool WindowsNotificationEvents { get; set; } = true;
	public bool SmartNotificationScreens { get; set; }
	public bool FullscreenNotificationSummary { get; set; }
	public bool NotificationMuteMenu { get; set; } = true;
}
