using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.App;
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
		var enable = BuildToggleRow(Labels.MacMenuBar, Current.MacMenuBar, value =>
		{
			Update(s => s with { MacMenuBar = value });
			_refreshMenuRows?.Invoke();
			return value;
		});
		var dockNote = AddRowNote(enable, "Status items move to the menu bar. You can add Launchpad to the Dock in Launchpad settings.");
		var coexistence = BuildOptionRow(Labels.MenuCoexistence,
			[("smart", "Smart"), ("compact", "Compact"), ("custom", "Custom")], Current.MenuBarCoexistence,
			value =>
			{
				Update(s => s with { MenuBarCoexistence = value });
				_refreshMenuRows?.Invoke();
			}, optionHelp: Labels.MenuCoexistenceHelp);
		page.Children.Add(BuildSettingsSection(enable, coexistence));

		var options = new StackPanel();
		var appearance = BuildSettingsSection(
			BuildToggleRow(Labels.MenuTransparent, Current.MenuBarTransparent, Toggle((s, v) => s with { MenuBarTransparent = v })),
			BuildOptionRow(Labels.MenuGlass, [("auto", "Automatic"), ("light", "Light"), ("dark", "Dark")],
				Current.MenuBarGlassTone, value => Update(s => s with { MenuBarGlassTone = value })),
			BuildToggleRow(Labels.MenuApp, Current.MenuBarShowAppName, Toggle((s, v) => s with { MenuBarShowAppName = v })));
		appearance.BorderThickness = new Thickness(0, 0, 0, 1);
		options.Children.Add(appearance);
		var items = new StackPanel();
		items.Children.Add(CreateSectionHeading("Menu bar items"));
		items.Children.Add(BuildSettingsSection(
			BuildDetailLink(Labels.MenuIcons, "MenuBarIcons"),
			BuildDetailLink(Labels.MenuClock, "MenuBarClock")));
		options.Children.Add(items);
		page.Children.Add(options);
		_refreshMenuRows += () =>
		{
			bool windows = !Latest.CustomTaskbar && !Latest.HideTaskbar;
			SetToggleChecked(enable, Latest.MacMenuBar);
			dockNote.Visibility = Latest.CustomTaskbar ? Visibility.Visible : Visibility.Collapsed;
			coexistence.Visibility = windows ? Visibility.Visible : Visibility.Collapsed;
			SetSectionExpanded(items, !Latest.CompactMenuBar);
			SetSectionExpanded(options, Latest.MacMenuBar);
		};
	}

	private void BuildMenuBarIcons()
	{
		var page = GetOrCreatePanel("MenuBarIcons");
		var showAll = BuildToggleRow(Labels.MenuTrayAll, Current.TaskbarAllTrayIcons,
			Toggle((s, v) => s with { TaskbarAllTrayIcons = v }));
		var mono = BuildToggleRow(Labels.MenuMonoTray, Current.MenuBarMonochromeTray,
			Toggle((s, v) => s with { MenuBarMonochromeTray = v }));
		var limit = BuildComboBoxRow(Labels.MenuTrayLimit,
			Enumerable.Range(-1, AppSettings.MaxMenuBarTrayLimit + 2).Select(n =>
				(n.ToString(CultureInfo.InvariantCulture), n < 0 ? GlimbarLocalization.Translate("No limit") : n.ToString())).ToArray(),
			Current.MenuBarTrayLimit.ToString(CultureInfo.InvariantCulture),
			key => Update(s => s with { MenuBarTrayLimit = int.Parse(key, CultureInfo.InvariantCulture) }));
		var trayOptions = BuildSettingsSection(mono, limit, showAll, BuildSettingRow(Labels.ChooseWhichIconsShow,
			CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:taskbar"))));
		trayOptions.BorderThickness = new Thickness(0);
		var tray = BuildToggleRow(Labels.MenuTray, Current.MenuBarShowTray, value =>
		{
			Update(s => s with { MenuBarShowTray = value });
			SetSectionExpanded(trayOptions, value);
			return value;
		});
		var trayNote = AddRowNote(tray, "", true);
		SetSectionExpanded(trayOptions, Current.MenuBarShowTray);
		page.Children.Add(BuildSettingsSection(tray, trayOptions));
		page.Children.Add(CreateSectionHeading("Status icons"));
		var keyboard = BuildToggleRow(Labels.KeyboardLanguage, Current.TaskbarInputLanguage,
			Toggle((s, v) => s with { TaskbarInputLanguage = v }));
		page.Children.Add(BuildSettingsSection(keyboard,
			BuildToggleRow(Labels.MenuNetwork, Current.MenuBarShowNetwork, Toggle((s, v) => s with { MenuBarShowNetwork = v })),
			BuildToggleRow(Labels.MenuBluetooth, Current.MenuBarShowBluetooth, Toggle((s, v) => s with { MenuBarShowBluetooth = v })),
			BuildToggleRow(Labels.MenuVolume, Current.MenuBarShowVolume, Toggle((s, v) => s with { MenuBarShowVolume = v })),
			BuildToggleRow(Labels.MenuBell, Current.MenuBarShowNotifications, Toggle((s, v) => s with { MenuBarShowNotifications = v }))));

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

		var media = BuildToggleRow(Labels.TaskbarMediaControls, Current.TaskbarMediaControls,
			Toggle((s, v) => s with { TaskbarMediaControls = v }));
		var timer = BuildToggleRow(Labels.TaskbarFocusTimer, Current.TaskbarFocusTimer,
			Toggle((s, v) => s with { TaskbarFocusTimer = v }));
		page.Children.Add(CreateSectionHeading("Live activities"));
		page.Children.Add(BuildSettingsSection(media, timer));
		_refreshMenuRows += () =>
		{
			trayNote.Text = GlimbarLocalization.Translate(Latest.CustomTaskbar
				? "Tray icons and their order are shared with the Glimbar taskbar."
				: "Some apps may only appear in the Windows system tray.");
			SetToggleChecked(showAll, Latest.TaskbarAllTrayIcons);
			SetToggleChecked(keyboard, Latest.TaskbarInputLanguage);
			SetToggleChecked(media, Latest.TaskbarMediaControls);
			SetToggleChecked(timer, Latest.TaskbarFocusTimer);
		};
	}

	private void BuildMenuBarClock()
	{
		var page = GetOrCreatePanel("MenuBarClock");
		var seconds = BuildToggleRow(Labels.TaskbarClockSeconds, Current.TaskbarClockSeconds,
			Toggle((s, v) => s with { TaskbarClockSeconds = v }));
		_refreshMenuRows += () => SetToggleChecked(seconds, Latest.TaskbarClockSeconds);
		var clockOptions = BuildSettingsSection(
			BuildToggleRow(Labels.MenuDate, Current.MenuBarShowDate, Toggle((s, v) => s with { MenuBarShowDate = v })),
			BuildToggleRow(Labels.MenuWeekday, Current.MenuBarShowWeekday, Toggle((s, v) => s with { MenuBarShowWeekday = v })),
			seconds);
		clockOptions.BorderThickness = new Thickness(0);
		var clock = BuildToggleRow(Labels.MenuShowClock, Current.MenuBarShowClock, value =>
		{
			Update(s => s with { MenuBarShowClock = value });
			SetSectionExpanded(clockOptions, value);
			return value;
		});
		SetSectionExpanded(clockOptions, Current.MenuBarShowClock);
		page.Children.Add(BuildSettingsSection(clock, clockOptions));
	}
}
