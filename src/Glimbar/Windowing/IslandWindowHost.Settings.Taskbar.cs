using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildTaskbarSettings(Action refreshPlacement)
		{
			var taskbar = GetOrCreatePanel("Taskbar");
			taskbar.Children.Add(CreateSectionHeading("Glimbar taskbar"));

			var autoHideOnSide = BuildToggleRow(Labels.AutoHideOnSide,
				Current.AutoHideTaskbarOnSide, Toggle((state, enabled) => state with { AutoHideTaskbarOnSide = enabled }));
			var hideWindowsTaskbar = BuildToggleRow(Labels.HideTheTaskbar,
				Current.HideTaskbar, hidden =>
				{
					Update(current => current with { HideTaskbar = hidden });
					SetElementEnabled(autoHideOnSide, !hidden);
					return hidden;
				});
			var systemTray = BuildSettingsSection(
				BuildToggleRow(Labels.ShowEveryTrayIcon,
					Current.TaskbarAllTrayIcons, Toggle((state, enabled) => state with { TaskbarAllTrayIcons = enabled })),
				BuildSettingRow(Labels.ChooseWhichIconsShow,
					CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:taskbar"))));

			var appsOnOwnScreen = BuildToggleRow(Labels.AppsOnOwnScreen,
				Current.TaskbarAppsOnOwnScreen, Toggle((state, enabled) => state with { TaskbarAppsOnOwnScreen = enabled }));
			var everyScreen = BuildToggleRow(Labels.OnEveryScreen,
				Current.TaskbarEveryScreen, enabled =>
				{
					Update(current => current with { TaskbarEveryScreen = enabled });
					SetElementEnabled(appsOnOwnScreen, enabled);
					return enabled;
				});
			var hideOverMaximizedWindows = BuildToggleRow(Labels.HideOverMaximizedWindows,
				Current.TaskbarAutoHide, Toggle((state, enabled) => state with { TaskbarAutoHide = enabled }));
			var dockSize = BuildSliderRow(Labels.DockSize,
				Current.TaskbarDockSize, 110, 170, size => Update(current => current with { TaskbarDockSize = size }), "%");
			var dockTray = BuildToggleRow(Labels.TrayDock,
				Current.TaskbarTrayDock, enabled =>
				{
					Update(current => current with { TaskbarTrayDock = enabled });
					return enabled;
				});
			var dockEffect = BuildToggleRow(Labels.DockEffect,
				Current.TaskbarDock, enabled =>
				{
					Update(current => current with { TaskbarDock = enabled });
					SetElementEnabled(dockSize, enabled);
					SetElementEnabled(dockTray, enabled);
					return enabled;
				});
			var windowPreviews = BuildToggleRow(Labels.WindowPreviews,
				Current.TaskbarPreviews, Toggle((state, enabled) => state with { TaskbarPreviews = enabled }));
			var numberKeys = BuildToggleRow(Labels.TaskbarNumberKeys,
				Current.TaskbarNumberKeys, Toggle((state, enabled) => state with { TaskbarNumberKeys = enabled }));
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
			var keyboardLanguage = BuildToggleRow(Labels.KeyboardLanguage,
				Current.TaskbarInputLanguage, Toggle((state, enabled) => state with { TaskbarInputLanguage = enabled }));
			var taskbarMediaControls = BuildToggleRow(Labels.TaskbarMediaControls,
				Current.TaskbarMediaControls, Toggle((state, enabled) => state with { TaskbarMediaControls = enabled }));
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
			ToggleSwitch ownStartToggle = new ToggleSwitch(Current.OwnStart)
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

			void RefreshTaskbarRows(bool customTaskbarEnabled)
			{
				SetElementEnabled(numberKeys, customTaskbarEnabled);
				SetElementEnabled(keyboardLanguage, customTaskbarEnabled);
				SetElementEnabled(taskbarMediaControls, customTaskbarEnabled);
				SetElementEnabled(taskbarClockSeconds, customTaskbarEnabled);
				SetElementEnabled(ownStart, customTaskbarEnabled);
				SetElementEnabled(style, customTaskbarEnabled);
				SetElementEnabled(position, customTaskbarEnabled);
				SetElementEnabled(hideWindowsTaskbar, !customTaskbarEnabled);
				SetElementEnabled(autoHideOnSide, !customTaskbarEnabled && !Current.HideTaskbar);
				SetElementEnabled(systemTray, customTaskbarEnabled);
				SetElementEnabled(hideOverMaximizedWindows, customTaskbarEnabled);
				SetElementEnabled(dockEffect, customTaskbarEnabled);
				SetElementEnabled(dockTray, customTaskbarEnabled && Current.TaskbarDock);
				SetElementEnabled(dockSize, customTaskbarEnabled && Current.TaskbarDock);
				SetElementEnabled(windowPreviews, customTaskbarEnabled);
				SetElementEnabled(everyScreen, customTaskbarEnabled);
				SetElementEnabled(appsOnOwnScreen, customTaskbarEnabled && Current.TaskbarEveryScreen);
			}

			RefreshTaskbarRows(Current.CustomTaskbar);
			var customTaskbar = BuildToggleRow(Labels.GlimbarTaskbar,
				Current.CustomTaskbar, enabled =>
				{
					Update(current => current with { CustomTaskbar = enabled });
					RefreshTaskbarRows(enabled);
					refreshPlacement();
					return enabled;
				});
			taskbar.Children.Add(BuildSettingsSection(customTaskbar, style, position, everyScreen, appsOnOwnScreen,
				hideOverMaximizedWindows, windowPreviews, taskbarMediaControls, taskbarClockSeconds, ownStart, numberKeys,
				keyboardLanguage, dockEffect, dockTray, dockSize));

			BuildAltTabSettings();

			taskbar = GetOrCreatePanel("Taskbar");
			taskbar.Children.Add(CreateSectionHeading("System tray"));
			taskbar.Children.Add(systemTray);

			taskbar = GetOrCreatePanel("Taskbar");
			taskbar.Children.Add(CreateSectionHeading("Windows' taskbar"));
			taskbar.Children.Add(BuildSettingsSection(hideWindowsTaskbar, autoHideOnSide));
		}

		private void BuildAltTabSettings()
		{
			var taskbar = GetOrCreatePanel("Taskbar");
			taskbar.Children.Add(CreateSectionHeading("Alt+Tab"));
			var style = BuildOptionRow(Labels.AltTabStyle,
				[("ring", "Ring"), ("fan", "Fan"), ("flip", "Flip 3D")], SwitcherLayout.NormalizeStyle(Current.AltTabStyle),
				choice => Update(current => current with { AltTabStyle = choice }));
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
}
