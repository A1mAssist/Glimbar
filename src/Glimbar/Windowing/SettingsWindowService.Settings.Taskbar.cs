using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private void BuildTaskbarSettings(Action refreshPlacement)
		{
			var taskbar = GetOrCreatePanel("Taskbar");

			TextBlock? customTaskbarNote = null;
			TextBlock? autoHideNote = null;
			Grid customTaskbar = null!;
			var autoHideOnSide = BuildToggleRow(Labels.AutoHideOnSide,
				Current.AutoHideTaskbarOnSide, Toggle((state, enabled) => state with { AutoHideTaskbarOnSide = enabled }));
			var hideWindowsTaskbar = BuildToggleRow(Labels.HideTheTaskbar,
				Current.HideTaskbar, hidden =>
				{
					Update(current => current with { HideTaskbar = hidden });
					bool autoHideAvailable = !Latest.CustomTaskbar && !hidden;
					SetElementEnabled(autoHideOnSide, autoHideAvailable);
					string reason = Latest.CustomTaskbar
						? "Turn off Glimbar taskbar to change Windows' taskbar."
						: "Turn off Hide Windows' taskbar to use this.";
					SetSettingHelp(autoHideOnSide, autoHideAvailable ? null : reason);
					if (autoHideNote != null)
					{
						autoHideNote.Text = GlimbarLocalization.Translate(reason);
						autoHideNote.Visibility = autoHideAvailable ? Visibility.Collapsed : Visibility.Visible;
					}
					return hidden;
				});
			var showEveryTrayIcon = BuildToggleRow(Labels.ShowEveryTrayIcon,
				Current.TaskbarAllTrayIcons, Toggle((state, enabled) => state with { TaskbarAllTrayIcons = enabled }));
			var chooseTrayIcons = BuildSettingRow(Labels.ChooseWhichIconsShow,
				CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:taskbar")));
			var systemTray = BuildSettingsSection(
				showEveryTrayIcon, chooseTrayIcons);

			var appsOnOwnScreen = BuildToggleRow(Labels.AppsOnOwnScreen,
				Current.TaskbarAppsOnOwnScreen, Toggle((state, enabled) => state with { TaskbarAppsOnOwnScreen = enabled }));
			var everyScreen = BuildToggleRow(Labels.OnEveryScreen,
				Current.TaskbarEveryScreen, enabled =>
				{
					Update(current => current with { TaskbarEveryScreen = enabled });
					SetElementEnabled(appsOnOwnScreen, enabled);
					SetSettingHelp(appsOnOwnScreen, enabled ? null : "Turn on On every screen to change this.");
					return enabled;
				});
			var displayLayout = BuildTaskbarDisplaySettings();
			var appProgress = BuildToggleRow(Labels.TaskbarAppProgress,
				Current.TaskbarAppProgress, Toggle((state, enabled) => state with { TaskbarAppProgress = enabled }));
			var dockSize = BuildSliderRow(Labels.DockSize,
				Current.TaskbarDockSize, 110, 170, size => Update(current => current with { TaskbarDockSize = size }), "%");
			var dockTray = BuildToggleRow(Labels.TrayDock,
				Current.TaskbarTrayDock, Toggle((state, enabled) => state with { TaskbarTrayDock = enabled }));
			void RefreshDockRows()
			{
				bool available = Latest.CustomTaskbar && Latest.TaskbarDock;
				string? reason = !Latest.CustomTaskbar ? "Turn on Glimbar taskbar to use this."
					: !Latest.TaskbarDock ? "Turn on Dock effect to change this." : null;
				SetElementEnabled(dockSize, available);
				SetSettingHelp(dockSize, reason);
				SetElementEnabled(dockTray, available && !Latest.MacMenuBar);
				SetSettingHelp(dockTray, Latest.CustomTaskbar && Latest.MacMenuBar
					? "Turn off the macOS-style menu bar to use this." : reason);
			}
			var dockEffect = BuildToggleRow(Labels.DockEffect, Current.TaskbarDock, enabled =>
			{
				Update(current => current with { TaskbarDock = enabled });
				RefreshDockRows();
				return enabled;
			});
			var windowPreviews = BuildToggleRow(Labels.WindowPreviews,
				Current.TaskbarPreviews, Toggle((state, enabled) => state with { TaskbarPreviews = enabled }));
			var numberKeys = BuildToggleRow(Labels.TaskbarNumberKeys,
				Current.TaskbarNumberKeys, Toggle((state, enabled) => state with { TaskbarNumberKeys = enabled }));
			var appVolume = BuildToggleRow(Labels.AppVolume,
				Current.AppVolumeEnabled, Toggle((state, enabled) => state with { AppVolumeEnabled = enabled }));
			var wheelSwitch = BuildToggleRow(Labels.WheelSwitchWindows,
				Current.TaskbarWheelSwitchWindows, Toggle((state, enabled) => state with { TaskbarWheelSwitchWindows = enabled }));
			var style = BuildOptionRow(Labels.TaskbarStyle,
				[("notch", "Notch"), ("island", "Island")], Current.TaskbarStyle == "island" ? "island" : "notch",
				choice => Update(current => current with { TaskbarStyle = choice }));
			var position = BuildOptionRow(Labels.TaskbarPosition,
				[("bottom", "Bottom"), ("left", "Left"), ("right", "Right")],
				Current.TaskbarPosition is "left" or "right" ? Current.TaskbarPosition : "bottom",
				choice =>
				{
					Update(current => current with { TaskbarPosition = choice });
					refreshPlacement();
				});
			var macMenuBar = BuildToggleRow(Labels.MacMenuBar, Current.MacMenuBar, enabled =>
			{
				Update(current => current with { MacMenuBar = enabled });
				RefreshDockRows();
				return enabled;
			});
			var keyboardLanguage = BuildToggleRow(Labels.KeyboardLanguage,
				Current.TaskbarInputLanguage, Toggle((state, enabled) => state with { TaskbarInputLanguage = enabled }));
			var taskbarMediaControls = BuildToggleRow(Labels.TaskbarMediaControls,
				Current.TaskbarMediaControls, Toggle((state, enabled) => state with { TaskbarMediaControls = enabled }));
			var taskbarFocusTimer = BuildToggleRow(Labels.TaskbarFocusTimer,
				Current.TaskbarFocusTimer, Toggle((state, enabled) => state with { TaskbarFocusTimer = enabled }));
			var taskbarClockSeconds = BuildToggleRow(Labels.TaskbarClockSeconds,
				Current.TaskbarClockSeconds, Toggle((state, enabled) => state with { TaskbarClockSeconds = enabled }));
			TextBlock ownStartNote = CreateTextBlock(
				"On Windows 10, Windows' own Start is placed by the system and usually opens on the primary screen, even with multiple monitors. Keep Glimbar Start on to open Start on the selected screen.",
				_secondaryTextBrush,
				11.5);
			ownStartNote.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
			ownStartNote.Visibility = StartMenuController.IsWindows10StartMenuFallback
				? Visibility.Visible
				: Visibility.Collapsed;
			ToggleSwitch ownStartToggle = new ToggleSwitch(Current.OwnStart, _themeService.ToggleTheme)
			{
				VerticalAlignment = VerticalAlignment.Center
			};
			Func<bool, bool> ownStartChange = Toggle((state, enabled) => state with { OwnStart = enabled });
			ownStartToggle.Toggled += requestedState =>
			{
				bool appliedState = ownStartChange(requestedState);
				if (appliedState != requestedState)
				{
					ownStartToggle.SetChecked(appliedState, true);
				}
			};
			var ownStart = BuildSettingRow(Labels.GlimbarStart, ownStartToggle, feedback: ownStartNote);
			var launchpad = BuildLaunchpadTaskbarRow();
			TextBlock windowsTaskbarNote = AddRowNote(hideWindowsTaskbar,
				"Turn off Glimbar taskbar to change Windows' taskbar.", Current.CustomTaskbar);
			autoHideNote = AddRowNote(autoHideOnSide,
				"Turn off Hide Windows' taskbar to use this.", !Current.HideTaskbar || Current.CustomTaskbar);

			void RefreshTaskbarRows(bool customTaskbarEnabled)
			{
				const string customReason = "Turn on Glimbar taskbar to use this.";
				const string windowsReason = "Turn off Glimbar taskbar to change Windows' taskbar.";
				void Apply(FrameworkElement row, bool available, string? dependency = customReason)
				{
					SetElementEnabled(row, available);
					SetSettingHelp(row, available ? null : dependency);
				}
				Apply(numberKeys, customTaskbarEnabled);
				Apply(wheelSwitch, customTaskbarEnabled);
				Apply(keyboardLanguage, customTaskbarEnabled);
				Apply(taskbarMediaControls, customTaskbarEnabled);
				Apply(taskbarFocusTimer, customTaskbarEnabled);
				Apply(taskbarClockSeconds, customTaskbarEnabled);
				Apply(ownStart, customTaskbarEnabled);
				RefreshLaunchpadTaskbarRow(launchpad);
				Apply(style, customTaskbarEnabled);
				Apply(displayLayout, customTaskbarEnabled);
				Apply(position, customTaskbarEnabled);
				Apply(macMenuBar, customTaskbarEnabled);
				Apply(hideWindowsTaskbar, !customTaskbarEnabled, windowsReason);
				SetSettingNoteVisible(hideWindowsTaskbar, !customTaskbarEnabled);
				SetSettingNoteVisible(customTaskbar, customTaskbarEnabled);
				windowsTaskbarNote.Visibility = customTaskbarEnabled ? Visibility.Visible : Visibility.Collapsed;
				bool autoHideAvailable = !customTaskbarEnabled && !Current.HideTaskbar;
				string autoHideReason = customTaskbarEnabled ? windowsReason : "Turn off Hide Windows' taskbar to use this.";
				Apply(autoHideOnSide, autoHideAvailable, autoHideReason);
				if (autoHideNote != null)
				{
					autoHideNote.Text = GlimbarLocalization.Translate(autoHideReason);
					autoHideNote.Visibility = autoHideAvailable ? Visibility.Collapsed : Visibility.Visible;
				}
				Apply(systemTray, customTaskbarEnabled, "Turn on Glimbar taskbar to change its tray icons.");
				Apply(appProgress, customTaskbarEnabled);
				Apply(dockEffect, customTaskbarEnabled);
				RefreshDockRows();
				Apply(windowPreviews, customTaskbarEnabled);
				Apply(everyScreen, customTaskbarEnabled);
				Apply(appsOnOwnScreen, customTaskbarEnabled && Current.TaskbarEveryScreen,
					customTaskbarEnabled ? "Turn on On every screen to change this." : customReason);
				if (customTaskbarNote != null)
					customTaskbarNote.Visibility = customTaskbarEnabled ? Visibility.Collapsed : Visibility.Visible;
			}

			customTaskbar = BuildToggleRow(Labels.GlimbarTaskbar,
				Current.CustomTaskbar, enabled =>
				{
					Update(current => current with { CustomTaskbar = enabled });
					RefreshTaskbarRows(enabled);
					refreshPlacement();
					return enabled;
				});
			customTaskbarNote = AddRowNote(customTaskbar,
				"Turn on Glimbar taskbar to change its layout, apps, dock, tray and clock.", !Current.CustomTaskbar);
			// Launchpad can be toggled on another page while this page is cached.
			taskbar.Loaded += (_, _) => RefreshTaskbarRows(Latest.CustomTaskbar);

			taskbar.Children.Add(CreateSectionHeading("Glimbar taskbar"));
			taskbar.Children.Add(BuildSettingsSection(customTaskbar, macMenuBar, style, position, everyScreen, appsOnOwnScreen,
				appProgress, taskbarMediaControls, taskbarFocusTimer, taskbarClockSeconds, keyboardLanguage, ownStart, launchpad));
			taskbar.Children.Add(CreateSectionHeading("Size and auto-hide"));
			taskbar.Children.Add(displayLayout);
			taskbar.Children.Add(CreateSectionHeading("Dock and previews"));
			taskbar.Children.Add(BuildSettingsSection(dockEffect, dockTray, dockSize, windowPreviews, numberKeys, appVolume, wheelSwitch));
			taskbar.Children.Add(CreateSectionHeading("System tray"));
			taskbar.Children.Add(systemTray);
			taskbar.Children.Add(CreateSectionHeading("Windows' taskbar"));
			taskbar.Children.Add(BuildSettingsSection(hideWindowsTaskbar, autoHideOnSide));
			BuildAltTabSettings();
			BuildTaskViewSettings(taskbar);
		}

		private void BuildAltTabSettings()
		{
			var taskbar = GetOrCreatePanel("Taskbar");
			taskbar.Children.Add(CreateSectionHeading("Alt+Tab"));
			var style = BuildOptionRow(Labels.AltTabStyle,
				[("ring", "Ring"), ("fan", "Fan"), ("flip", "Flip 3D")], SwitcherLayout.NormalizeStyle(Current.AltTabStyle),
				choice => Update(current => current with { AltTabStyle = choice }), optionHelp: Labels.AltTabStyleOptionHelp);
			SetElementEnabled(style, Current.AltTabAnimation);
			var animation = BuildToggleRow(Labels.CustomAltTabAnimation,
				Current.AltTabAnimation, enabled =>
				{
					Update(current => current with { AltTabAnimation = enabled });
					SetElementEnabled(style, enabled);
					return enabled;
				});
			taskbar.Children.Add(BuildSettingsSection(animation, style));
		}
}
