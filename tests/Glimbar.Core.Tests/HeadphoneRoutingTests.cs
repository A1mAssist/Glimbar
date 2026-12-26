using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class HeadphoneRoutingTests
{
	private static readonly PlaybackEndpoint Speakers = new("speakers", 1);
	private static readonly PlaybackEndpoint Hdmi = new("hdmi", 9);
	private static readonly PlaybackEndpoint Stereo = new("stereo", 3);
	private static readonly PlaybackEndpoint Headset = new("headset", 5);
	private readonly HeadphoneRouting _routing = new();
	private readonly List<string> _switches = [];

	private void Observe(string current, params PlaybackEndpoint[] active) =>
		_routing.Observe(active, current, 0, Switch);

	private bool Switch(string id)
	{
		_switches.Add(id);
		return true;
	}

	[Fact]
	public void ExistingOutputsWakeAndNonHeadphoneArrivalsDoNotTakeOver()
	{
		Observe("speakers", Speakers, Stereo);
		Observe("speakers", Speakers, Stereo, Hdmi);
		_routing.Observe([Speakers, Stereo, Hdmi, Headset], "speakers", 0, Switch, resuming: true);
		Observe("speakers", Speakers, Stereo, Hdmi, Headset);
		Assert.Empty(_switches);
	}

	[Fact]
	public void StereoWinsTheArrivalBurstAndReturnsOnceEvenIfWindowsFallsBackFirst()
	{
		Observe("speakers", Speakers, Hdmi);
		Observe("speakers", Headset, Stereo, Speakers, Hdmi);
		Observe("stereo", Stereo, Headset, Speakers, Hdmi);
		Observe("hdmi", Speakers, Hdmi);
		Observe("speakers", Speakers, Hdmi);
		Assert.Equal(["stereo", "speakers"], _switches);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ManualChoiceCancelsRestoreIncludingCoalescedRemoval(bool inIsland)
	{
		Observe("speakers", Speakers, Hdmi);
		Observe("speakers", Speakers, Hdmi, Stereo);
		if (!inIsland) Observe("hdmi", Speakers, Hdmi, Stereo);
		_routing.Observe([Speakers, Hdmi], "hdmi", inIsland ? 1 : 0, Switch);
		Assert.Equal(["stereo"], _switches);
	}

	[Fact]
	public void LateBluetoothProfilesCannotDowngradeStereoOrUndoAManualChoice()
	{
		var id = Guid.NewGuid();
		var stereo = Stereo with { Container = id };
		var calls = Headset with { Container = id };
		Observe("speakers", Speakers);
		Observe("speakers", Speakers, stereo);
		Observe("stereo", Speakers, stereo, calls);
		Observe("speakers", Speakers, stereo);
		Observe("speakers", Speakers, stereo, calls);
		Observe("speakers", Speakers);
		Observe("speakers", Speakers, calls);
		Observe("headset", Speakers, calls, stereo);
		Assert.Equal(["stereo", "headset", "stereo"], _switches);
	}

	[Fact]
	public void SelectingTheSameDeviceCancelsRestorationButNotTheNextConnection()
	{
		Observe("speakers", Speakers, Hdmi);
		Observe("speakers", Speakers, Hdmi, Stereo);
		_routing.Observe([Speakers, Hdmi, Stereo], "stereo", 1, Switch);
		_routing.Observe([Speakers, Hdmi], "hdmi", 1, Switch);
		_routing.Observe([Speakers, Hdmi, Stereo], "hdmi", 1, Switch);
		Assert.Equal(["stereo", "stereo"], _switches);
	}

	[Fact]
	public void WindowsSelectingTheHeadphonesBeforeTheNotificationStillRemembersTheOutput()
	{
		Observe("speakers", Speakers, Hdmi);
		Observe("stereo", Speakers, Hdmi, Stereo);
		Observe("hdmi", Speakers, Hdmi);
		Assert.Equal(["speakers"], _switches);
	}

	[Fact]
	public void ARejectedSwitchOrMissingPreviousOutputNeverCausesAWriteOnDisconnect()
	{
		Observe("speakers", Speakers, Hdmi);
		_routing.Observe([Speakers, Hdmi, Headset], "speakers", 0, _ => false);
		Observe("hdmi", Speakers, Hdmi);
		Assert.Empty(_switches);
		Observe("hdmi", Speakers, Hdmi, Headset);
		Observe("speakers", Speakers);
		Assert.Equal(["headset"], _switches);
	}

	[Fact]
	public void MultipleHeadphonesRestoreTheMostRecentAvailableOutput()
	{
		Observe("speakers", Speakers);
		Observe("speakers", Speakers, Headset);
		Observe("headset", Speakers, Headset, Stereo);
		Observe("stereo", Speakers, Headset);
		Observe("headset", Speakers);
		Assert.Equal(["headset", "stereo", "headset", "speakers"], _switches);
	}

	[Fact]
	public void PairedProfilesShareOnlyTheirPhysicalDeviceAndKeepTheOperationKey()
	{
		Guid container = Guid.NewGuid();
		var le = new PairedDevice("le", "Pods", true, BatteryDevice.Bluetooth, container);
		var classic = new PairedDevice("classic", "Pods", false, BatteryDevice.Audio, container, true);
		var merged = PairedDeviceMerge.Merge([le, classic, le with { Id = "other", Container = Guid.Empty }]);
		Assert.Equal(2, merged.Count);
		Assert.True(merged[0].Connected && merged[0].Switchable);
		Assert.Equal(BatteryDevice.Audio, merged[0].Kind);
		Assert.Equal(classic.Key, merged[0].Key);
		Assert.Equal("other", merged[1].Key);
	}
}
