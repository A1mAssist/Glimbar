using System;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ShowRunningAppPicker(Action<string> onSelected) =>
		_applicationPickerService.ShowRunningAppPicker(onSelected);

	internal static string GetRunningAppName(string appId) => _runningAppService.GetRunningAppName(appId);
}
