using Glimbar.Services.Integrations;

namespace Glimbar.Tests;

public sealed class IslandActionCatalogTests
{
	[Fact]
	public void HotkeyActions_AreUniqueAndUseThePublicActionConstants()
	{
		var keys = IslandActionCatalog.HotkeyActions.Select(action => action.Key).ToArray();

		Assert.Equal(20, keys.Length);
		Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
		Assert.Contains(IslandActionCatalog.ToggleCard, keys);
		Assert.Contains(IslandActionCatalog.PlayPause, keys);
		Assert.Contains(IslandActionCatalog.LaunchSlot6, keys);
	}
}
