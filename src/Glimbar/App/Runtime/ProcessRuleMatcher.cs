using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App.Runtime;

internal static class ProcessRuleMatcher
{
	internal static AppRuleTarget ForegroundTarget(ForegroundWindowWatcher watcher, string monitor) => new(
		watcher.ForegroundProcessName, watcher.ForegroundExecutablePath, watcher.ForegroundPublisher,
		watcher.ForegroundWindowClass, monitor);

	internal static RuleBehaviour? Resolve(AppRuleSet rules, ForegroundWindowWatcher watcher, string? monitorId = null)
	{
		string monitor = monitorId ?? "";
		var active = ForegroundTarget(watcher, monitor);
		var fallback = new AppRuleTarget(
			watcher.OccludingProcessName, watcher.OccludingExecutablePath, watcher.OccludingPublisher,
			watcher.OccludingWindowClass, monitor);
		return rules.LookupForScreen(new ScreenApps(watcher.ForegroundProcessName,
			!watcher.IsForegroundDesktopOrOnAnotherMonitor(), watcher.ForegroundIsGame, watcher.OccludingProcessName),
			active, fallback);
	}

	internal static RuleBehaviour? Resolve(ProcessRuleSet rules, ForegroundWindowWatcher watcher)
	{
		return rules.LookupForScreen(new ScreenApps(watcher.ForegroundProcessName, !watcher.IsForegroundDesktopOrOnAnotherMonitor(), watcher.ForegroundIsGame, watcher.OccludingProcessName));
	}

	internal static bool ShouldHide(RuleBehaviour? rule, ForegroundWindowWatcher watcher)
	{
		if (rule != RuleBehaviour.Game)
		{
			if (!rule.HasValue)
				return watcher.ForegroundIsGame;
			return false;
		}
		return true;
	}
}
