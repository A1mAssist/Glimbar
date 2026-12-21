using System;
using Glimbar.Core.Devices;

namespace Glimbar.Core.Protocol;

public static class RazerReportCodec
{
	public const int ReportLength = 91;

	public const byte BatteryCommandClass = 7;

	public const byte BatteryLevelCommand = 128;

	public const byte ChargingStatusCommand = 132;

	public static byte[] CreateRequest(byte transactionId, byte dataSize, byte commandClass, byte commandId, ReadOnlySpan<byte> arguments = default)
	{
		byte[] array = new byte[ReportLength];
		array[2] = transactionId;
		array[6] = dataSize;
		array[7] = commandClass;
		array[8] = commandId;
		arguments.CopyTo(array.AsSpan(9));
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

	// Some firmware folds the transaction id into the reply checksum.
	private static bool IsAcceptedChecksum(ReadOnlySpan<byte> report)
	{
		if (report.Length != ReportLength) return false;
		if (report[89] == ComputeChecksum(report)) return true;
		byte checksum = report[2];
		for (int index = 3; index < 89; index++)
		{
			checksum ^= report[index];
		}
		return report[89] == checksum;
	}

	/// <summary>A reply only counts when it carries a valid checksum and echoes this request's transaction, class and command.</summary>
	public static bool MatchesResponse(ReadOnlySpan<byte> request, ReadOnlySpan<byte> response)
	{
		return request.Length == ReportLength && response.Length == ReportLength
			&& (response[2] == request[2] || request[2] == 255)
			&& response[3] == request[3] && response[4] == request[4]
			&& response[7] == request[7] && response[8] == request[8]
			&& IsAcceptedChecksum(response);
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
		// Same truncating scale OpenSynapse uses for Razer's 0..255 raw battery value.
		return answer.Arguments[1] * 100 / 255;
	}

	public static bool IsCharging(RazerAnswer answer)
	{
		return answer.Arguments[1] != 0;
	}
}
