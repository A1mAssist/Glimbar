using System.Windows.Controls;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildCallSettings()
		{
			var calls = GetOrCreatePanel("Panels");
			calls.Children.Add(CreateSectionHeading("Calls"));
			calls.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.CallTimer,
					Current.ShowCallActivity, Toggle((state, enabled) => state with { ShowCallActivity = enabled })),
				BuildToggleRow(Labels.MicrophoneHUD,
					Current.ShowMicHud, Toggle((state, enabled) => state with { ShowMicHud = enabled })),
				BuildToggleRow(Labels.CallTab,
					Current.CameraEnabled, Toggle((state, enabled) => state with { CameraEnabled = enabled })),
				BuildToggleRow(Labels.MeetingClock,
					Current.MeetingCountdown, Toggle((state, enabled) => state with { MeetingCountdown = enabled }))));
		}

		private void BuildStreamingSettings()
		{
			var streaming = GetOrCreatePanel("Streaming");
			BuildChatChannelSettings(streaming, Current, Update);
			streaming.Children.Add(CreateSectionHeading("OBS Studio"));
			streaming.Children.Add(BuildObsSettingsSection());
			BuildChatAppearanceSettings(streaming, Current, Update);
		}

		private Border BuildObsSettingsSection()
		{
			bool obsEnabled = Current.ObsEnabled;
			bool useObsSettings = Current.ObsAuto;
			Grid? status = null;
			Grid? automaticConfiguration = null;
			Grid? port = null;
			Grid? password = null;

			void RefreshObsRows()
			{
				bool manualConfiguration = obsEnabled && !useObsSettings;
				SetElementEnabled(status, obsEnabled);
				SetElementEnabled(automaticConfiguration, obsEnabled);
				SetElementEnabled(port, manualConfiguration);
				SetElementEnabled(password, manualConfiguration);
			}

			var connect = BuildToggleRow(Labels.ConnectToOBS,
				obsEnabled, enabled =>
				{
					Update(current => current with { ObsEnabled = enabled });
					obsEnabled = enabled;
					RefreshObsRows();
					return enabled;
				});
			status = BuildObsStatusRow();
			automaticConfiguration = BuildToggleRow(Labels.UseObsSettings,
				useObsSettings, enabled =>
				{
					Update(current => current with { ObsAuto = enabled });
					useObsSettings = enabled;
					RefreshObsRows();
					return enabled;
				});
			port = BuildNumberFieldRow(Labels.ObsPort,
				Current.ObsPort, 1, 65535, value => Update(current => current with { ObsPort = value }));
			password = BuildPasswordRow(Labels.ObsPassword,
				Current.ObsPassword, value => Update(current => current with { ObsPassword = value }));

			RefreshObsRows();
			return BuildSettingsSection(connect, status, automaticConfiguration, port, password);
		}
	}
}
