namespace Glimbar.Core.Notifications;

public enum SystemNotificationAccessStatus
{
	Unavailable,
	Unspecified,
	Allowed,
	Denied
}

public enum SystemNotificationChangeKind
{
	Added,
	Updated,
	Removed
}

public sealed record SystemNotificationRecord(
	uint Id,
	long CreationTimeUtcTicks,
	string AppUserModelId,
	string AppName,
	string Title,
	string Body,
	string PackageFamilyName = "",
	string Program = "")
{
	public string SourceKey => NotificationSourceKeys.ForSystem(Id, CreationTimeUtcTicks, AppUserModelId);
}

public readonly record struct SystemNotificationChange(SystemNotificationChangeKind Kind, SystemNotificationRecord Record, string SourceKey);
