using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public static class BatteryDeviceClassifier
{
	private const int PhoneClass = 2;
	private const int AudioClass = 4;
	private const int PeripheralClass = 5;
	private const int KeyboardFlag = 0x10;
	private const int MouseFlag = 0x20;
	private const int PeripheralTypeMask = 0x0F;

	public static BatteryDevice Classify(int majorClass, int minorClass, int appearanceCategory, int appearanceSubcategory)
	{
		// A recognized classic Bluetooth class wins over the LE appearance.
		switch (majorClass)
		{
			case PhoneClass:
				return BatteryDevice.Phone;
			case AudioClass:
				return BatteryDevice.Audio;
			case PeripheralClass when minorClass >= 0:
				if ((minorClass & KeyboardFlag) != 0)
					return BatteryDevice.Keyboard;
				if ((minorClass & MouseFlag) != 0)
					return BatteryDevice.Mouse;
				if ((minorClass & PeripheralTypeMask) is 1 or 2)
					return BatteryDevice.Controller;
				break;
		}

		return (appearanceCategory, appearanceSubcategory) switch
		{
			(1, _) => BatteryDevice.Phone,
			(3 or 37, _) => BatteryDevice.Audio,
			(15, 1) => BatteryDevice.Keyboard,
			(15, 2) => BatteryDevice.Mouse,
			(15, 3 or 4) => BatteryDevice.Controller,
			_ => BatteryDevice.Bluetooth
		};
	}

	// XInput supplies the battery type as level and the charge level as status.
	public static int? MapLevelToPercent(byte level, byte status)
	{
		if (level is 0 or 1 or byte.MaxValue)
			return null;

		return status switch
		{
			0 => 5,
			1 => 30,
			2 => 65,
			3 => 100,
			_ => null
		};
	}

	public static int? ComputePercent(int? remaining, int? full)
	{
		if (remaining is null || full is null or <= 0)
			return null;

		double percent = remaining.Value * 100.0 / full.Value;
		return (int)Math.Round(Math.Clamp(percent, 0.0, 100.0));
	}
}
