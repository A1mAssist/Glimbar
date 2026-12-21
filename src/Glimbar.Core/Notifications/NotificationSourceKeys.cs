using System;
using System.Globalization;

namespace Glimbar.Core.Notifications;

public static class NotificationSourceKeys
{
	public const string SystemPrefix = "win|";

	public const string AppAlertPrefix = "flash|";

	public static string ForSystem(uint id, long creationTimeUtcTicks, string appUserModelId) =>
		SystemPrefix + (appUserModelId ?? "").Trim() + "|" + id.ToString(CultureInfo.InvariantCulture) + "|" + creationTimeUtcTicks.ToString(CultureInfo.InvariantCulture);

	public static string ForAppAlert(string identity, uint sequence) =>
		AppAlertPrefix + NormalizeIdentity(identity) + "|" + sequence.ToString(CultureInfo.InvariantCulture);

	// Groups by the app the reader would recognise: the AUMID, then the source key prefix, then the old display name.
	public static string GroupKey(string? sourceKey, string? appUserModelId, string? appName, string? title)
	{
		string aumid = (appUserModelId ?? "").Trim();
		if (aumid.Length > 0)
			return "app:" + aumid.ToLowerInvariant();
		string key = (sourceKey ?? "").Trim();
		if (key.Length > 0)
		{
			string prefix = GroupPrefix(key);
			if (prefix.Length > 0)
				return "src:" + prefix.ToLowerInvariant();
		}
		string app = (appName ?? "").Trim();
		return app.Length > 0 ? app : (title ?? "").Trim();
	}

	public static string GroupPrefix(string sourceKey)
	{
		int first = sourceKey.IndexOf('|');
		if (first < 0)
			return sourceKey;
		int second = sourceKey.IndexOf('|', first + 1);
		return second < 0 ? sourceKey : sourceKey[..second];
	}

	public static string NormalizeIdentity(string? identity)
	{
		string value = (identity ?? "").Trim().ToLowerInvariant();
		int separator = value.IndexOf('|');
		return separator < 0 ? value : value[..separator];
	}
}
