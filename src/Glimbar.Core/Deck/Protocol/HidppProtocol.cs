using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public static class HidppProtocol
{
	public const byte ReportId = 17;

	public const int ReportLength = 20;

	public const byte InvalidFeatureIndex = byte.MaxValue;

	public const byte ReceiverDeviceIndex = byte.MaxValue;

	public const byte SoftwareId = 10;

	public const ushort RootFeatureIndex = 0;

	public const ushort DeviceNameFeatureId = 5;

	public const ushort BatteryLevelFeatureId = 4096;

	public const ushort BatteryVoltageFeatureId = 4097;

	public const ushort UnifiedBatteryFeatureId = 4100;

	public static readonly ushort[] BatteryFeatureIds = new ushort[3] { 4100, 4096, 4097 };

	private static readonly (int MilliVolts, int Percent)[] _voltageToPercentTable = new (int, int)[13]
	{
		(4186, 100),
		(4067, 90),
		(3989, 80),
		(3922, 70),
		(3859, 60),
		(3811, 50),
		(3778, 40),
		(3751, 30),
		(3717, 20),
		(3671, 10),
		(3646, 5),
		(3579, 2),
		(3500, 0)
	};

	public static byte[] BuildReport(byte deviceIndex, byte featureIndex, byte functionIndex, params byte[] parameters)
	{
		byte[] report = new byte[20]
		{
			17,
			deviceIndex,
			featureIndex,
			(byte)((functionIndex << 4) | 0xA),
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0,
			0
		};
		parameters.AsSpan(0, Math.Min(parameters.Length, 16)).CopyTo(report.AsSpan(4));
		return report;
	}

	public static byte[] BuildShortReport(byte deviceIndex, ushort value)
	{
		return BuildReport(deviceIndex, 0, 0, (byte)(value >> 8), (byte)value);
	}

	public static HidppAnswer? TryParseAnswer(ReadOnlySpan<byte> report)
	{
		if (report.Length < 20 || report[0] != 17)
		{
			return null;
		}
		if (report[2] == byte.MaxValue)
		{
			if ((report[4] & 0xF) != 10)
			{
				return null;
			}
			return new HidppAnswer(report[1], report[3], (byte)(report[4] >> 4), 10, Array.Empty<byte>(), true, report[5]);
		}
		if ((report[3] & 0xF) != 10)
		{
			return null;
		}
		return new HidppAnswer(report[1], report[2], (byte)(report[3] >> 4), 10, report.Slice(4, 16).ToArray(), false, 0);
	}

	public static (int Percent, bool Charging)? TryParseBattery(ushort featureId, byte[] payload)
	{
		switch (featureId)
		{
			case UnifiedBatteryFeatureId:
				{
					if (payload[0] > 100)
					{
						return null;
					}
					return (Percent: payload[0], Charging: payload[2] is >= 1 and <= 3);
				}
			case BatteryLevelFeatureId:
				{
					if (payload[0] is > 100 or 0)
					{
						return null;
					}
					return (Percent: payload[0], Charging: payload[2] is >= 1 and <= 4);
				}
			case BatteryVoltageFeatureId:
				{
					int millivolts = (payload[0] << 8) | payload[1];
					if (millivolts == 0)
					{
						return null;
					}
					return (Percent: VoltageToPercent(millivolts), Charging: (payload[2] & 0x80) != 0);
				}
			default:
				return null;
		}
	}

	public static int VoltageToPercent(int millivolts)
	{
		if (millivolts >= _voltageToPercentTable[0].MilliVolts)
		{
			return 100;
		}
		for (int index = 1; index < _voltageToPercentTable.Length; index++)
		{
			var upper = _voltageToPercentTable[index - 1];
			var lower = _voltageToPercentTable[index];
			if (millivolts >= lower.MilliVolts)
			{
				return (int)Math.Round(lower.Percent + (double)((upper.Percent - lower.Percent) * (millivolts - lower.MilliVolts))
					/ (upper.MilliVolts - lower.MilliVolts));
			}
		}
		return 0;
	}

	public static BatteryDevice GetDeviceKind(byte deviceType)
	{
		switch (deviceType)
		{
			case 0:
			case 2:
				return BatteryDevice.Keyboard;
			case 3:
			case 4:
			case 5:
				return BatteryDevice.Mouse;
			case 8:
				return BatteryDevice.Audio;
			case 10:
			case 11:
			case 12:
				return BatteryDevice.Controller;
			default:
				return BatteryDevice.Other;
		}
	}
}
