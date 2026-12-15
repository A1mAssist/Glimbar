using System.Reflection;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.Tests;

public sealed class IslandServiceTests
{
	[Fact]
	public void IdleFaceRefreshTracksDisplayedClockDateAndPowerChanges()
	{
		const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
		var controller = (IslandController)RuntimeHelpers.GetUninitializedObject(typeof(IslandController));
		var settings = new AppSettings { IdleShows = "date", ShowPrivacyIndicator = false };
		typeof(IslandController).GetField("_settings", flags)!.SetValue(controller, settings);
		var read = typeof(IslandController).GetMethod("ReadIdleFace", flags)!;
		object? At(DateTimeOffset time) => read.Invoke(controller, [0d, time]);
		var now = new DateTimeOffset(2026, 12, 14, 23, 58, 0, TimeSpan.FromHours(8));
		Assert.Equal(At(now), At(now.AddMinutes(1)));
		Assert.NotEqual(At(now), At(now.AddMinutes(2)));
		settings.IdleShows = "time";
		Assert.NotEqual(At(now), At(now.AddMinutes(1)));
		var power = (PowerStatusMonitor)RuntimeHelpers.GetUninitializedObject(typeof(PowerStatusMonitor));
		typeof(IslandController).GetField("_powerStatusMonitor", flags)!.SetValue(controller, power);
		var snapshot = typeof(PowerStatusMonitor).GetProperty(nameof(power.Snapshot))!;
		settings.IdleShows = "battery";
		Assert.NotEqual(At(now), At(now.AddMinutes(1))); // Without a battery the clock is shown.
		snapshot.SetValue(power, new PowerSnapshot(true, 65, false, false));
		var discharging = At(now);
		Assert.Equal(discharging, At(now.AddMinutes(1)));
		snapshot.SetValue(power, new PowerSnapshot(true, 64, false, false));
		Assert.NotEqual(discharging, At(now));
		snapshot.SetValue(power, new PowerSnapshot(true, 65, true, true));
		Assert.NotEqual(discharging, At(now));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void FailedShelfCallbackRestoresThePreviousSuppressionState(bool alreadySuppressed)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		var controller = (IslandController)RuntimeHelpers.GetUninitializedObject(typeof(IslandController));
		var path = typeof(IslandServiceTests).Assembly.Location;
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (alreadySuppressed) paths.Add(path);
		using var shelf = new ShelfService();
		shelf.ItemsChanged += () => throw new InvalidOperationException("callback failed");
		typeof(IslandController).GetField("_shelfService", flags)!.SetValue(controller, shelf);
		typeof(IslandController).GetField("_shelfPathsBeingAdded", flags)!.SetValue(controller, paths);
		var add = typeof(IslandController).GetMethod("AddIncomingShelfFile", flags)!.CreateDelegate<Action<string>>(controller);
		var failure = Assert.Throws<InvalidOperationException>(() => add(path));
		Assert.Equal("callback failed", failure.Message);
		Assert.Equal(alreadySuppressed, paths.Contains(path));
	}

	[Fact]
	public void WarmUpPrioritizesMediaAndWidgetsThenEndsWithSampleData()
	{
		var steps = IslandController.PlanCardWarmUp([CardPanel.Call, CardPanel.Widgets, CardPanel.Shelf, CardPanel.Media]);
		Assert.Collection(steps,
			step => Assert.Equal(new IslandController.WarmUpStep(CardPanel.Media, false), step),
			step => Assert.Equal(new IslandController.WarmUpStep(CardPanel.Widgets, false), step),
			step => Assert.Equal(new IslandController.WarmUpStep(CardPanel.Call, false), step),
			step => Assert.Equal(new IslandController.WarmUpStep(CardPanel.Shelf, false), step),
			step => Assert.Equal(new IslandController.WarmUpStep(CardPanel.Widgets, true), step));
	}

	[Fact]
	public void WarmUpSkipsUnavailablePanels()
	{
		Assert.Empty(IslandController.PlanCardWarmUp([]));
		Assert.Equal(new IslandController.WarmUpStep(CardPanel.Shelf, false),
			Assert.Single(IslandController.PlanCardWarmUp([CardPanel.Shelf])));
	}

	[Theory]
	[InlineData("HOME")]
	[InlineData("https://EXAMPLE.org")]
	public void SharedSiteUsesPinnedMetadataForKeyOrUrl(string address)
	{
		var site = new WebSite("home", "Home", "https://example.org", "home.ico");
		Assert.Same(site, IslandController.ResolveSharedSite([new WebTile(site, null, true)], address));
	}

	[Fact]
	public void UnpinnedWebAddressKeepsPathAndQuery()
	{
		const string address = "https://example.org/Music?q=1";
		Assert.Equal(new WebSite("url:" + address, "example.org", address), IslandController.ResolveSharedSite([], address));
	}

	[Theory]
	[InlineData("unlisted")]
	[InlineData("file:///example.txt")]
	[InlineData("mailto:example@example.org")]
	public void OtherUnpinnedAddressesAreIgnored(string address) => Assert.Null(IslandController.ResolveSharedSite([], address));
}
