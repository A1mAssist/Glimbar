using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Security;

public static class ScreenVisibilityRule
{
	public static bool NeedsHideOnOtherScreens(bool isPrimaryVisible, IEnumerable<AltTabScreen> screens)
	{
		// A visible island can be over a background game while a smaller app owns the keyboard.
		return !isPrimaryVisible && !screens.Any(screen => screen.Game && screen.Active);
	}
}
