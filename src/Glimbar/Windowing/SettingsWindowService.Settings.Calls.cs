using System.Windows.Controls;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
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
}
