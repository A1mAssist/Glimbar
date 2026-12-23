using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Settings;
using Glimbar.Core.Input;
using Glimbar.Services.Integrations;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskViewSettingsTests
{
	[Fact]
	public void LegacySettingsKeepTheirShortcutsAndOptInToNeitherFeature()
	{
		var settings = AppSettings.ParseStoredJson("""
			{ "CustomTaskbar": true, "AltTabAnimation": true, "Hotkeys": [{ "Action": "launchpad", "Gesture": "Ctrl+Shift+L" }] }
			""");
		Assert.NotNull(settings);
		Assert.False(settings.TaskViewEnabled);
		Assert.False(settings.TouchpadGestures);
		Assert.Equal(TouchpadAction.Overview, settings.GestureAction(3, TouchpadDirection.Up));
		Assert.Single(IslandActionCatalog.HotkeyActions, action => action.Key == IslandActionCatalog.TaskView);
		Assert.Empty(Assert.Single(settings.Hotkeys, key => key.Action == IslandActionCatalog.TaskView).Gesture);
		Assert.Equal("Ctrl+Shift+L", Assert.Single(settings.Hotkeys, key => key.Action == IslandActionCatalog.Launchpad).Gesture);
	}

	[Theory]
	[InlineData("Ctrl+Alt+V", "Ctrl+Alt+V")]
	[InlineData("Windows + Tab", "")]
	[InlineData("Win+Shift+Tab", "Win+Shift+Tab")]
	public void SeparateShortcutWorksWithBothSwitchesOffButCannotClaimWinTab(string shortcut, string expected)
	{
		var settings = AppSettings.ParseStoredJson($$"""
			{ "LaunchpadEnabled": false, "Hotkeys": [{ "Action": "task-view", "Gesture": "{{shortcut}}" }] }
			""");
		Assert.NotNull(settings);
		var keys = SettingsPreferencesCoordinator.ActiveHotkeys(settings);
		Assert.Equal(expected, Assert.Single(keys, key => key.Action == IslandActionCatalog.TaskView).Gesture);
	}

	[Theory]
	[InlineData(3, TouchpadAction.SwitchWindows, TouchpadAction.Search)]
	[InlineData(4, TouchpadAction.SwitchDesktops, TouchpadAction.Notifications)]
	public void DefaultGesturesAreIndependentOfWinTab(int fingers, TouchpadAction horizontal, TouchpadAction tap)
	{
		var settings = new AppSettings { TouchpadGestures = true };
		Assert.False(settings.TaskViewEnabled);
		Assert.Equal(TouchpadAction.Overview, settings.GestureAction(fingers, TouchpadDirection.Up));
		Assert.Equal(TouchpadAction.ShowDesktop, settings.GestureAction(fingers, TouchpadDirection.Down));
		Assert.Equal(horizontal, settings.GestureAction(fingers, TouchpadDirection.Left));
		Assert.Equal(horizontal, settings.GestureAction(fingers, TouchpadDirection.Right));
		Assert.Equal(tap, settings.GestureAction(fingers, TouchpadDirection.Tap));
	}

	[Fact]
	public void ChangesRoundTripWithoutMutatingPreviousSettingsOrResettingOtherGestures()
	{
		var original = new AppSettings { TaskViewEnabled = true, TouchpadGestures = true };
		var updated = original.WithGestureAction(3, TouchpadDirection.Left, TouchpadAction.Launchpad)
			.WithGestureAction(4, TouchpadDirection.Left, TouchpadAction.None)
			.WithGestureAction(4, TouchpadDirection.Right, TouchpadAction.SwitchWindows)
			.WithGestureAction(3, TouchpadDirection.Tap, TouchpadAction.Overview);
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(updated, AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(loaded);
		Assert.True(loaded.TaskViewEnabled);
		Assert.True(loaded.TouchpadGestures);
		Assert.False(loaded.CustomTaskbar);
		Assert.False(loaded.AltTabAnimation);
		Assert.Equal(TouchpadAction.SwitchWindows, original.GestureAction(3, TouchpadDirection.Left));
		Assert.Equal(TouchpadAction.Launchpad, loaded.GestureAction(3, TouchpadDirection.Left));
		Assert.Equal(TouchpadAction.SwitchWindows, loaded.GestureAction(3, TouchpadDirection.Right));
		Assert.Equal(TouchpadAction.None, loaded.GestureAction(4, TouchpadDirection.Left));
		Assert.Equal(TouchpadAction.SwitchWindows, loaded.GestureAction(4, TouchpadDirection.Right));
		Assert.Equal(TouchpadAction.Overview, loaded.GestureAction(3, TouchpadDirection.Tap));
	}

	[Fact]
	public void InvalidValuesFallBackIndividuallyWithoutLosingOtherPreferences()
	{
		var settings = AppSettings.ParseStoredJson("""
			{ "TaskViewEnabled": "yes", "TouchpadGestures": null, "LaunchpadItems": ["mail.lnk"],
			  "TouchpadActions": { "3Up": "SwitchWindows", "3Down": "Unknown", "3Left": "ShowDesktop", "4Tap": "SwitchDesktops",
			                       "4Up": 99, "4Down": null, "4Left": "0", "5Tap": "Search" } }
			""");
		Assert.NotNull(settings);
		Assert.False(settings.TaskViewEnabled);
		Assert.False(settings.TouchpadGestures);
		Assert.Equal("mail.lnk", Assert.Single(settings.LaunchpadItems));
		Assert.Equal(TouchpadAction.Overview, settings.GestureAction(3, TouchpadDirection.Up));
		Assert.Equal(TouchpadAction.ShowDesktop, settings.GestureAction(3, TouchpadDirection.Down));
		Assert.Equal(TouchpadAction.ShowDesktop, settings.GestureAction(3, TouchpadDirection.Left));
		Assert.Equal(TouchpadAction.Overview, settings.GestureAction(4, TouchpadDirection.Up));
		Assert.Equal(TouchpadAction.ShowDesktop, settings.GestureAction(4, TouchpadDirection.Down));
		Assert.Equal(TouchpadAction.SwitchDesktops, settings.GestureAction(4, TouchpadDirection.Left));
		Assert.Equal(TouchpadAction.Notifications, settings.GestureAction(4, TouchpadDirection.Tap));
		Assert.Equal(TouchpadAction.None, settings.GestureAction(5, TouchpadDirection.Tap));
		Assert.Same(settings, settings.WithGestureAction(4, TouchpadDirection.Down, TouchpadAction.SwitchWindows));
	}
}
