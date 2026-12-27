using System;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Platform.Interop;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using Windows.System.Power;

namespace Glimbar.Platform.Windows;

internal enum ControlAction { MobileHotspot, AirplaneMode, Cast, Project, EnergySaver, NearbySharing }

internal readonly record struct ControlActionState(bool? IsOn, bool CanToggle);

internal static class ControlCenterActions
{
	// Windows registers separate quick actions for battery-equipped PCs and AC-only PCs.
	// The airplane action itself is a button, so use its Settings target for a typed toggle.
	private static readonly WindowsOnOffSetting Airplane = new("SystemSettings_Radio_IsAirplaneModeEnabled_SettingsApp");
	private static readonly WindowsOnOffSetting NearbySharing = new("SystemSettings_SharedExperiences_NearShareQuickAction");
	private static readonly WindowsOnOffSetting BatterySaver = new("SystemSettings_BatterySaver_LandingPage_OverrideControl");
	private static readonly WindowsOnOffSetting AcEnergySaver = new("SystemSettings_PowerAndBattery_EnergySaver_QuickActions_AcOnly");

	public static bool Open(ControlAction action) => Open(action, ShellPanelLauncher.IsWindows11OrLater(), HasBattery,
		ShellPanelLauncher.TryLaunchUri, static key => KeyboardInputSender.TrySendMarkedChord(KeyboardInputSender.LeftWindowsKey, key));

	internal static bool Open(ControlAction action, bool windows11, Func<bool?> hasBattery, Func<string, bool> settings, Func<ushort, bool> shortcut) => action switch
	{
		ControlAction.Cast => shortcut('K'),
		ControlAction.Project => shortcut('P'),
		ControlAction.MobileHotspot => settings("ms-settings:network-mobilehotspot"),
		ControlAction.AirplaneMode => settings("ms-settings:network-airplanemode"),
		ControlAction.NearbySharing => settings("ms-settings:crossdevice"),
		ControlAction.EnergySaver => settings(windows11 || hasBattery() != true ? "ms-settings:powersleep" : "ms-settings:batterysaver"),
		_ => false
	};

	public static Task<ControlActionState> ReadAsync(ControlAction action) => RunAsync(action, null);

	public static Task<ControlActionState> ToggleAsync(ControlAction action, bool enable) => RunAsync(action, enable);

	private static Task<ControlActionState> RunAsync(ControlAction action, bool? enable) => action switch
	{
		ControlAction.MobileHotspot => Task.Run(() => HotspotAsync(enable)),
		ControlAction.AirplaneMode or ControlAction.NearbySharing or ControlAction.EnergySaver => Task.Run(() => RunSetting(action, enable)),
		_ => Task.FromResult(default(ControlActionState))
	};

	private static bool? HasBattery()
	{
		try { return PowerManager.BatteryStatus != BatteryStatus.NotPresent; }
		catch (Exception error)
		{
			PlatformLog.Log($"Battery detection unavailable (0x{error.HResult:X8}).");
			return null;
		}
	}

	private static ControlActionState RunSetting(ControlAction action, bool? enable)
	{
		try
		{
			var setting = action switch
			{
				ControlAction.AirplaneMode => Airplane,
				ControlAction.NearbySharing => NearbySharing,
				ControlAction.EnergySaver => HasBattery() switch { true => BatterySaver, false => AcEnergySaver, _ => null },
				_ => null
			};
			if (setting != null)
			{
				// The shared handler caches native state. Serialize each read/request/confirmation on one worker.
				lock (setting)
				{
					var result = ApplySetting(enable, setting.GetCurrentValue, setting.TrySetValue);
					if (result.IsOn.HasValue) return result;
				}
			}
			return action == ControlAction.EnergySaver ? EnergyState(PowerManager.EnergySaverStatus) : default;
		}
		catch (Exception error)
		{
			PlatformLog.Log($"{action} unavailable (0x{error.HResult:X8}).");
			return default;
		}
	}

	internal static ControlActionState ApplySetting(bool? enable, Func<bool?> read, Func<bool, bool> write, int timeoutMs = 1200)
	{
		if (read() is not bool current) return default;
		if (enable is not bool target || current == target) return new(current, true);
		if (!write(target)) return new(current, false);
		long deadline = Environment.TickCount64 + timeoutMs;
		while (true)
		{
			var confirmed = read();
			if (confirmed == target) return new(confirmed, true);
			if (Environment.TickCount64 >= deadline) return new(confirmed, false);
			Thread.Sleep(50);
		}
	}

	internal static ControlActionState EnergyState(EnergySaverStatus status) => status switch
	{
		EnergySaverStatus.On => new(true, false),
		EnergySaverStatus.Off => new(false, false),
		_ => default
	};

	private static async Task<ControlActionState> HotspotAsync(bool? enable)
	{
		try
		{
			var profile = NetworkInformation.GetInternetConnectionProfile();
			if (profile == null || NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) != TetheringCapability.Enabled)
				return default;
			var manager = NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
			var state = HotspotState(manager.TetheringOperationalState);
			if (!enable.HasValue || !state.CanToggle || state.IsOn == enable) return state;
			var result = enable.Value ? await manager.StartTetheringAsync() : await manager.StopTetheringAsync();
			if (result.Status != TetheringOperationStatus.Success)
				PlatformLog.Log($"Mobile hotspot switch refused: {result.Status}");
			return HotspotState(manager.TetheringOperationalState, result.Status);
		}
		catch (Exception error)
		{
			PlatformLog.Log($"Mobile hotspot unavailable (0x{error.HResult:X8}).");
			return default;
		}
	}

	internal static ControlActionState HotspotState(TetheringOperationalState state, TetheringOperationStatus result = TetheringOperationStatus.Success) => state switch
	{
		TetheringOperationalState.On or TetheringOperationalState.Off => new(state == TetheringOperationalState.On, result == TetheringOperationStatus.Success),
		_ => default
	};
}
