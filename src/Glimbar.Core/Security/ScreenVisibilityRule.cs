using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Security;

public static class ScreenVisibilityRule
{
	public static bool NeedsHideOnOtherScreens(bool isPrimaryVisible, IEnumerable<AltTabScreen> screens)
	{
		if (!isPrimaryVisible)
		{
			return !screens.Any((AltTabScreen screen) => screen.Game && (!screen.IslandHidden || screen.Active));
		}
		return false;
	}
}
