using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayIconExtractor
{
	public const int MaxAttempts = 3;

	public static double? GetRetryDelaySeconds(int attempt)
	{
		return attempt switch
		{
			0 => (double?)6.0,
			1 => 40.0,
			_ => null,
		};
	}

	public static IReadOnlyList<TrayRecord> SelectMissingTrayIcons(IEnumerable<TrayRecord> records, IReadOnlySet<string> existingKeys, Func<string, bool> isProcessRunning)
	{
		HashSet<string> seenKeys = new HashSet<string>(existingKeys, StringComparer.OrdinalIgnoreCase);
		List<TrayRecord> missing = new List<TrayRecord>();
		foreach (TrayRecord record in records)
		{
			// A real picture is required: legacy IconStreams records carry no bitmap,
			// and synthesizing an empty or guessed image cannot reproduce the owner's
			// tray identity, callback message or click behaviour.
			byte[]? picture = record.Picture;
			if (picture != null && picture.Length > 0 && record.ProcessName.Length > 0 && !IsExplorerRecord(record) && isProcessRunning(record.ProcessName) && seenKeys.Add(record.Key))
			{
				missing.Add(record);
			}
		}
		return missing;
	}

	private static bool IsExplorerRecord(TrayRecord record)
	{
		return record.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase);
	}

	public static byte[] BuildNotifyIconQuery(int ownerWindow, uint iconId, Guid iconGuid)
	{
		byte[] query = new byte[40];
		BinaryPrimitives.WriteInt32LittleEndian(query, 880096291);
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(4), 2);
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(8), 32);
		if (iconGuid != Guid.Empty)
		{
			iconGuid.TryWriteBytes(query.AsSpan(24));
			return query;
		}
		BinaryPrimitives.WriteInt32LittleEndian(query.AsSpan(16), ownerWindow);
		BinaryPrimitives.WriteUInt32LittleEndian(query.AsSpan(20), iconId);
		return query;
	}
}
