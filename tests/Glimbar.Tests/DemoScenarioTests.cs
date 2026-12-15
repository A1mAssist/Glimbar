using Glimbar.App;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;

namespace Glimbar.Tests;

public sealed class DemoScenarioTests
{
	[Theory]
	[InlineData("shelf", CardPanel.Shelf)]
	[InlineData("phone", CardPanel.Shelf)]
	[InlineData("devices", CardPanel.Call)]
	[InlineData("camera", CardPanel.Call)]
	[InlineData("call", CardPanel.Call)]
	[InlineData("timer", CardPanel.Widgets)]
	[InlineData("widgets", CardPanel.Widgets)]
	[InlineData("agents", CardPanel.Agents)]
	[InlineData("launcher", CardPanel.Launcher)]
	[InlineData("controls", CardPanel.Controls)]
	[InlineData("clipboard", CardPanel.Clipboard)]
	[InlineData("notifications", CardPanel.Notifications)]
	[InlineData("web", CardPanel.Web)]
	[InlineData("tiles", CardPanel.Tiles)]
	public void CardDemosOpenTheirStartingPanel(string mode, CardPanel expected)
	{
		Assert.Equal(expected, IslandController.GetDemoCardPanel(mode));
	}

	[Theory]
	[InlineData("volume", HudKind.Volume)]
	[InlineData("brightness", HudKind.Brightness)]
	[InlineData("charging", HudKind.Charging)]
	[InlineData("unplugged", HudKind.Unplugged)]
	[InlineData("device", HudKind.DeviceConnected)]
	[InlineData("notification", HudKind.Notification)]
	[InlineData("welcome", HudKind.Welcome)]
	[InlineData("", HudKind.LowBattery)]
	[InlineData("Volume", HudKind.LowBattery)]
	[InlineData("Widgets", HudKind.LowBattery)]
	[InlineData("unknown", HudKind.LowBattery)]
	public void SingleHudDemosUseExactNamesAndFallBackToLowBattery(string mode, HudKind expected)
	{
		Assert.Null(IslandController.GetDemoCardPanel(mode));
		Assert.Equal(expected, IslandController.GetDemoHudKind(mode));
	}

	[Fact]
	public void HudTourHonorsTheInitialPauseAndTheGapAfterEachPopup()
	{
		int timeMs = IslandController.DemoHudTour.InitialDelayMs;
		var shown = new List<(int At, HudKind Kind, float Seconds, string Text)>();
		var tour = new IslandController.DemoHudTour((kind, seconds, text) => shown.Add((timeMs, kind, seconds, text)));
		foreach (int expectedDelay in new[] { 2500, 3100, 3100, 3900 })
		{
			Assert.Equal(expectedDelay, tour.ShowNext());
			timeMs += expectedDelay;
		}
		Assert.Null(tour.ShowNext());
		Assert.Equal([
			(8000, HudKind.Volume, 1.6f, ""),
			(10500, HudKind.Charging, 2.2f, ""),
			(13600, HudKind.DeviceConnected, 2.2f, ""),
			(16700, HudKind.Notification, 3f, "")
		], shown);
	}

	[Theory]
	[InlineData("settings", null, null, null, 1500)]
	[InlineData("settings", "", null, null, 1500)]
	[InlineData("settings", " ", " ", " ", 1500)]
	[InlineData("settings", "Look", "Look", "Look", 1500)]
	[InlineData("settings@Look", "Ignored", null, null, 1500)]
	[InlineData("settings@@", null, "", "", 1500)]
	[InlineData("settings@A_B@C_D", "Ignored", "A_B", "C D", 1500)]
	[InlineData("settings@A@B@3@extra", null, "A", "B", 3000)]
	[InlineData("settings@A@B@bad", null, "A", "B", 1500)]
	[InlineData("settings@A@B@0", null, "A", "B", 0)]
	[InlineData("settings@A@B@-1", null, "A", "B", -1000)]
	public void SettingsTargetsKeepTheirOwnPageAndSecondsRules(string mode, string? environmentPage,
		string? page, string? section, int delayMs)
	{
		var parsed = IslandController.ParseDemoSettings(mode, environmentPage);
		Assert.Equal(page, parsed.Target?.Page);
		Assert.Equal(section, parsed.Target?.Section);
		Assert.Equal(delayMs, parsed.DelayMs);
	}

