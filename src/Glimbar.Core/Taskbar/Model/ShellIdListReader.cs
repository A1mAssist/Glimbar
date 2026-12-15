using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public static class ShellIdListReader
{
	public const int MaxItemCount = 256;

	public static IReadOnlyList<byte[]> ReadAbsoluteItemIdLists(ReadOnlySpan<byte> data)
	{
		if (data.Length < 12)
		{
			return Array.Empty<byte[]>();
		}
		uint itemCount = BinaryPrimitives.ReadUInt32LittleEndian(data);
		if (itemCount == 0 || itemCount > MaxItemCount || data.Length < 4 * ((long)itemCount + 2L))
		{
			return Array.Empty<byte[]>();
		}
		byte[]? parent = ReadItemIdListBytes(data, BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4)));
		if (parent == null)
		{
			return Array.Empty<byte[]>();
		}
		List<byte[]> absoluteIds = new List<byte[]>((int)itemCount);
		for (int index = 0; index < itemCount; index++)
		{
			byte[]? child = ReadItemIdListBytes(data, BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(4 * (index + 2))));
			if (child != null && child.Length != 0)
			{
				// The two zero-initialized bytes at the end terminate the combined ID list.
				byte[] absoluteId = new byte[2 + (parent.Length + child.Length)];
				parent.AsSpan().CopyTo(absoluteId);
				child.AsSpan().CopyTo(absoluteId.AsSpan(parent.Length));
				absoluteIds.Add(absoluteId);
			}
		}
		return absoluteIds;
	}

	private static byte[]? ReadItemIdListBytes(ReadOnlySpan<byte> data, uint offset)
	{
		if (offset > (uint)Math.Max(0, data.Length - 2))
		{
			return null;
		}
		ushort itemSize;
		for (int index = (int)offset; index + 2 <= data.Length; index += itemSize)
		{
			itemSize = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(index));
			if (itemSize == 0)
			{
				int start = (int)offset;
				return data.Slice(start, index - start).ToArray();
			}
			if (itemSize < 2 || index + itemSize > data.Length)
			{
				return null;
			}
		}
		return null;
	}
}
