using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Settings;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services.Integrations;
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
			LaunchpadItems = [folder, .. Enumerable.Range(1, 150).Select(i => $"app{i}.lnk")],
			LaunchApps = ["", "pinned.lnk", "", "", "", ""]
		};
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(loaded);
		Assert.True(loaded.LaunchpadOnTaskbar);
		Assert.Equal(settings.LaunchpadItems, loaded.LaunchpadItems);
		Assert.Equal(settings.LaunchApps, loaded.LaunchApps);
	}
}
