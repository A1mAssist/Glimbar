using Glimbar.Core.Rules;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App.Runtime;

internal static class ProcessRuleMatcher
{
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
