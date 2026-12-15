using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Displays;

namespace Glimbar.Core.UiSupport;

public record struct BrightnessTarget(BrightnessWay Way, string? Screen)
{
	public static readonly BrightnessTarget None = new BrightnessTarget(BrightnessWay.None, null);

	public static BrightnessTarget Resolve(string? monitorName, bool hasPanel, string? panelName, IReadOnlyCollection<string> monitorScreens)
	{
		if (string.IsNullOrEmpty(monitorName))
		{
			if (hasPanel)
			{
				return new BrightnessTarget(BrightnessWay.Panel, panelName);
			}
			if (monitorScreens.Count <= 0)
			{
				return None;
			}
			return new BrightnessTarget(BrightnessWay.Monitor, monitorScreens.First());
		}
		if (hasPanel && IsSameMonitor(monitorName, panelName))
		{
			return new BrightnessTarget(BrightnessWay.Panel, panelName);
		}
		string? matchedScreen = monitorScreens.FirstOrDefault((string candidate) => IsSameMonitor(candidate, monitorName));
		if (matchedScreen != null)
		{
			return new BrightnessTarget(BrightnessWay.Monitor, matchedScreen);
		}
		if (hasPanel && panelName == null)
		{
			return new BrightnessTarget(BrightnessWay.Panel, null);
		}
		return None;
	}

	private static bool IsSameMonitor(string? monitorName, string? candidate)
	{
		if (monitorName != null && candidate != null)
		{
			return string.Equals(monitorName, candidate, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}
}
