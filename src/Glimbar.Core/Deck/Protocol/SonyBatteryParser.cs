using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.Deck.Protocol;

public static class SonyBatteryParser
{
	public const string SonyVendorId = "054C";

	public static readonly HashSet<int> DualSenseProductIds = new HashSet<int> { 3302, 3570 };

	public static readonly HashSet<int> DualShock4ProductIds = new HashSet<int> { 1476, 2508 };

	public static (int Percent, bool Charging)? Parse(int productId, ReadOnlySpan<byte> report)
	{
		if (report.Length == 0)
		{
			return null;
		}
		if (DualSenseProductIds.Contains(productId))
		{
			int batteryOffset = report[0] switch
			{
				1 => 53,
				49 => 54,
				_ => -1,
			};
			if (batteryOffset < 0 || report.Length <= batteryOffset)
			{
				return null;
			}
			int rawLevel = report[batteryOffset] & 0xF;
			int chargeStatus = report[batteryOffset] >> 4;
			return (Percent: Math.Min(100, rawLevel * 10 + 5), Charging: chargeStatus is 1 or 2);
		}
		if (DualShock4ProductIds.Contains(productId))
		{
			if (report[0] != 1 || report.Length <= 30)
			{
				return null;
			}
			byte batteryStatus = report[30];
			bool cableConnected = (batteryStatus & 0x10) != 0;
			int rawLevel = batteryStatus & 0xF;
			return (Percent: Math.Min(100, rawLevel * 100 / (cableConnected ? 11 : 10)),
				Charging: cableConnected && rawLevel < 11);
		}
		return null;
	}

	public static int ExtractProductId(string name)
	{
		int productMarker = name.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
		if (productMarker < 0 || productMarker + 8 > name.Length || !int.TryParse(name.AsSpan(productMarker + 4, 4), NumberStyles.HexNumber, null, out var productId))
		{
			return -1;
		}
		return productId;
	}
}
