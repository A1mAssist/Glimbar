using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private Action BuildPlacementSettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Placement"));
			var margin = BuildSliderRow(Labels.EdgeMargin,
				Current.EdgeMargin, 0, 600, value => Update(current => current with { EdgeMargin = value }), " px");
			var height = BuildSliderRow(Labels.HeightOnTheSide,
				Current.SidePositionPercent, 0, 100, value => Update(current => current with { SidePosition = value }),
				out var displayHeight, "%", commitBeforeRefresh: true);
			var heightHint = height.Children.OfType<StackPanel>().First().Children.OfType<TextBlock>().Last();
			string defaultHint = heightHint.Text;
			bool wasSharingTaskbarEdge = false;
			void UpdateSliders()
			{
				var settings = Latest;
				var edge = IslandWindow.GetRequestedEdge(settings.Position);
				bool sharesEdge = IslandWindow.SharesTaskbarEdge(settings, edge);
				if (sharesEdge != wasSharingTaskbarEdge)
				{
					displayHeight(IslandWindow.GetSidePositionPercent(settings, edge));
					heightHint.Text = sharesEdge
						? GlimbarLocalization.Translate("The taskbar shares this edge, so the island moves to the top.")
						: defaultHint;
					wasSharingTaskbarEdge = sharesEdge;
				}
				SetElementEnabled(margin, settings.Position is IslandPosition.Left or IslandPosition.Right);
				SetElementEnabled(height, !sharesEdge && settings.Position is IslandPosition.LeftEdge or IslandPosition.RightEdge);
			}
			UpdateSliders();

			const string everyScreen = "*every";
			string selectedMonitor = Current.Monitor ?? "";
			var monitor = BuildOptionRow(Labels.Monitor,
				BuildMonitorOptions(selectedMonitor), Current.AllMonitors ? everyScreen : selectedMonitor,
				choice => Update(current => choice == everyScreen
					? current with { AllMonitors = true }
					: current with { AllMonitors = false, Monitor = choice }), 460);
			SetElementEnabled(monitor, Context.MonitorCount > 1 || selectedMonitor.Length > 0 || Current.AllMonitors);
			var hiddenUntilHover = BuildToggleRow(Labels.HiddenUntilHover,
				Current.HiddenUntilHover, Toggle((state, enabled) => state with { HiddenUntilHover = enabled }));
			var showMediaWhenHidden = BuildToggleRow(Labels.ShowMediaWhenHidden,
				Current.ShowMediaWhenHidden, Toggle((state, enabled) => state with { ShowMediaWhenHidden = enabled }), Current.HiddenUntilHover);
			TextBlock showMediaNote = AddRowNote(showMediaWhenHidden,
				"Turn on Hidden until hover to use this.", !Current.HiddenUntilHover);
			SetSettingHelp(showMediaWhenHidden,
				Current.HiddenUntilHover ? null : "Turn on Hidden until hover to use this.");
			var showMediaToggle = showMediaWhenHidden.Children.OfType<ToggleSwitch>().First();
			hiddenUntilHover.Children.OfType<ToggleSwitch>().First().Toggled += enabled =>
			{
				SetElementEnabled(showMediaWhenHidden, enabled);
				showMediaToggle.IsEnabled = enabled;
				showMediaNote.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
				SetSettingHelp(showMediaWhenHidden, enabled ? null : "Turn on Hidden until hover to use this.");
			};
			island.Children.Add(BuildSettingsSection(
				BuildOptionRow(Labels.Position,
					[("Left", "Left"), ("Center", "Center"), ("Right", "Right"), ("LeftEdge", "Left side"), ("RightEdge", "Right side")],
					Current.Position.ToString(), choice =>
					{
						var position = Enum.Parse<IslandPosition>(choice);
						Update(current => current with { Position = position });
						UpdateSliders();
					}, 460),
				margin, height, monitor,
				hiddenUntilHover,
				showMediaWhenHidden,
				BuildSliderRow(Labels.OpenDelay,
					Current.HoverDelayMs, 0, 1500, value => Update(current => current with { HoverDelayMs = value }), " ms"),
				BuildToggleRow(Labels.ReverseScrolling,
					Current.ReverseIslandScroll, Toggle((state, enabled) => state with { ReverseIslandScroll = enabled })),
				BuildOptionRow(Labels.AnimationSpeed,
					[("relaxed", "Relaxed"), ("normal", "Normal"), ("quick", "Quick")], Current.AnimationSpeed,
					choice => Update(current => current with { AnimationSpeed = choice }))));
			return UpdateSliders;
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
				BuildToggleRow(Labels.Downloads,
					Current.ShowDownloadActivity, Toggle((state, enabled) => state with { ShowDownloadActivity = enabled })),
				indicator, sensors));

			island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Now playing"));
			island.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.Lyrics,
					Current.ShowLyrics, Toggle((state, enabled) => state with { ShowLyrics = enabled })),
				BuildToggleRow(Labels.SongTitle,
					Current.TitleInPill, Toggle((state, enabled) => state with { TitleInPill = enabled })),
				BuildMusicSourceFilterPage(Current, Update, Context)));
			var hint = CreateTextBlock("Lyrics come from LRCLIB, a free community library. Songs it doesn't have, and players that don't report where the song is, show no line.",
				_secondaryTextBrush, 11.5);
			hint.Margin = new Thickness(0, 8, 0, 0);
			island.Children.Add(hint);
		}

		private void BuildBatterySettings()
		{
			var island = GetOrCreatePanel("Island");
			island.Children.Add(CreateSectionHeading("Battery"));
			island.Children.Add(BuildSettingsSection(BuildToggleRow(Labels.TimeLeft,
				Current.ShowBatteryEstimate, Toggle((state, enabled) => state with { ShowBatteryEstimate = enabled }))));
		}
	}
}
