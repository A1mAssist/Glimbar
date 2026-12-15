using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Deck.Protocol;

public static class RazerReportCodec
{
	public const int ReportLength = 91;

	public const byte BatteryCommandClass = 7;

	public const byte BatteryLevelCommand = 128;

	public const byte ChargingStatusCommand = 132;

	public static readonly byte[] FallbackTransactionIds = new byte[3] { 31, 255, 63 };

	public static byte[] CreateRequest(byte commandClass, byte commandId, byte subCommand, byte dataSize = 2)
	{
		byte[] array = new byte[91];
		array[2] = commandClass;
		array[6] = dataSize;
		array[7] = commandId;
		array[8] = subCommand;
		array[89] = ComputeChecksum(array);
		return array;
	}

	public static byte ComputeChecksum(ReadOnlySpan<byte> report)
	{
		byte number = 0;
		for (int index = 3; index < 89; index++)
		{
			number ^= report[index];
		}
		return number;
	}

	public static RazerAnswer? TryParseAnswer(ReadOnlySpan<byte> report)
	{
		if (report.Length < 91)
		{
			return null;
		}
		return new RazerAnswer((RazerStatus)report[1], report[7], report[8], report.Slice(9, 80).ToArray());
	}

	public static int GetBatteryPercent(RazerAnswer answer)
	{
		return (int)Math.Round((double)(answer.Arguments[1] * 100) / 255.0);
	}

	public static bool IsCharging(RazerAnswer answer)
	{
		return answer.Arguments[1] != 0;
	}
}
