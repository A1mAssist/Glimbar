using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Settings;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class LaunchpadSettingsTests
{
	private static string Shortcut(AppSettings settings) => Assert.Single(
		SettingsPreferencesCoordinator.ActiveHotkeys(settings), key => key.Action == IslandActionCatalog.Launchpad).Gesture;

	[Fact]
	public void DefaultShortcutDoesNotRequireTheIslandLauncherOrTaskbar()
	{
		var settings = new AppSettings { LauncherPanel = false, CustomTaskbar = false };
		Assert.False(settings.LaunchpadOnTaskbar);
		Assert.False(settings.LaunchpadOnDock);
		Assert.Equal("Ctrl+Alt+Space", Shortcut(settings));
		Assert.Single(IslandActionCatalog.HotkeyActions, action => action.Key == IslandActionCatalog.Launchpad);
	}

	[Theory]
	[InlineData("Ctrl+Alt+K", "Ctrl+Alt+Space")]
	[InlineData("Alt + Control + space", "")]
	public void MigrationNeverTakesAnotherActionsShortcut(string existing, string expected)
	{
		var settings = AppSettings.ParseStoredJson($$"""
			{ "Hotkeys": [{ "Action": "toggle-card", "Gesture": "{{existing}}" }] }
			""");
		Assert.NotNull(settings);
		Assert.Equal(expected, Shortcut(settings));
		Assert.Equal(existing, Assert.Single(settings.Hotkeys, key => key.Action == IslandActionCatalog.ToggleCard).Gesture);
	}

	[Theory]
	[InlineData("Ctrl+Shift+Space")]
	[InlineData("")]
	public void DisablingReleasesButPreservesCustomOrClearedShortcuts(string shortcut)
	{
		var settings = AppSettings.ParseStoredJson($$"""
			{ "LaunchpadEnabled": false, "Hotkeys": [{ "Action": "launchpad", "Gesture": "{{shortcut}}" }] }
			""");
		Assert.NotNull(settings);
		Assert.Empty(Shortcut(settings));
		Assert.Equal(shortcut, Shortcut(settings with { LaunchpadEnabled = true }));
	}

	[Fact]
	public void RoundTripPreservesFolderAndPageOrderIndependentlyOfLauncherSlots()
	{
		var folder = new StartFolder("工具", ["editor.lnk", "console.lnk"]).EncodeEntry();
		var settings = new AppSettings
		{
			LaunchpadOnTaskbar = true,
			LaunchpadOnDock = true,
			LaunchpadItems = [folder, .. Enumerable.Range(1, 150).Select(i => $"app{i}.lnk")],
			LaunchApps = ["", "pinned.lnk", "", "", "", ""]
		};
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(loaded);
		Assert.True(loaded.LaunchpadOnTaskbar);
		Assert.True(loaded.LaunchpadOnDock);
		Assert.False((loaded with { LaunchpadEnabled = false, MacMenuBar = true }).ShowLaunchpadButton);
		Assert.Equal(settings.LaunchpadItems, loaded.LaunchpadItems);
		Assert.Equal(settings.LaunchApps, loaded.LaunchApps);
	}

	[Fact]
	public void IconSizeDefaultsForLegacySettingsClampsAndRoundTrips()
	{
		var legacy = AppSettings.ParseStoredJson("{}");
		Assert.NotNull(legacy);
		Assert.Equal(100, legacy.LaunchpadIconSize);
		Assert.Equal(AppSettings.MinLaunchpadIconSize, AppSettings.ParseStoredJson("""{ "LaunchpadIconSize": 10 }""")!.LaunchpadIconSize);
		Assert.Equal(AppSettings.MaxLaunchpadIconSize, AppSettings.ParseStoredJson("""{ "LaunchpadIconSize": 200 }""")!.LaunchpadIconSize);
		var settings = new AppSettings { LaunchpadIconSize = 115 };
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(loaded);
		Assert.Equal(115, loaded.LaunchpadIconSize);
	}

	[Theory]
	[InlineData(195.0, 195.0, 1.0, 70.0, 16.0)]
	[InlineData(195.0, 195.0, 0.7, 49.0, 13.0)]
	[InlineData(195.0, 195.0, 1.3, 91.0, 18.0)]
	[InlineData(176.0, 131.0, 1.0, 47.0, 13.0)]
	public void TileMetricsKeepLabelsProportionalToSmallerAppleLikeIcons(
		double cellWidth, double cellHeight, double scale, double icon, double label)
	{
		double actualIcon = LaunchpadWindow.TileIconSize(cellWidth, cellHeight, scale);
		Assert.Equal(icon, actualIcon);
		Assert.Equal(label, LaunchpadWindow.TileLabelSize(actualIcon));
	}
}
