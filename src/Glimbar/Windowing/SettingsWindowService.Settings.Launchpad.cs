using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private void BuildLaunchpadSettings()
	{
		var page = GetOrCreatePanel("Launchpad");
		var organize = BuildSettingRow(Labels.OrganizeApps, CreateTextButton("Open Launchpad", () =>
		{
			if (Context.OpenLaunchpad is { } open) RunWhenSettingsVersionAtLeast(open);
		}));
		var shortcut = BuildSettingRow(Labels.LaunchpadShortcut, CreateTextButton("Change shortcut", () =>
		{
			var action = IslandActionCatalog.HotkeyActions.First(item => item.Key == IslandActionCatalog.Launchpad);
			GoToSetting("Keys", GlimbarLocalization.Translate(action.Label));
		}));
		var binding = AddRowNote(shortcut, "", true);
		var taskbar = BuildLaunchpadTaskbarRow();
		var dock = BuildLaunchpadDockRow();
		var taskbarNote = AddRowNote(taskbar, "Turn on the menu bar or Glimbar taskbar to use this.");
		var iconSize = BuildSliderRow(Labels.LaunchpadIconSize, Current.LaunchpadIconSize,
			AppSettings.MinLaunchpadIconSize, AppSettings.MaxLaunchpadIconSize,
			value => Update(current => current with { LaunchpadIconSize = value }), suffix: "%");
		var gestures = BuildSettingRow(Labels.LaunchpadGestures, CreateTextButton("Set up gestures",
			() => GoToSetting("Windowing", GlimbarLocalization.Translate(Labels.TouchpadGestures.Title))));

		void Refresh()
		{
			SetElementEnabled(organize, Latest.LaunchpadEnabled && Context.OpenLaunchpad != null);
			SetElementEnabled(iconSize, Latest.LaunchpadEnabled);
			var gesture = Latest.Hotkeys.FirstOrDefault(key => key.Action == IslandActionCatalog.Launchpad)?.Gesture;
			binding.Text = string.IsNullOrEmpty(gesture) ? GlimbarLocalization.Translate("Not set") : gesture;
			RefreshLaunchpadRows(taskbar, dock);
			taskbarNote.Visibility = Latest.CustomTaskbar || Latest.MacMenuBar ? Visibility.Collapsed : Visibility.Visible;
		}

		var enable = BuildToggleRow(Labels.Launchpad, Current.LaunchpadEnabled, enabled =>
		{
			Update(current => current with { LaunchpadEnabled = enabled });
			Refresh();
			return enabled;
		});
		page.Children.Add(BuildSettingsSection(enable, organize));
		page.Children.Add(CreateSectionHeading("Appearance"));
		page.Children.Add(BuildSettingsSection(iconSize));
		page.Children.Add(CreateSectionHeading("Ways to open"));
		page.Children.Add(BuildSettingsSection(shortcut, taskbar, dock, gestures));
		page.Loaded += (_, _) => Refresh();
		Refresh();
	}

	private Grid BuildLaunchpadTaskbarRow() => BuildToggleRow(Labels.LaunchpadOnTaskbar,
		Current.LaunchpadOnTaskbar, Toggle((state, enabled) => state with { LaunchpadOnTaskbar = enabled }));

	private Grid BuildLaunchpadDockRow() => BuildToggleRow(Labels.LaunchpadOnDock,
		Current.LaunchpadOnDock, Toggle((state, enabled) => state with { LaunchpadOnDock = enabled }));

	private void RefreshLaunchpadRows(Grid row, Grid dock)
	{
		dock.Visibility = Latest.MacMenuBar && Latest.CustomTaskbar ? Visibility.Visible : Visibility.Collapsed;
		SetToggleChecked(dock, Latest.LaunchpadOnDock);
		SetElementEnabled(dock, Latest.LaunchpadEnabled);
		SetSettingHelp(dock, Latest.LaunchpadEnabled ? null : "Turn on Launchpad to use this.");
		SetToggleChecked(row, Latest.LaunchpadOnTaskbar);
		bool hasBar = Latest.CustomTaskbar || Latest.MacMenuBar;
		bool available = hasBar && Latest.LaunchpadEnabled;
		SetElementEnabled(row, available);
		SetSettingHelp(row, available ? null : hasBar
			? "Turn on Launchpad to use this." : "Turn on the menu bar or Glimbar taskbar to use this.");
	}
}
