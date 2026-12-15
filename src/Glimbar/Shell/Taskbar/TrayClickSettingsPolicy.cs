using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal static class TrayClickSettingsPolicy
{
	internal static bool CanPersist(uint callbackMessage, string? iconPath, Guid iconId)
	{
		return TrayIconCache.IsValidCallbackMessage(callbackMessage)
			&& (TaskbarAppKeyParser.LooksLikeProgramPath(iconPath) || iconId != Guid.Empty);
	}

	internal static List<KeyValuePair<string, TrayClick>> ReplaceIconEntry(
		IReadOnlyDictionary<string, TrayClick> settingsByIconKey,
		string iconKey,
		TrayClick clickBehavior)
	{
		return settingsByIconKey
			.Where(entry => !entry.Key.Equals(iconKey, StringComparison.OrdinalIgnoreCase))
			.Append(KeyValuePair.Create(iconKey, clickBehavior))
			.ToList();
	}
}
