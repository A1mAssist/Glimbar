using System;
using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal static class ClipboardImageCodec
{
	internal const int BitmapFileHeaderSize = 14;

	public static SKBitmap? DecodeBitmap(byte[] bytes)
	{
		Span<byte> dib = bytes.AsSpan(BitmapFileHeaderSize);
		if (dib.Length < 40)
		{
			return null;
		}
		int headerSize = BitConverter.ToInt32(dib);
		short bitsPerPixel = BitConverter.ToInt16(dib.Slice(14));
		int compression = BitConverter.ToInt32(dib.Slice(16));
		int colorsUsed = BitConverter.ToInt32(dib.Slice(32));
		int maskBytes = compression == 3 && headerSize == 40 ? 12 : 0;
		int paletteBytes = (bitsPerPixel <= 8 && colorsUsed == 0 ? 1 << bitsPerPixel : colorsUsed) * 4;
		int pixelOffset = BitmapFileHeaderSize + headerSize + maskBytes + paletteBytes;
		bytes[0] = 66;
		bytes[1] = 77;
		BitConverter.TryWriteBytes(bytes.AsSpan(2), bytes.Length);
		BitConverter.TryWriteBytes(bytes.AsSpan(10), pixelOffset);
		return SKBitmap.Decode(bytes);
	}

	public static byte[]? EncodePng(SKBitmap bitmap)
	{
		using SKData encodedPng = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return encodedPng?.ToArray();
	}
}
