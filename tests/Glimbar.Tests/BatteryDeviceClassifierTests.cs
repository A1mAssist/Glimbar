#nullable enable
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Devices;

namespace Glimbar.Tests;

public sealed class BatteryDeviceClassifierTests
{
	[Theory]
	[InlineData(2, -1, 15, 2, BatteryDevice.Phone)]
	[InlineData(4, 0, 1, 0, BatteryDevice.Audio)]
	[InlineData(5, 0x31, 1, 0, BatteryDevice.Keyboard)]
	[InlineData(5, 0x12, 15, 2, BatteryDevice.Keyboard)]
	[InlineData(5, 0x22, 3, 0, BatteryDevice.Mouse)]
	[InlineData(5, 0x01, 15, 1, BatteryDevice.Controller)]
	[InlineData(5, 0x42, 37, 0, BatteryDevice.Controller)]
	[InlineData(5, -1, 15, 2, BatteryDevice.Mouse)]
	[InlineData(5, 0, 15, 1, BatteryDevice.Keyboard)]
	[InlineData(5, 3, 1, 0, BatteryDevice.Phone)]
	[InlineData(-1, -1, 15, 3, BatteryDevice.Controller)]
	[InlineData(0, 0, 15, 4, BatteryDevice.Controller)]
	[InlineData(0, 0, 15, 5, BatteryDevice.Bluetooth)]
	[InlineData(1, 0x10, 3, -1, BatteryDevice.Audio)]
	[InlineData(-1, -1, 37, 1, BatteryDevice.Audio)]
	[InlineData(-1, -1, -1, -1, BatteryDevice.Bluetooth)]
	public void RecognizedDeviceClassTakesPrecedenceOverAppearance(
		int major, int minor, int category, int subcategory, BatteryDevice expected)
	{
		Assert.Equal(expected, BatteryDeviceClassifier.Classify(majorClass: major, minorClass: minor,
			appearanceCategory: category, appearanceSubcategory: subcategory));
	}

	[Theory]
	[InlineData(0, 3, null)]
	[InlineData(1, 2, null)]
	[InlineData(255, 1, null)]
	[InlineData(2, 0, 5)]
	[InlineData(2, 1, 30)]
	[InlineData(3, 2, 65)]
	[InlineData(254, 3, 100)]
	[InlineData(2, 4, null)]
	public void ControllerBatteryTypeFiltersUnavailableLevels(byte type, byte batteryLevel, int? expected)
	{
		Assert.Equal(expected, BatteryDeviceClassifier.MapLevelToPercent(level: type, status: batteryLevel));
	}

	[Theory]
	[InlineData(null, 100, null)]
	[InlineData(10, null, null)]
	[InlineData(10, 0, null)]
	[InlineData(10, -1, null)]
	[InlineData(int.MinValue, 1, 0)]
	[InlineData(int.MaxValue, 1, 100)]
	[InlineData(int.MaxValue, int.MaxValue, 100)]
	[InlineData(1, 8, 12)]
	[InlineData(3, 8, 38)]
	public void CapacityPercentageClampsAndRoundsMidpointsToEven(int? remaining, int? full, int? expected)
	{
		Assert.Equal(expected, BatteryDeviceClassifier.ComputePercent(remaining, full));
	}
}
