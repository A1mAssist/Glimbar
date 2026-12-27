namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private void BuildActivitySettings()
	{
		var page = GetOrCreatePanel("Activities");
		var sensors = BuildSensorPrivacyPage(Current, Update, Context);
		SetSectionExpanded(sensors, Current.ShowPrivacyIndicator);
		var indicator = BuildToggleRow(Labels.SensorIndicator, Current.ShowPrivacyIndicator, enabled =>
		{
			Update(current => current with { ShowPrivacyIndicator = enabled });
			SetSectionExpanded(sensors, enabled);
			return enabled;
		});
		page.Children.Add(CreateSectionHeading("Activity alerts"));
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.ActivityManager,
				Current.ActivityManagerEnabled, Toggle((state, enabled) => state with { ActivityManagerEnabled = enabled })),
			BuildToggleRow(Labels.Downloads,
				Current.ShowDownloadActivity, Toggle((state, enabled) => state with { ShowDownloadActivity = enabled })),
			indicator, sensors));

		page.Children.Add(CreateSectionHeading("Screen feedback"));
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.Volume, Current.ShowVolumeHud,
				Toggle((state, enabled) => state with { ShowVolumeHud = enabled })),
			BuildToggleRow(Labels.VolumePopup(Current.ReplaceVolumeFlyout && Context.IsVolumeFlyoutHidden?.Invoke() == false), Current.ReplaceVolumeFlyout,
				Toggle((state, enabled) => state with { ReplaceVolumeFlyout = enabled })),
			BuildToggleRow(Labels.Brightness, Current.ShowBrightnessHud,
				Toggle((state, enabled) => state with { ShowBrightnessHud = enabled })),
			BuildToggleRow(Labels.InputSwitcher,
				Current.ShowInputSwitchHud, Toggle((state, enabled) => state with { ShowInputSwitchHud = enabled })),
			BuildToggleRow(Labels.CapsLockAndNumLock,
				Current.ShowLockKeysHud, Toggle((state, enabled) => state with { ShowLockKeysHud = enabled }))));

		page.Children.Add(CreateSectionHeading("Devices and power"));
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.Battery, Current.ShowBatteryHud,
				Toggle((state, enabled) => state with { ShowBatteryHud = enabled })),
			BuildToggleRow(Labels.TimeLeft,
				Current.ShowBatteryEstimate, Toggle((state, enabled) => state with { ShowBatteryEstimate = enabled })),
			BuildToggleRow(Labels.BluetoothDevices,
				Current.ShowBluetoothHud, Toggle((state, enabled) => state with { ShowBluetoothHud = enabled })),
			BuildToggleRow(Labels.PeripheralLowBattery,
				Current.ShowPeripheralLowBatteryHud, Toggle((state, enabled) => state with { ShowPeripheralLowBatteryHud = enabled })),
			BuildToggleRow(Labels.UsbDevices,
				Current.ShowUsbHud, Toggle((state, enabled) => state with { ShowUsbHud = enabled }))));

		page.Children.Add(CreateSectionHeading("Now playing"));
		page.Children.Add(BuildSettingsSection(
			BuildToggleRow(Labels.AutoSwitchHeadphones, Current.AutoSwitchHeadphones,
				Toggle((state, enabled) => state with { AutoSwitchHeadphones = enabled })),
			BuildToggleRow(Labels.Lyrics,
				Current.ShowLyrics, Toggle((state, enabled) => state with { ShowLyrics = enabled })),
			BuildToggleRow(Labels.SongTitle,
				Current.TitleInPill, Toggle((state, enabled) => state with { TitleInPill = enabled })),
			BuildMusicSourceFilterPage(Current, Update, Context)));
	}
}
