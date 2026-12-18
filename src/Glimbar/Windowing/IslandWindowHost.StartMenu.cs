using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static bool IsStartMenuOpen => _startMenuService.IsOpen;

	internal static AppLauncherService AppLauncher => _startMenuService.AppLauncher;

	internal static void PrewarmStartMenu(AppSettings settings) => _startMenuService.Prewarm(settings);

	internal static void ToggleStartMenu(AppSettings settings, StartAnchor anchor, StartActions actions, OpenTiming openTiming) =>
		_startMenuService.Toggle(settings, anchor, actions, openTiming);
}
