using System;
using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public static class NightLightRegistryReader
{
	private const string StateKey = "windows.data.bluelightreduction.bluelightreductionstate";
	private const string PerDeviceKey = "windows.data.bluelightreduction.bluelightreductionstateperdevice";

	private static ReadOnlySpan<byte> Header => [67, 66, 1, 0];
	private static ReadOnlySpan<byte> StateHeader => [10, 2, 1, 0];
	private static ReadOnlySpan<byte> TimestampHeader => [42, 6];
	private static ReadOnlySpan<byte> DataHeader => [42, 43, 14];
	private static ReadOnlySpan<byte> OnMarker => [16, 0];

	public static NightLightRecord? ParseRecord(ReadOnlySpan<byte> blob)
	{
		int offset = 0;
		if (!ConsumeHeader(blob, ref offset, Header)
			|| !ConsumeHeader(blob, ref offset, StateHeader)
			|| !ConsumeHeader(blob, ref offset, TimestampHeader)
			|| ReadVarInt(blob, ref offset) is not long writtenAt
			|| !ConsumeHeader(blob, ref offset, DataHeader)
			|| ReadVarInt(blob, ref offset) is not long payloadLength
			|| payloadLength > blob.Length - offset)
		{
			return null;
		}

		ReadOnlySpan<byte> payload = blob.Slice(offset, (int)payloadLength);
		if (!payload.StartsWith(Header))
		{
			return null;
		}
		return new NightLightRecord(payload[Header.Length..].StartsWith(OnMarker), writtenAt);
	}

	public static NightLightRecord? SortRegistryKeys(IEnumerable<byte[]?> records)
	{
		NightLightRecord? latest = null;
		foreach (byte[]? blob in records)
		{
			if (blob is null || ParseRecord(blob) is not { } record)
			{
				continue;
			}
			if (latest is null || record.WrittenAt > latest.Value.WrittenAt)
			{
				latest = record;
			}
		}
		return latest;
	}

	public static string[] GetStateKeyPathsInPriorityOrder(IEnumerable<string> keys)
	{
		var perDevice = new List<string>();
		var shared = new List<string>();
		foreach (string key in keys)
		{
			int separator = key.IndexOf('$');
			if (separator < 0)
			{
				continue;
			}
			string stateName = key[(separator + 1)..];
			if (stateName.Equals(PerDeviceKey, StringComparison.OrdinalIgnoreCase))
			{
				perDevice.Add(key + "\\" + stateName);
			}
			else if (stateName.Equals(StateKey, StringComparison.OrdinalIgnoreCase))
			{
				shared.Add(key + "\\" + stateName);
			}
		}
		// SortRegistryKeys keeps the first record in case of equal timestamps.
		return [.. perDevice, .. shared];
	}

	private static bool ConsumeHeader(ReadOnlySpan<byte> buffer, ref int offset, ReadOnlySpan<byte> header)
	{
		if (!buffer[offset..].StartsWith(header))
		{
			return false;
		}
		offset += header.Length;
		return true;
	}

	private static long? ReadVarInt(ReadOnlySpan<byte> buffer, ref int offset)
	{
		long value = 0;
		for (int shift = 0; shift < 63 && offset < buffer.Length; shift += 7)
		{
			byte current = buffer[offset++];
			value |= (long)(current & 0x7F) << shift;
			if ((current & 0x80) == 0)
			{
				return value;
			}
		}
		return null;
	}
}
