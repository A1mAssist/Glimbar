using System;
using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public static class AppleBatteryParser
{
	public const ushort AppleCompanyId = 76;

	private const byte _reportType = 7;

	public static readonly HashSet<ushort> AppleProductIds = new HashSet<ushort> { 8198, 8201, 8202, 8204, 8215, 8223, 8229 };

	public static AppleBattery? ParseReport(ReadOnlySpan<byte> reportData)
	{
		if (reportData.Length < 8 || reportData[0] != 7)
		{
			return null;
		}
		ushort model = (ushort)(reportData[3] | (reportData[4] << 8));
		bool leftInHighNibble = ((reportData[5] >> 4) & 2) == 0;
		int highNibble = reportData[6] >> 4;
		int lowNibble = reportData[6] & 0xF;
		int? leftLevel = DecodeLevel(leftInHighNibble ? highNibble : lowNibble);
		int? rightLevel = DecodeLevel(leftInHighNibble ? lowNibble : highNibble);
		bool charging = ((reportData[7] >> 4) & 3) != 0;
		int? caseLevel = DecodeLevel(reportData[7] & 0xF);
		if (AppleProductIds.Contains(model))
		{
			int? combinedLevel = leftLevel is int left && rightLevel is int right
				? Math.Max(left, right) : leftLevel ?? rightLevel;
			return new AppleBattery(model, combinedLevel, null, null, charging);
		}
		return new AppleBattery(model, leftLevel, rightLevel, caseLevel, charging);
	}

	private static int? DecodeLevel(int rawLevel)
	{
		if (rawLevel <= 10)
		{
			return rawLevel * 10;
		}
		return null;
	}
}
