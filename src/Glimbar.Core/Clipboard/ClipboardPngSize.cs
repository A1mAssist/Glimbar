using System;
using System.Buffers.Binary;

namespace Glimbar.Core.Clipboard;

public static class ClipboardPngSize
{
	private static ReadOnlySpan<byte> Signature => new byte[8] { 137, 80, 78, 71, 13, 10, 26, 10 };

	private static ReadOnlySpan<byte> EndChunk => "IEND"u8;

	public static (int Width, int Height)? TryRead(byte[] png)
	{
		if (png.Length < 45 || !png.AsSpan(0, 8).SequenceEqual(Signature) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
		{
			return null;
		}
		int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
		int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
		if (width <= 0 || height <= 0)
		{
			return null;
		}
		if (png.AsSpan(Math.Max(0, png.Length - 64)).IndexOf(EndChunk) < 0)
		{
			return null;
		}
		return (width, height);
	}
}
