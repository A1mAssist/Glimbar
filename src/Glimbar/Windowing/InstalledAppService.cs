using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal sealed class InstalledAppService
{
	private IReadOnlyList<InstalledApp>? _installedApps;

	internal IReadOnlyList<InstalledApp>? InstalledApps => _installedApps;

	internal void SetInstalledApps(IReadOnlyList<InstalledApp> apps) => _installedApps = apps;

	internal void Clear() => _installedApps = null;
}
