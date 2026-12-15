using System;

namespace Glimbar.Core.Security;

public static class GameWindowPredicate
{
	public static bool IsGameWindow(WindowFacts facts)
	{
		if (facts.Visible && !facts.Cloaked && !string.IsNullOrWhiteSpace(facts.Title))
		{
			if (!facts.AppWindow)
			{
				if (!facts.ToolWindow && !facts.HasOwner)
				{
					return !facts.NoActivate;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	public static int ClampIndex(int index, int count)
	{
		if (count > 0)
		{
			return Math.Min(index, count - 1);
		}
		return -1;
	}
}
