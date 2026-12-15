using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.UiSupport;

public sealed class ScreenLayoutCache
{
	private ScreenFacts[]? _screens;

	public void Capture(IReadOnlyList<ScreenFacts> screens) => _screens = screens.ToArray();

	public void Invalidate() => _screens = null;

	// Monitor enumeration can change order without changing the desktop layout.
	public bool IsUnchanged(IReadOnlyList<ScreenFacts> screens) =>
		_screens is { Length: > 0 } cached && cached.Length == screens.Count && screens.All(cached.Contains);
}
