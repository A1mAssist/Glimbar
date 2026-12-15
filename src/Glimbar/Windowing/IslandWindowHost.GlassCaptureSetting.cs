using System;
using Glimbar.App;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class GlassCaptureSetting
	{
		public required ToggleSwitch GlassInRecordingsToggle;

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		internal void SyncGlassCaptureToggles(bool enabled)
		{
			foreach (WeakReference<ToggleSwitch> item in _glassCaptureToggles)
			{
				if (item.TryGetTarget(out var target))
				{
					target.SetChecked(enabled, target != GlassInRecordingsToggle);
				}
			}
		}

		internal async void OnGlassCaptureToggled(bool enabled)
		{
			bool permissionMissing = enabled && !BorderlessCapturePermission.IsAccessGranted();
			if (permissionMissing)
			{
				permissionMissing = !(await BorderlessCapturePermission.RequestAccessAsync());
			}
			if (permissionMissing)
			{
				SyncGlassCaptureToggles(false);
				if (ShowBlockingMessageDialog("Glass in screenshots and recordings", "Windows did not allow Glimbar to capture windows without a border. You can allow it in Windows Settings, under Privacy & security, Screenshot borders.", "Open Windows Settings", "OK", false))
				{
					BorderlessCapturePermission.OpenPrivacySettings();
				}
				return;
			}
			UpdateSettings(current => current with { GlassInRecordings = enabled });
			SyncGlassCaptureToggles(enabled);
		}
	}
}
