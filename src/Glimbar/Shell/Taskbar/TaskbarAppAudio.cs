using System;
using System.Collections.Generic;
using System.IO;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services.Integrations;

namespace Glimbar.Shell.Taskbar;

internal readonly record struct TaskbarAppAudio(int Id, bool Muted)
{
	internal static IReadOnlyDictionary<string, TaskbarAppAudio>? Match(IReadOnlyList<AppVolume> apps,
		IReadOnlyDictionary<string, RunningApp> running, IReadOnlyDictionary<string, string> aliases)
	{
		if (apps.Count == 0) return null;
		const string prefix = @"shell:AppsFolder\";
		var owners = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		var identities = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		foreach (var (key, app) in running)
		{
			string slot = aliases.GetValueOrDefault(key, key);
			string identity = app.Program.Length == 0 ? key : app.Program;
			if (identity.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) identity = identity[prefix.Length..];
			if (!Path.IsPathFullyQualified(identity) && !identity.Contains('!')) continue;
			// Do not guess between profiles, PWAs sharing a host, or pins grouping unrelated programs.
			if (TrayAppResolver.IsChromiumWebAppId(key) || TrayAppResolver.IsChromiumWebAppId(slot) ||
				(owners.TryGetValue(identity, out var owner) && !slot.Equals(owner, StringComparison.OrdinalIgnoreCase)))
				owners[identity] = null;
			else owners[identity] = slot;
			identities[slot] = identities.TryGetValue(slot, out var old) && !identity.Equals(old, StringComparison.OrdinalIgnoreCase)
				? null : identity;
		}
		Dictionary<string, TaskbarAppAudio>? badges = null;
		foreach (var app in apps)
		{
			if (owners.GetValueOrDefault(app.Identity) is not { } slot || identities[slot] == null) continue;
			(badges ??= new(StringComparer.OrdinalIgnoreCase))[slot] = new(app.Id, app.Volume.Muted);
		}
		return badges;
	}
}
