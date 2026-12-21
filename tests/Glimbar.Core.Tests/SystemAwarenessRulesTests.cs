using Glimbar.Core.Devices;
using Glimbar.Core.Displays;
using Glimbar.Core.Input;
using Glimbar.Core.Protocol;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class SystemAwarenessRulesTests
{
	[Fact]
	public void LowBatteryAlertsOncePerDropAndResetsAfterChargingOrRecovery()
	{
		var policy = new PeripheralBatteryAlertPolicy();
		Assert.False(policy.Observe("mouse", 60, false));
		Assert.False(policy.Observe("mouse", 20, false));
		Assert.True(policy.Observe("mouse", 20, false));
		Assert.False(policy.Observe("mouse", 19, false));
		Assert.False(policy.Observe("mouse", 15, false));
		Assert.False(policy.Observe("mouse", 26, false));
		Assert.False(policy.Observe("mouse", 18, false));
		Assert.True(policy.Observe("mouse", 18, false));
		Assert.False(policy.Observe("mouse", 10, true));
		Assert.False(policy.Observe("mouse", 10, false));
		Assert.True(policy.Observe("mouse", 10, false));
		Assert.False(policy.Observe("keyboard", null, false));
	}

	[Fact]
	public void ASingleZeroFromASleepingDongleDoesNotRaiseALowBatteryAlert()
	{
		var policy = new PeripheralBatteryAlertPolicy();
		Assert.False(policy.Observe("razer", 0, false));
		Assert.False(policy.Observe("razer", 63, false));
		Assert.False(policy.Observe("razer", 0, false));
		Assert.False(policy.Observe("razer", 50, false));
	}

	[Fact]
	public void UsbVolumeTextNamesTheDriveAndSize()
	{
		Assert.Equal("SanDisk (E:) · 32 GB", UsbVolumeText.Format(" SanDisk ", 'e', 32L * 1073741824L));
		Assert.Equal("USB drive (F:)", UsbVolumeText.Format("", 'F', 0));
		Assert.Equal("Stick (G:) · 512 MB", UsbVolumeText.Format("Stick", 'G', 512L * 1048576L));
	}

	[Fact]
	public void InputSwitchDescribesLayoutAndChineseModeChanges()
	{
		var start = new InputSwitchState(0x08040804, false, true);
		var mode = new InputSwitchState(0x08040804, true, true);
		Assert.True(InputSwitchNotice.TryDescribe(start, mode, "Chinese (Simplified, China)", true, true, out var modeNotice));
		Assert.Equal("Chinese (Simplified, China)", modeNotice.Text);
		Assert.Equal("中", modeNotice.Badge);
		Assert.True(InputSwitchNotice.TryDescribe(mode, start, "微软拼音", true, true, out var imeModeNotice));
		Assert.Equal("微软拼音", imeModeNotice.Text);
		Assert.Equal("英", imeModeNotice.Badge);
		Assert.False(InputSwitchNotice.TryDescribe(start, start, "Chinese (Simplified, China)", true, true, out _));
		Assert.False(InputSwitchNotice.TryDescribe(start, mode, "Chinese (Simplified, China)", true, false, out _));
		var unknown = new InputSwitchState(0x08040804, null, true);
		Assert.False(InputSwitchNotice.TryDescribe(unknown, mode, "微软拼音", true, true, out _));
		Assert.False(InputSwitchNotice.TryDescribe(unknown, start, "微软拼音", true, true, out _));
		Assert.False(InputSwitchNotice.TryDescribe(mode, unknown, "微软拼音", true, true, out _));
		var other = new InputSwitchState(0x04090409, null, false);
		Assert.True(InputSwitchNotice.TryDescribe(mode, other, "English (United States)", true, true, out var layoutNotice));
		Assert.Equal("English (United States)", layoutNotice.Text);
		Assert.Equal("ENG", layoutNotice.Badge);
	}

	[Fact]
	public void InputSwitchBadgeUsesLanguageCodeAndLeavesUnknownChineseModeForFallback()
	{
		var english = new InputSwitchState(0x04090409, null, false);
		var japanese = new InputSwitchState(0x04110411, null, false);
		Assert.True(InputSwitchNotice.TryDescribe(english, japanese, "Japanese (Japan)", true, true, out var japaneseNotice));
		Assert.Equal("Japanese (Japan)", japaneseNotice.Text);
		Assert.Equal("JPN", japaneseNotice.Badge);

		var chinesePending = new InputSwitchState(0x08040804, null, true);
		Assert.True(InputSwitchNotice.TryDescribe(english, chinesePending, "微软拼音", true, true, out var pendingNotice));
		Assert.Equal("微软拼音", pendingNotice.Text);
		Assert.Equal("", pendingNotice.Badge);

		var bareMode = new InputSwitchState(0x08040804, true, true);
		var modeOff = new InputSwitchState(0x08040804, false, true);
		Assert.True(InputSwitchNotice.TryDescribe(modeOff, bareMode, "", false, true, out var bareNotice));
		Assert.Equal("", bareNotice.Text);
		Assert.Equal("中", bareNotice.Badge);
	}

	[Fact]
	public void InputSwitchWaitsForChineseModeBeforeShowingLayoutChange()
	{
		var english = new InputSwitchState(0x04090409, null, false);
		var chinesePending = new InputSwitchState(0x08040804, null, true);
		var chinese = new InputSwitchState(0x08040804, true, true);

		Assert.True(InputSwitchNotice.IsAwaitingChineseMode(english, chinesePending, true));
		Assert.False(InputSwitchNotice.IsAwaitingChineseMode(english, chinesePending, false));
		Assert.False(InputSwitchNotice.IsAwaitingChineseMode(english, chinese, true));
		Assert.False(InputSwitchNotice.IsAwaitingChineseMode(chinesePending, chinesePending, true));

		Assert.True(InputSwitchNotice.TryDescribe(english, chinese, "微软拼音", true, true, out var readyNotice));
		Assert.Equal("微软拼音", readyNotice.Text);
		Assert.Equal("中", readyNotice.Badge);
	}

	[Fact]
	public void BrightnessKeyStepsStayWithinRange()
	{
		Assert.Equal(60, BrightnessKeyLevel.Apply(50, true));
		Assert.Equal(40, BrightnessKeyLevel.Apply(50, false));
		Assert.Equal(100, BrightnessKeyLevel.Apply(98, true));
		Assert.Equal(0, BrightnessKeyLevel.Apply(4, false));
	}

	[Fact]
	public void RazerBatteryScanOnlyAdmitsCataloguedBatteryPeripherals()
	{
		Assert.True(RazerPeripheralCatalog.TryResolve(@"\\?\hid#vid_1532&pid_00b8&mi_01#7&1", out RazerPeripheralCatalog.Entry mouse));
		Assert.Equal("Razer Viper V3 HyperSpeed", mouse.Name);
		Assert.Equal(BatteryDevice.Mouse, mouse.Kind);
		Assert.Equal((byte)0x1F, mouse.TransactionId);
		Assert.False(mouse.SupportsCharging);

		Assert.True(RazerPeripheralCatalog.TryResolve(@"\\?\hid#vid_1532&pid_02b3&mi_00", out RazerPeripheralCatalog.Entry keyboard));
		Assert.Equal(BatteryDevice.Keyboard, keyboard.Kind);
		Assert.Equal((byte)0x1F, keyboard.TransactionId);
		Assert.True(keyboard.SupportsCharging);

		Assert.True(RazerPeripheralCatalog.TryGet(0x00AA, out RazerPeripheralCatalog.Entry basilisk));
		Assert.Equal((byte)0x3F, basilisk.TransactionId);
		Assert.True(basilisk.SupportsCharging);

		// Blade controllers, laptop chassis and mains-powered keyboards answer the same
		// command family but have no battery.
		Assert.False(RazerPeripheralCatalog.TryResolve(@"\\?\hid#vid_1532&pid_02c6&mi_01", out _));
		Assert.False(RazerPeripheralCatalog.TryGet(0x02C5, out _));
		Assert.False(RazerPeripheralCatalog.TryGet(0x02A6, out _));
		Assert.False(RazerPeripheralCatalog.TryResolve(@"\\?\hid#vid_1532&pid_0f4e", out _));
	}

	[Fact]
	public void RazerBatteryReplyMustEchoTheRequestAndCarryAValidChecksum()
	{
		byte[] request = RazerReportCodec.CreateRequest(0x1F, 2, RazerReportCodec.BatteryCommandClass, RazerReportCodec.BatteryLevelCommand);
		byte[] reply = new byte[RazerReportCodec.ReportLength];
		reply[1] = (byte)RazerStatus.Done;
		reply[2] = 0x1F;
		reply[6] = 2;
		reply[7] = RazerReportCodec.BatteryCommandClass;
		reply[8] = RazerReportCodec.BatteryLevelCommand;
		reply[10] = 254;
		reply[89] = RazerReportCodec.ComputeChecksum(reply);
		Assert.True(RazerReportCodec.MatchesResponse(request, reply));
		Assert.Equal(99, RazerReportCodec.GetBatteryPercent(RazerReportCodec.TryParseAnswer(reply)!.Value));
		byte[] fullArguments = new byte[80];
		fullArguments[1] = 255;
		Assert.Equal(100, RazerReportCodec.GetBatteryPercent(new RazerAnswer(RazerStatus.Done, 7, 128, fullArguments)));

		// Some firmware folds the transaction id into the checksum range.
		byte checksum = 0;
		for (int index = 2; index < 89; index++)
		{
			checksum ^= reply[index];
		}
		reply[89] = checksum;
		Assert.True(RazerReportCodec.MatchesResponse(request, reply));

		reply[8] = RazerReportCodec.ChargingStatusCommand;
		reply[89] = RazerReportCodec.ComputeChecksum(reply);
		Assert.False(RazerReportCodec.MatchesResponse(request, reply));
		reply[8] = RazerReportCodec.BatteryLevelCommand;
		reply[89] ^= 0xFF;
		Assert.False(RazerReportCodec.MatchesResponse(request, reply));
	}
}