	[Theory]
	[InlineData(null, 2000)]
	[InlineData("invalid", 2000)]
	[InlineData("0", 2000)]
	[InlineData("-1", 2000)]
	[InlineData("375", 375)]
	public void OnlyPositiveCardDelaysShiftTheExplicitTabSwitch(string? delay, int expected)
	{
		Assert.Equal(expected, IslandController.GetDemoCardDelayMs(delay));
		var switches = IslandController.GetDemoTabSwitches("widgets", key => key switch
		{
			"GLIMBAR_DEMO_TAB_TO" => "wEb",
			"GLIMBAR_DEMO_DELAY_MS" => delay,
			"GLIMBAR_DEMO_TAB_CYCLE" => "1",
			_ => throw new ArgumentException(key)
		});
		Assert.Equal([(expected + 2500, CardPanel.Web), (4500, CardPanel.Clipboard), (6500, CardPanel.Widgets)], switches);
	}

	[Fact]
	public void WidgetCycleDoesNotRequireAnExplicitTarget()
	{
		var switches = IslandController.GetDemoTabSwitches("widgets", key =>
			key == "GLIMBAR_DEMO_TAB_CYCLE" ? "1" : null);
		Assert.Equal([(4500, CardPanel.Clipboard), (6500, CardPanel.Widgets)], switches);
	}

	[Fact]
	public void TimerUsesTheWidgetsPanelButOnlySchedulesTheExplicitTarget()
	{
		var switches = IslandController.GetDemoTabSwitches("timer", key => key switch
		{
			"GLIMBAR_DEMO_TAB_TO" => "sHElf",
			"GLIMBAR_DEMO_DELAY_MS" => "6000",
			"GLIMBAR_DEMO_TAB_CYCLE" => "1",
			_ => throw new ArgumentException(key)
		});
		Assert.Equal((8500, CardPanel.Shelf), Assert.Single(switches));
	}

	[Theory]
	[InlineData("timer", "1")]
	[InlineData("phone", "1")]
	[InlineData("widgets", "true")]
	[InlineData("widgets", null)]
	public void InvalidTabAndInactiveWidgetCycleProduceNoSwitches(string mode, string? cycle)
	{
		Assert.Empty(IslandController.GetDemoTabSwitches(mode, key => key == "GLIMBAR_DEMO_TAB_TO" ? "invalid" : cycle));
	}

	[Fact]
	public void WidgetSamplesPreserveExistingTasksAndUntrimmedWidgetNames()
	{
		var original = new AppSettings { Todos = [new TodoItem("old", "Keep me", true)] };
		var settings = IslandController.WithDemoWidgets(original, "Clock,, Battery");
		Assert.Equal(["Clock", "", " Battery"], settings.ChosenWidgets);
		Assert.Same(original.Todos, settings.Todos);
		Assert.True(Assert.Single(settings.Todos).Done);
		Assert.Null(original.ChosenWidgets);
	}

	[Fact]
	public void WidgetSamplesSeedThreeOpenTasksOnlyWhenTheListIsEmpty()
	{
		var original = new AppSettings();
		var settings = IslandController.WithDemoWidgets(original, "Todos");
		Assert.Equal(["Send the invoice", "Book the dentist", "Water the plants"], settings.Todos.Select(todo => todo.Text));
		Assert.All(settings.Todos, todo => Assert.False(todo.Done));
		Assert.Empty(original.Todos);
	}
}
