using Glimbar.App;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.Tests;

public sealed class IslandSettingsTests
{
	[Fact]
	public void PanelEditsPreserveSelectionAndRestoreUserPreferencesAfterDemo()
	{
		var panel = new CardPanelController(new IslandMetrics()) { LastPanel = CardPanel.Widgets };
		var settings = new AppSettings
		{
			OpenOn = "main",
			NotificationsPanel = false,
			AgentsEnabled = false,
			ShelfEnabled = false,
			ChatTwitch = " ",
			ChatYouTube = "",
			ClipboardEnabled = true
		};

		IslandController.ApplyPanelAvailability(panel, settings, demoAgents: true);
		Assert.True(panel.AgentsEnabled);
		Assert.False(panel.NotificationsEnabled);
		Assert.False(panel.ShelfEnabled);
		Assert.False(panel.ChatEnabled);
		Assert.True(panel.ClipboardEnabled);
		Assert.False(panel.OpenLastPanel);
		Assert.Equal(CardPanel.Widgets, panel.LastPanel);

		IslandController.ApplyPanelAvailability(panel, settings with
		{
			OpenOn = "last",
			NotificationsPanel = true,
			ShelfEnabled = true,
			ChatYouTube = "demo",
			ClipboardEnabled = false
		}, demoAgents: false);
		Assert.False(panel.AgentsEnabled);
		Assert.True(panel.NotificationsEnabled);
		Assert.True(panel.ShelfEnabled);
		Assert.True(panel.ChatEnabled);
		Assert.False(panel.ClipboardEnabled);
		Assert.True(panel.OpenLastPanel);
		Assert.Equal(CardPanel.Widgets, panel.LastPanel);
	}

	[Fact]
	public void ChangingNotificationTimeDoesNotRebuildTheWindowButMonitorAndTaskbarChangesDo()
	{
		var original = new AppSettings();
		Assert.False(IslandController.RequiresLayoutRebuild(original with { NotificationSeconds = 8 }, original));
		Assert.True(IslandController.RequiresLayoutRebuild(original with { AllMonitors = !original.AllMonitors }, original));
		Assert.True(IslandController.RequiresLayoutRebuild(original with { CustomTaskbar = !original.CustomTaskbar }, original));
	}
}
