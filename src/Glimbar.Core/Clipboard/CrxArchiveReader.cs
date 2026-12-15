using System;
using System.Buffers.Binary;

namespace Glimbar.Core.Clipboard;

public static class CrxArchiveReader
{
	public static int FindZipOffset(ReadOnlySpan<byte> archive)
	{
		if (archive.Length >= 4 && archive[0] == 80 && archive[1] == 75)
		{
			return 0;
		}
		if (archive.Length < 16 || archive[0] != 67 || archive[1] != 114 || archive[2] != 50 || archive[3] != 52)
		{
			return -1;
		}
		long zipOffset = BinaryPrimitives.ReadUInt32LittleEndian(archive.Slice(4)) switch
		{
			2u => 16L + (long)BinaryPrimitives.ReadUInt32LittleEndian(archive.Slice(8)) + BinaryPrimitives.ReadUInt32LittleEndian(archive.Slice(12)),
			3u => 12L + (long)BinaryPrimitives.ReadUInt32LittleEndian(archive.Slice(8)),
			_ => -1L,
		};
		if (zipOffset < 0 || zipOffset + 4 > archive.Length)
		{
			return -1;
		}
		if (archive[(int)zipOffset] != 80 || archive[(int)zipOffset + 1] != 75)
		{
			return -1;
		}
		return (int)zipOffset;
	}
}
