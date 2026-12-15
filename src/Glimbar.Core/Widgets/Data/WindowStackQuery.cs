using System;

namespace Glimbar.Core.Widgets.Data;

public static class WindowStackQuery
{
	public static bool IsTopmost(nint window, ReadOnlySpan<nint> stack, Func<nint, nint, bool> liesUnder)
	{
		if (stack.IsEmpty)
		{
			return false;
		}
		nint previous = 0;
		foreach (nint candidate in stack)
		{
			if (candidate == window || candidate == 0)
			{
				return false;
			}
			if (candidate != previous && liesUnder(window, candidate))
			{
				return false;
			}
			previous = candidate;
		}
		return true;
	}
}
