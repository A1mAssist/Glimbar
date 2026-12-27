using Glimbar.Platform.Windows;
using Windows.Networking.NetworkOperators;
using Windows.System.Power;
using Xunit;

namespace Glimbar.Tests;

public sealed class ControlCenterActionsTests
{
	[Fact]
	public void CastAndProjectOpenDifferentPickersAndReportRejectedShortcuts()
	{
		var keys = new List<ushort>();
		bool Send(ushort key) { keys.Add(key); return key == 'K'; }
		bool Open(ControlAction action) => ControlCenterActions.Open(action, true, () => throw new InvalidOperationException(),
			_ => throw new InvalidOperationException(), Send);
		Assert.True(Open(ControlAction.Cast));
		Assert.False(Open(ControlAction.Project));
		Assert.Equal(new ushort[] { 'K', 'P' }, keys);
	}

	[Theory]
	[InlineData(false, true, "ms-settings:batterysaver")]
	[InlineData(false, false, "ms-settings:powersleep")]
	[InlineData(true, true, "ms-settings:powersleep")]
	public void SettingsDestinationsMatchTheWindowsVersionAndDevice(bool windows11, bool hasBattery, string energy)
	{
		var links = new List<string>();
		bool Open(ControlAction action) => ControlCenterActions.Open(action, windows11, () => hasBattery,
			uri => { links.Add(uri); return true; }, _ => throw new InvalidOperationException());
		Assert.True(Open(ControlAction.MobileHotspot));
		Assert.True(Open(ControlAction.AirplaneMode));
		Assert.True(Open(ControlAction.NearbySharing));
		Assert.True(Open(ControlAction.EnergySaver));
		Assert.False(Open((ControlAction)999));
		Assert.Equal(new[] { "ms-settings:network-mobilehotspot", "ms-settings:network-airplanemode", "ms-settings:crossdevice", energy }, links);
	}

	[Fact]
	public void UnavailableAndReadOnlyQueriesDoNotWriteAndRepeatedTargetsAreIdempotent()
	{
		static bool NeverWrite(bool value) => throw new InvalidOperationException();
		Assert.Equal(default, ControlCenterActions.ApplySetting(true, () => null, NeverWrite));
		Assert.Equal(new ControlActionState(false, true), ControlCenterActions.ApplySetting(null, () => false, NeverWrite));
		Assert.Equal(new ControlActionState(true, true), ControlCenterActions.ApplySetting(true, () => true, NeverWrite));
	}

	[Fact]
	public void NativeToggleRequiresConfirmationAndFallsBackWhenDeniedOrUnchanged()
	{
		var reads = new Queue<bool?>([true, null, false]);
		int writes = 0;
		var changed = ControlCenterActions.ApplySetting(false, reads.Dequeue, value => { writes++; return !value; });
		Assert.Equal(new ControlActionState(false, true), changed);
		Assert.Equal(1, writes);
		Assert.Empty(reads);
		Assert.Equal(new ControlActionState(false, false), ControlCenterActions.ApplySetting(true, () => false, _ => false));
		Assert.Equal(new ControlActionState(false, false), ControlCenterActions.ApplySetting(true, () => false, _ => true, timeoutMs: 0));
	}

	[Fact]
	public void DisabledEnergySaverDoesNotOfferASwitchOrPretendToBeOff()
	{
		Assert.Equal(new ControlActionState(true, false), ControlCenterActions.EnergyState(EnergySaverStatus.On));
		Assert.Equal(new ControlActionState(false, false), ControlCenterActions.EnergyState(EnergySaverStatus.Off));
		Assert.Equal(default, ControlCenterActions.EnergyState(EnergySaverStatus.Disabled));
	}

	[Fact]
	public void OnlyStableHotspotStatesOfferAnInlineToggle()
	{
		Assert.Equal(new ControlActionState(true, true), ControlCenterActions.HotspotState(TetheringOperationalState.On));
		Assert.Equal(new ControlActionState(false, true), ControlCenterActions.HotspotState(TetheringOperationalState.Off));
		Assert.Equal(default, ControlCenterActions.HotspotState(TetheringOperationalState.InTransition));
		Assert.Equal(default, ControlCenterActions.HotspotState(TetheringOperationalState.Unknown));
		Assert.Equal(new ControlActionState(false, false), ControlCenterActions.HotspotState(
			TetheringOperationalState.Off, TetheringOperationStatus.WiFiDeviceOff));
	}
}
