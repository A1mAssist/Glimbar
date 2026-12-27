using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private Action? _refreshMenuRows;

	private Button BuildDetailLink(SettingText text, string page)
	{
		var open = CreateTextButton("Open", () => SelectPage(page));
		var arrow = CreateGlimbarIconMask(GlimbarIcon.ChevronRight, 16);
		arrow.Margin = new Thickness(0, 0, 12, 0);
		open.Content = BuildSettingRow(text, arrow);
		open.Template = CreateCompactButtonTemplate();
		open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
		open.Padding = new Thickness(0);
		open.Cursor = System.Windows.Input.Cursors.Hand;
		open.MouseEnter += (_, _) => open.Background = _rowHoverBackgroundBrush;
		open.MouseLeave += (_, _) => open.Background = System.Windows.Media.Brushes.Transparent;
		AutomationProperties.SetName(open, GlimbarLocalization.Translate(text.Title));
		return open;
	}

	private void BuildMenuBarSettings()
	{
		var page = GetOrCreatePanel("MenuBar");
		var enable = BuildToggleRow(Labels.MacMenuBar, Current.CustomTaskbar && Current.MacMenuBar, value =>
		{
			Update(s => s with { MacMenuBar = value });
			_refreshMenuRows?.Invoke();
			return value;
		});
		var prerequisite = BuildSettingRow("Glimbar taskbar", "Turn on Glimbar taskbar to use this.",
			CreateTextButton("Open", () => GoToSetting("Taskbar", GlimbarLocalization.Translate(Labels.GlimbarTaskbar.Title))));
		page.Children.Add(BuildSettingsSection(enable, prerequisite));

		var options = new StackPanel();
		var appearance = BuildSettingsSection(
			BuildOptionRow(Labels.MenuGlass, [("auto", "Automatic"), ("light", "Light"), ("dark", "Dark")],
				Current.MenuBarGlassTone, value => Update(s => s with { MenuBarGlassTone = value })),
			BuildToggleRow(Labels.MenuApp, Current.MenuBarShowAppName, Toggle((s, v) => s with { MenuBarShowAppName = v })));
		appearance.BorderThickness = new Thickness(0, 0, 0, 1);
		options.Children.Add(appearance);
		options.Children.Add(CreateSectionHeading("Menu bar items"));
		options.Children.Add(BuildSettingsSection(
			BuildDetailLink(Labels.MenuIcons, "MenuBarIcons"),
			BuildDetailLink(Labels.MenuClock, "MenuBarClock"),
			BuildSettingRow(Labels.MenuTray,
				CreateTextButton("Manage", () => GoToSetting("Taskbar", GlimbarLocalization.Translate(Labels.ShowEveryTrayIcon.Title))))));
		page.Children.Add(options);
		_refreshMenuRows += () =>
		{
			SetElementEnabled(enable, Latest.CustomTaskbar);
			SetToggleChecked(enable, Latest.CustomTaskbar && Latest.MacMenuBar);
			prerequisite.Visibility = Latest.CustomTaskbar ? Visibility.Collapsed : Visibility.Visible;
			SetSectionExpanded(options, Latest.CustomTaskbar && Latest.MacMenuBar);
		};
	}

	private void BuildMenuBarIcons()
	{
		var page = GetOrCreatePanel("MenuBarIcons");
		var keyboard = BuildToggleRow(Labels.KeyboardLanguage, Current.TaskbarInputLanguage,
			Toggle((s, v) => s with { TaskbarInputLanguage = v }));
		_refreshMenuRows += () => SetToggleChecked(keyboard, Latest.TaskbarInputLanguage);
		page.Children.Add(BuildSettingsSection(keyboard,
			BuildToggleRow(Labels.MenuNetwork, Current.MenuBarShowNetwork, Toggle((s, v) => s with { MenuBarShowNetwork = v })),
			BuildToggleRow(Labels.MenuBluetooth, Current.MenuBarShowBluetooth, Toggle((s, v) => s with { MenuBarShowBluetooth = v })),
			BuildToggleRow(Labels.MenuVolume, Current.MenuBarShowVolume, Toggle((s, v) => s with { MenuBarShowVolume = v }))));

		var percent = BuildOptionRow(Labels.MenuBatteryPercent, [("auto", "Automatic"), ("always", "Always"), ("never", "Never")],
			Current.MenuBarBatteryPercent, value => Update(s => s with { MenuBarBatteryPercent = value }));
		var battery = BuildToggleRow(Labels.MenuBattery, Current.MenuBarShowBattery, value =>
		{
			Update(s => s with { MenuBarShowBattery = value });
			SetSectionExpanded(percent, value);
			return value;
		});
		SetSectionExpanded(percent, Current.MenuBarShowBattery);
		page.Children.Add(CreateSectionHeading("Battery"));
		page.Children.Add(BuildSettingsSection(battery, percent));
	}

	private void BuildMenuBarClock()
	{
		var page = GetOrCreatePanel("MenuBarClock");
		var seconds = BuildToggleRow(Labels.TaskbarClockSeconds, Current.TaskbarClockSeconds,
			Toggle((s, v) => s with { TaskbarClockSeconds = v }));
		_refreshMenuRows += () => SetToggleChecked(seconds, Latest.TaskbarClockSeconds);
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.MenuDate, Current.MenuBarShowDate, Toggle((s, v) => s with { MenuBarShowDate = v })),
			BuildToggleRow(Labels.MenuWeekday, Current.MenuBarShowWeekday, Toggle((s, v) => s with { MenuBarShowWeekday = v })),
			seconds));
	}
}
