using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void WarmUpInstalledAppIconsFromKeptPins() => _windowIconService.WarmUpInstalledAppIconsFromKeptPins();
	internal static void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps) => _windowIconService.PrewarmInstalledAppIcons(apps);
}
