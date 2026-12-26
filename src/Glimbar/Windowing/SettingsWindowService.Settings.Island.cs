using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private string? _placementMonitor;

		private Action BuildPlacementSettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Placement"));

			List<MonitorInfo> monitors = Win32NativeApi.EnumerateMonitors();
			bool multipleMonitors = monitors.Count > 1;
			string DeviceName(MonitorInfo monitor) => Win32NativeApi.GetMonitorDeviceName(in monitor);
			string primaryMonitor = "";
			foreach (MonitorInfo monitor in monitors)
			{
				string name = DeviceName(monitor);
				if ((monitor.Flags & 1u) != 0 && name.Length > 0)
				{
					primaryMonitor = name;
					break;
				}
			}
			if (primaryMonitor.Length == 0 && monitors.Count > 0)
				primaryMonitor = DeviceName(monitors[0]);

			string ConnectedMonitor(string? preferred)
			{
				if (string.IsNullOrWhiteSpace(preferred))
					return "";
				foreach (MonitorInfo monitor in monitors)
				{
					string name = DeviceName(monitor);
					if (string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase))
						return name;
				}
				return "";
			}

			string TargetMonitor(AppSettings settings)
			{
				if (settings.AllMonitors)
				{
					if (_placementMonitor is { Length: > 0 } chosen)
					{
						string connected = ConnectedMonitor(chosen);
						if (connected.Length > 0)
							return connected;
						if (IslandPlacementResolver.Find(settings.MonitorPlacements, chosen) is not null)
							return chosen.Trim();
					}
					return primaryMonitor;
				}
				string selected = ConnectedMonitor(settings.Monitor);
				return selected.Length > 0 ? selected : primaryMonitor;
			}

			string targetMonitor = TargetMonitor(Current);
			bool IsCustom(AppSettings settings) =>
				targetMonitor.Length > 0 && IslandPlacementResolver.Find(settings.MonitorPlacements, targetMonitor) is not null;
			IslandMonitorPlacement LayoutOf(AppSettings settings) =>
				IslandPlacementResolver.Resolve(
					settings.Position, settings.HorizontalPosition, settings.SidePosition,
					IslandPlacementResolver.Find(settings.MonitorPlacements, targetMonitor));
			IslandMonitorPlacement currentLayout = LayoutOf(Current);

			void UpdateLayout(Func<IslandMonitorPlacement, IslandMonitorPlacement> change)
			{
				Update(current =>
				{
					IslandMonitorPlacement layout = LayoutOf(current);
					IslandMonitorPlacement nextLayout = change(layout);
					if (IsCustom(current))
					{
						return current with
						{
							MonitorPlacements = IslandPlacementResolver.Set(current.MonitorPlacements, targetMonitor, nextLayout)
						};
					}
					return current with
					{
						Position = nextLayout.Position,
						HorizontalPosition = nextLayout.HorizontalPosition,
						SidePosition = nextLayout.SidePosition
					};
				});
			}

			var margin = BuildSliderRow(Labels.EdgeMargin,
				Current.EdgeMargin, 0, 600, value => Update(current => current with { EdgeMargin = value }), " px");
			var height = BuildSliderRow(Labels.HeightOnTheSide,
				currentLayout.SidePositionPercent, 0, 100, value => UpdateLayout(layout => layout with { SidePosition = value }),
				out var displayHeight, "%", commitBeforeRefresh: true);
			var horizontal = BuildSliderRow(Labels.HorizontalPosition,
				currentLayout.HorizontalPositionPercent, 0, 100, value => UpdateLayout(layout => layout with { HorizontalPosition = value }),
				"%");
			var heightHint = height.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().Last();
			string defaultHint = heightHint.Text;
			bool wasSharingTaskbarEdge = false;
			void UpdateSliders()
			{
				var settings = Latest;
				IslandMonitorPlacement layout = LayoutOf(settings);
				var edge = IslandWindow.GetRequestedEdge(layout.Position);
				bool sharesEdge = IslandWindow.SharesTaskbarEdge(settings, edge);
				if (sharesEdge != wasSharingTaskbarEdge)
				{
					displayHeight(sharesEdge ? 0 : layout.SidePositionPercent);
					heightHint.Text = sharesEdge
						? GlimbarLocalization.Translate("The taskbar shares this edge, so the island moves to the top.")
						: defaultHint;
					wasSharingTaskbarEdge = sharesEdge;
				}
				SetElementEnabled(margin, layout.Position is IslandPosition.Left or IslandPosition.Right);
				SetElementEnabled(height, !sharesEdge && layout.Position is IslandPosition.LeftEdge or IslandPosition.RightEdge);
				SetElementEnabled(horizontal, layout.Position is IslandPosition.Center or IslandPosition.Bottom);
			}
			UpdateSliders();

			const string everyScreen = "*every";
			string selectedMonitor = Current.Monitor ?? "";
			var monitorRow = BuildOptionRow(Labels.Monitor,
				BuildMonitorOptions(selectedMonitor), Current.AllMonitors ? everyScreen : selectedMonitor,
				choice =>
				{
					Update(current => choice == everyScreen
						? current with { AllMonitors = true }
						: current with { AllMonitors = false, Monitor = choice });
					if (choice == everyScreen)
						_placementMonitor = null;
					RefreshSettingsWindow();
				}, 460);
			monitorRow.Visibility = multipleMonitors ? Visibility.Visible : Visibility.Collapsed;
			SetElementEnabled(monitorRow, multipleMonitors && (Context.MonitorCount > 1 || selectedMonitor.Length > 0 || Current.AllMonitors));
			var adjustScreen = BuildOptionRow(Labels.AdjustScreen,
				BuildAdjustMonitorOptions(Current), targetMonitor,
				choice =>
				{
					_placementMonitor = choice;
					RefreshSettingsWindow();
				}, 460);
			adjustScreen.Visibility = multipleMonitors && Current.AllMonitors && targetMonitor.Length > 0
				? Visibility.Visible : Visibility.Collapsed;
			var screenLayout = BuildOptionRow(Labels.ScreenLayout,
				[("follow", "Follow global"), ("custom", "Custom")],
				IsCustom(Current) ? "custom" : "follow",
				choice =>
				{
					if (targetMonitor.Length == 0)
						return;
					if (choice == "custom")
					{
						Update(current => current with
						{
							MonitorPlacements = IslandPlacementResolver.Set(
								current.MonitorPlacements, targetMonitor, LayoutOf(current))
						});
					}
					else
					{
						Update(current => current with
						{
							MonitorPlacements = IslandPlacementResolver.Clear(current.MonitorPlacements, targetMonitor)
						});
					}
					RefreshSettingsWindow();
				}, 300, Labels.ScreenLayoutOptionHelp);
			screenLayout.Visibility = multipleMonitors && targetMonitor.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
			var positionRow = BuildOptionRow(Labels.Position,
				[("Left", "Left"), ("Center", "Center"), ("Right", "Right"), ("LeftEdge", "Left side"), ("RightEdge", "Right side"), ("Bottom", "Bottom")],
				currentLayout.Position.ToString(), choice =>
				{
					var position = Enum.Parse<IslandPosition>(choice);
					UpdateLayout(layout => layout with { Position = position });
					UpdateSliders();
				}, 460);
			var hiddenUntilHover = BuildToggleRow(Labels.HiddenUntilHover,
				Current.HiddenUntilHover, Toggle((state, enabled) => state with { HiddenUntilHover = enabled }));
			var showMediaWhenHidden = BuildToggleRow(Labels.ShowMediaWhenHidden,
				Current.ShowMediaWhenHidden, Toggle((state, enabled) => state with { ShowMediaWhenHidden = enabled }), Current.HiddenUntilHover);
			var minimalStrip = BuildToggleRow(Labels.MinimalStrip,
				Current.MinimalStrip, Toggle((state, enabled) => state with { MinimalStrip = enabled }));
			var avoidWindowControls = BuildToggleRow(Labels.AvoidWindowControls,
				Current.AvoidWindowControls, Toggle((state, enabled) => state with { AvoidWindowControls = enabled }));
			TextBlock showMediaNote = AddRowNote(showMediaWhenHidden,
				"Turn on Hidden until hover to use this.", !Current.HiddenUntilHover);
			SetSettingHelp(showMediaWhenHidden,
				Current.HiddenUntilHover ? null : "Turn on Hidden until hover to use this.");
			hiddenUntilHover.Children.OfType<ToggleSwitch>().First().Toggled += enabled =>
			{
				SetElementEnabled(showMediaWhenHidden, enabled);
				showMediaNote.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
				SetSettingHelp(showMediaWhenHidden, enabled ? null : "Turn on Hidden until hover to use this.");
			};
			island.Children.Add(BuildSettingsSection(
				monitorRow, adjustScreen, screenLayout, positionRow, margin, height, horizontal));
			island.Children.Add(CreateSectionHeading("Visibility"));
			island.Children.Add(BuildSettingsSection(
				BuildSceneSelector(),
				minimalStrip, avoidWindowControls,
				hiddenUntilHover, showMediaWhenHidden));
			island.Children.Add(CreateSectionHeading("Hover & motion"));
			island.Children.Add(BuildSettingsSection(
				BuildSliderRow(Labels.OpenDelay,
					Current.HoverDelayMs, 0, 1500, value => Update(current => current with { HoverDelayMs = value }), " ms"),
				BuildSliderRow(Labels.SlimOpenDelay,
					Current.SlimHoverDelayMs, 0, 1500, value => Update(current => current with { SlimHoverDelayMs = value }), " ms"),
				BuildSliderRow(Labels.OverlayOpenDelay,
					Current.OverlayHoverDelayMs, 0, 1500, value => Update(current => current with { OverlayHoverDelayMs = value }), " ms"),
				BuildToggleRow(Labels.ReverseScrolling,
					Current.ReverseIslandScroll, Toggle((state, enabled) => state with { ReverseIslandScroll = enabled })),
				BuildOptionRow(Labels.AnimationSpeed,
					[("relaxed", "Relaxed"), ("normal", "Normal"), ("quick", "Quick")], Current.AnimationSpeed,
					choice => Update(current => current with { AnimationSpeed = choice }))));
			return UpdateSliders;
		}

		private (string Key, string Label)[] BuildAdjustMonitorOptions(AppSettings settings)
		{
			List<(string, string)> list = [];
			HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
			foreach (MonitorInfo item in Win32NativeApi.EnumerateMonitors())
			{
				MonitorInfo monitor = item;
				string text = Win32NativeApi.GetMonitorDeviceName(in monitor);
				if (text.Length > 0 && seen.Add(text))
					list.Add((text, $"{NormalizeMonitorLabel(text)} · {monitor.Bounds.Width} × {monitor.Bounds.Height}"));
			}
			foreach (KeyValuePair<string, IslandMonitorPlacement> pair in settings.MonitorPlacements)
			{
				if (!string.IsNullOrWhiteSpace(pair.Key) && seen.Add(pair.Key))
					list.Add((pair.Key, GlimbarLocalization.TranslateFormat("{0} (not connected)", NormalizeMonitorLabel(pair.Key))));
			}
			return list.ToArray();
		}

		private void BuildHudSettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Screen feedback"));
			island.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.Volume, Current.ShowVolumeHud,
					Toggle((state, enabled) => state with { ShowVolumeHud = enabled })),
				BuildToggleRow(Labels.VolumePopup(Current.ReplaceVolumeFlyout && Context.IsVolumeFlyoutHidden?.Invoke() == false), Current.ReplaceVolumeFlyout,
					Toggle((state, enabled) => state with { ReplaceVolumeFlyout = enabled })),
				BuildToggleRow(Labels.Brightness, Current.ShowBrightnessHud,
					Toggle((state, enabled) => state with { ShowBrightnessHud = enabled })),
				BuildToggleRow(Labels.Battery, Current.ShowBatteryHud,
					Toggle((state, enabled) => state with { ShowBatteryHud = enabled })),
				BuildToggleRow(Labels.BluetoothDevices,
					Current.ShowBluetoothHud, Toggle((state, enabled) => state with { ShowBluetoothHud = enabled })),
				BuildToggleRow(Labels.PeripheralLowBattery,
					Current.ShowPeripheralLowBatteryHud, Toggle((state, enabled) => state with { ShowPeripheralLowBatteryHud = enabled })),
				BuildToggleRow(Labels.UsbDevices,
					Current.ShowUsbHud, Toggle((state, enabled) => state with { ShowUsbHud = enabled })),
				BuildToggleRow(Labels.InputSwitcher,
					Current.ShowInputSwitchHud, Toggle((state, enabled) => state with { ShowInputSwitchHud = enabled })),
				BuildToggleRow(Labels.CapsLockAndNumLock,
					Current.ShowLockKeysHud, Toggle((state, enabled) => state with { ShowLockKeysHud = enabled }))));
		}

		private void BuildLiveActivitySettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Live activities"));
			var indicator = BuildToggleRow(Labels.SensorIndicator,
				Current.ShowPrivacyIndicator, Toggle((state, enabled) => state with { ShowPrivacyIndicator = enabled }));
			var sensors = BuildSensorPrivacyPage(Current, Update, Context);
			SetElementEnabled(sensors, Current.ShowPrivacyIndicator);
			indicator.Children.OfType<ToggleSwitch>().First().Toggled += enabled => SetElementEnabled(sensors, enabled);
			island.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.ActivityManager,
					Current.ActivityManagerEnabled, Toggle((state, enabled) => state with { ActivityManagerEnabled = enabled })),
				BuildToggleRow(Labels.Downloads,
					Current.ShowDownloadActivity, Toggle((state, enabled) => state with { ShowDownloadActivity = enabled })),
				indicator, sensors));

			island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Now playing"));
			island.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.AutoSwitchHeadphones, Current.AutoSwitchHeadphones,
					Toggle((state, enabled) => state with { AutoSwitchHeadphones = enabled })),
				BuildToggleRow(Labels.Lyrics,
					Current.ShowLyrics, Toggle((state, enabled) => state with { ShowLyrics = enabled })),
				BuildToggleRow(Labels.SongTitle,
					Current.TitleInPill, Toggle((state, enabled) => state with { TitleInPill = enabled })),
				BuildMusicSourceFilterPage(Current, Update, Context)));
		}

		private void BuildBatterySettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Battery"));
			island.Children.Add(BuildSettingsSection(BuildToggleRow(Labels.TimeLeft,
				Current.ShowBatteryEstimate, Toggle((state, enabled) => state with { ShowBatteryEstimate = enabled }))));
		}
}
