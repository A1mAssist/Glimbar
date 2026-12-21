using System;
using System.Collections.Generic;

namespace Glimbar.Core.Notifications;

public sealed record SystemNotificationApp(string AppUserModelId, string DisplayName);

public static class SystemNotificationApps
{
	public static bool IsBlocked(IReadOnlyCollection<string>? blockedApps, string? appUserModelId)
	{
		if (blockedApps is null || blockedApps.Count == 0 || string.IsNullOrWhiteSpace(appUserModelId))
			return false;
		string target = appUserModelId.Trim();
		foreach (string entry in blockedApps)
			if (!string.IsNullOrWhiteSpace(entry) && string.Equals(entry.Trim(), target, StringComparison.OrdinalIgnoreCase))
				return true;
		return false;
	}

	public static IReadOnlyList<string> SetBlocked(IReadOnlyList<string>? blockedApps, string appUserModelId, bool blocked)
	{
		string target = (appUserModelId ?? "").Trim();
		var result = new List<string>();
		bool present = false;
		if (blockedApps is not null)
		{
			foreach (string entry in blockedApps)
			{
				string value = (entry ?? "").Trim();
				if (value.Length == 0)
					continue;
				if (string.Equals(value, target, StringComparison.OrdinalIgnoreCase))
				{
					present = true;
					if (blocked)
						result.Add(value);
					continue;
				}
				result.Add(value);
			}
		}
		if (blocked && !present && target.Length > 0)
			result.Add(target);
		return result;
	}

	public static IReadOnlyList<SystemNotificationApp> Merge(IReadOnlyList<SystemNotificationApp>? discovered, IReadOnlyList<string>? blockedApps)
	{
		var apps = new List<SystemNotificationApp>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (discovered is not null)
		{
			foreach (SystemNotificationApp app in discovered)
			{
				string id = (app.AppUserModelId ?? "").Trim();
				if (id.Length == 0 || !seen.Add(id))
					continue;
				string name = (app.DisplayName ?? "").Trim();
				apps.Add(new SystemNotificationApp(id, name.Length > 0 ? name : id));
			}
		}
		if (blockedApps is not null)
		{
			foreach (string entry in blockedApps)
			{
				string id = (entry ?? "").Trim();
				if (id.Length == 0 || !seen.Add(id))
					continue;
				apps.Add(new SystemNotificationApp(id, id));
			}
		}
		apps.Sort((left, right) =>
		{
			int byName = string.Compare(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
			return byName != 0 ? byName : string.Compare(left.AppUserModelId, right.AppUserModelId, StringComparison.OrdinalIgnoreCase);
		});
		return apps;
	}
}
