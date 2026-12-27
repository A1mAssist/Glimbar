using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private string? _placementMonitor;

		private void BuildIslandShapeSettings(StackPanel island)
		{
			var gap = BuildSliderRow(Labels.DistanceFromTop,
				Current.TopGap, AppSettings.MinTopGap, AppSettings.MaxTopGap, value => Update(current => current with { TopGap = value }), " px");
			SetElementEnabled(gap, Current.Shape != IslandShape.Notch);
			var shape = BuildOptionRow(Labels.Shape,
				[("Island", "Island"), ("Notch", "Notch")], Current.Shape.ToString(), choice =>
				{
					var selected = Enum.Parse<IslandShape>(choice);
					Update(current => current with { Shape = selected });
					SetElementEnabled(gap, selected != IslandShape.Notch);
				}, optionHelp: Labels.ShapeOptionHelp);
			var size = BuildSliderRow(Labels.Size, Current.Size, AppSettings.MinSize, AppSettings.MaxSize,
				value => Update(current => current with { Size = value }), "%");
			var openSize = BuildSliderRow(Labels.OpenSize,
				Current.OpenSize, AppSettings.MinOpenSize, AppSettings.MaxOpenSize,
				value => Update(current => current with { OpenSize = value }), "%");
			var corners = BuildSliderRow(Labels.Corners,
				Current.CornerRoundness, 0, 100, value => Update(current => current with { CornerRoundness = value }), "%");
			island.Children.Add(CreateSectionHeading("Shape and size"));
			island.Children.Add(BuildSettingsSection(shape, gap, size, openSize, corners));
		}

		private void BuildRestingIslandSettings(StackPanel island)
		{
			var pet = BuildChoiceCardRow(Labels.Pet,
				IdleFaceCatalog.PetKeys.Select(entry => (entry.Key, PetCatalog.Get(entry.Kind).DisplayName)).ToArray(),
				IdleFaceCatalog.FormatPetKind(IdleFaceCatalog.ParsePetKind(Current.IdlePet)),
				choice => Update(current => current with { IdlePet = choice }),
				key => new ChoicePetPreview(IdleFaceCatalog.ParsePetKind(key), _themeForegroundColor, _themeBackgroundColor),
				PetChoiceMetrics);
			var petColor = BuildColorOptionRow(Labels.PetColor,
				PetCatalog.ColorOptions.Select(option => (option.Key, option.Label)).ToArray(),
				PetCatalog.NormalizeColorKey(Current.IdlePetColor), ResolvePetColor,
				choice => Update(current => current with { IdlePetColor = choice }));
			var petName = BuildTextFieldRow(Labels.PetName, Current.IdlePetName,
				value => Update(current => current with { IdlePetName = value }), 200,
				normalize: PetCatalog.NormalizeName);
			var petRows = BuildSettingsSection(pet, petColor, petName);
			petRows.BorderThickness = new Thickness(0);
			var face = IdleFaceCatalog.ParseFaceKind(Current.IdleShows);
			SetSectionExpanded(petRows, face == IdleFaceKind.Pet);
			var restingFace = BuildComboBoxRow(Labels.RestingFace,
			[
				("empty", GlimbarLocalization.Translate("Nothing, just the island")),
				("time", GlimbarLocalization.Translate("Time")),
				("date", GlimbarLocalization.Translate("Date")),
				("weather", GlimbarLocalization.Translate("Weather")),
				("timeweather", GlimbarLocalization.Translate("Time and weather")),
				("battery", GlimbarLocalization.Translate("Battery")),
				("computer", GlimbarLocalization.Translate("CPU and temperature")),
				("event", GlimbarLocalization.Translate("Next event")),
				("pet", GlimbarLocalization.Translate("A pet"))
			], IdleFaceCatalog.FormatFaceKind(face), choice =>
			{
				Update(current => current with { IdleShows = choice });
				SetSectionExpanded(petRows, IdleFaceCatalog.ParseFaceKind(choice) == IdleFaceKind.Pet);
			});
			island.Children.Add(CreateSectionHeading("Resting island"));
			island.Children.Add(BuildSettingsSection(restingFace, petRows));
		}

		private Color ResolvePetColor(string key)
		{
			if (PetCatalog.GetColor(key).Coat is not int coat)
				return _themeForegroundColor;
			return Color.FromRgb((byte)(coat >> 16), (byte)(coat >> 8), (byte)coat);
		}

		private Action BuildPlacementSettings()
		{
			var island = GetOrCreatePanel("Island");
			BuildIslandShapeSettings(island);
			BuildRestingIslandSettings(island);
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
			var showMediaWhenHidden = BuildToggleRow(Labels.ShowMediaWhenHidden,
				Current.ShowMediaWhenHidden, Toggle((state, enabled) => state with { ShowMediaWhenHidden = enabled }));
			SetSectionExpanded(showMediaWhenHidden, Current.HiddenUntilHover);
			var hiddenUntilHover = BuildToggleRow(Labels.HiddenUntilHover, Current.HiddenUntilHover, enabled =>
			{
				Update(current => current with { HiddenUntilHover = enabled });
				SetSectionExpanded(showMediaWhenHidden, enabled);
				return enabled;
			});
			var minimalStrip = BuildToggleRow(Labels.MinimalStrip,
				Current.MinimalStrip, Toggle((state, enabled) => state with { MinimalStrip = enabled }));
			var avoidWindowControls = BuildToggleRow(Labels.AvoidWindowControls,
				Current.AvoidWindowControls, Toggle((state, enabled) => state with { AvoidWindowControls = enabled }));
			var oledPixelShift = BuildToggleRow(Labels.OledPixelShift,
				Current.OledPixelShift, Toggle((state, enabled) => state with { OledPixelShift = enabled }));
			island.Children.Add(BuildSettingsSection(
				monitorRow, adjustScreen, screenLayout, positionRow, margin, height, horizontal));
			island.Children.Add(CreateSectionHeading("Visibility"));
			island.Children.Add(BuildSettingsSection(
				BuildSceneSelector(),
				BuildOptionRow(Labels.MaximizedWindow,
					[("Visible", "Stay visible"), ("Slim", "Slim strip"), ("Hidden", "Hide until hover")],
					Current.MaximizedWindowMode.ToString(),
					choice => Update(current => current.WithMaximizedWindowMode(Enum.Parse<MaximizedIslandMode>(choice))),
					420, Labels.MaximizedWindowOptionHelp),
				minimalStrip, avoidWindowControls,
				hiddenUntilHover, showMediaWhenHidden, oledPixelShift));
			island.Children.Add(CreateSectionHeading("Hover and scrolling"));
			island.Children.Add(BuildSettingsSection(
				BuildOptionRow(Labels.OpenTab,
					[("last", "Last tab"), ("main", "Music")], Current.OpenOn == "main" ? "main" : "last",
					choice => Update(current => current with { OpenOn = choice })),
				BuildSliderRow(Labels.OpenDelay,
					Current.HoverDelayMs, 0, 1500, value => Update(current => current with { HoverDelayMs = value }), " ms"),
				BuildSliderRow(Labels.SlimOpenDelay,
					Current.SlimHoverDelayMs, 0, 1500, value => Update(current => current with { SlimHoverDelayMs = value }), " ms"),
				BuildSliderRow(Labels.OverlayOpenDelay,
					Current.OverlayHoverDelayMs, 0, 1500, value => Update(current => current with { OverlayHoverDelayMs = value }), " ms"),
				BuildToggleRow(Labels.ReverseScrolling,
					Current.ReverseIslandScroll, Toggle((state, enabled) => state with { ReverseIslandScroll = enabled }))));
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
}
