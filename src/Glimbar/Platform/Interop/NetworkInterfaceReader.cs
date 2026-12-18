using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Clipboard;

namespace Glimbar.Platform.Interop;

internal static class NetworkInterfaceReader
{
	// Byte offsets within MIB_IF_TABLE2 and its MIB_IF_ROW2 entries.
	private const int FirstRowOffset = 8;
	private const int RowSize = 1352;
	private const int InterfaceTypeOffset = 1128;
	private const int FlagsOffset = 1152;
	private const int StatusOffset = 1156;
	private const int ReceivedBytesOffset = 1208;
	private const int SentBytesOffset = 1280;

	private static bool _tableFailureLogged;

	public static unsafe IReadOnlyList<InterfaceCounters> ReadAllCounters()
	{
		int status = GetIfTable2(out var table);
		if (status != 0)
		{
			if (!_tableFailureLogged)
				AppLogger.Log($"Network stats: GetIfTable2 returned {status}");
			_tableFailureLogged = true;
			return Array.Empty<InterfaceCounters>();
		}
		try
		{
			uint count = *(uint*)table;
			var counters = new InterfaceCounters[count];
			byte* row = (byte*)table + FirstRowOffset;
			for (int index = 0; index < count; index++, row += RowSize)
			{
				byte flags = row[FlagsOffset];
				counters[index] = new InterfaceCounters(
					*(ulong*)row, *(uint*)(row + InterfaceTypeOffset),
					(flags & 1) != 0, (flags & 2) != 0,
					*(int*)(row + StatusOffset) == 1,
					*(ulong*)(row + ReceivedBytesOffset), *(ulong*)(row + SentBytesOffset));
			}
			return counters;
		}
		finally
		{
			FreeMibTable(table);
		}
	}

	public static unsafe bool RefreshCounters(IReadOnlyList<InterfaceCounters> interfaces, InterfaceCounters[] destination)
	{
		if (destination.Length < interfaces.Count)
		{
			return false;
		}
		byte* row = stackalloc byte[RowSize];
		for (int index = 0; index < interfaces.Count; index++)
		{
			new Span<byte>(row, RowSize).Clear();
			var current = interfaces[index];
			*(ulong*)row = current.Luid;
			if (GetIfEntry2(row) != 0)
				return false;
			current.IsUp = *(int*)(row + StatusOffset) == 1;
			current.Received = *(ulong*)(row + ReceivedBytesOffset);
			current.Sent = *(ulong*)(row + SentBytesOffset);
			destination[index] = current;
		}
		return true;
	}

	[DllImport("iphlpapi.dll", EntryPoint = "GetIfEntry2")]
	private unsafe static extern int GetIfEntry2(byte* row);

	[DllImport("iphlpapi.dll", EntryPoint = "GetIfTable2")]
	private static extern int GetIfTable2(out nint table);

	[DllImport("iphlpapi.dll", EntryPoint = "FreeMibTable")]
	private static extern void FreeMibTable(nint table);
}
