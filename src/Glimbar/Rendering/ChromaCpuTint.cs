using System;
using System.Numerics;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static unsafe class ChromaCpuTint
{
	public static float[]? ExtractBgra(SKBitmap snapshot)
	{
		nint pixels = snapshot.GetPixels();
		if (pixels == 0)
			return null;
		int width = snapshot.Width;
		int height = snapshot.Height;
		float[] bgra = new float[width * height * 4];
		float* source = (float*)pixels;
		int stride = snapshot.RowBytes / 4;
		int index = 0;
		for (int y = 0; y < height; y++)
		{
			float* row = source + y * stride;
			for (int x = 0; x < width; x++)
			{
				float* pixel = row + x * 4;
				bgra[index++] = pixel[2];
				bgra[index++] = pixel[1];
				bgra[index++] = pixel[0];
				bgra[index++] = pixel[3];
			}
		}
		return bgra;
	}

	public static bool Apply(SKBitmap target, float[] tintBgra, int tintWidth,
		int offsetX, int offsetY, SKBitmap? mask)
	{
		nint targetPixels = target.GetPixels();
		if (targetPixels == 0 || tintBgra.Length == 0)
			return false;
		int width = target.Width;
		int height = target.Height;
		int targetStride = target.RowBytes;
		int tintStride = tintWidth * 4;
		byte* destination = (byte*)targetPixels;
		byte* maskPixels = mask is not null ? (byte*)mask.GetPixels() : null;
		int maskStride = mask?.RowBytes ?? 0;
		bool hasMask = maskPixels != null;
		fixed (float* tintBase = tintBgra)
		{
			for (int y = 0; y < height; y++)
			{
				byte* row = destination + y * targetStride;
				float* tintRow = tintBase + (y + offsetY) * tintStride + offsetX * 4;
				if (!hasMask)
				{
					BakeSpan(row, tintRow, width * 4);
					continue;
				}
				byte* maskRow = maskPixels + y * maskStride;
				int x = 0;
				while (x < width)
				{
					byte coverage = maskRow[x * 4 + 3];
					if (coverage == 255)
					{
						int start = x;
						do { x++; } while (x < width && maskRow[x * 4 + 3] == 255);
						BakeSpan(row + start * 4, tintRow + start * 4, (x - start) * 4);
					}
					else if (coverage == 0)
					{
						int start = x;
						do { x++; } while (x < width && maskRow[x * 4 + 3] == 0);
						new Span<byte>(row + start * 4, (x - start) * 4).Clear();
					}
					else
					{
						ApplyEdgePixel(row + x * 4, tintRow + x * 4, coverage);
						x++;
					}
				}
			}
		}
		return hasMask;
	}

	private static void BakeSpan(byte* target, float* tint, int byteCount)
	{
		int vectorBytes = Vector<byte>.Count;
		int lanes = Vector<float>.Count;
		Vector<float> half = new(0.5f);
		int index = 0;
		for (; index + vectorBytes <= byteCount; index += vectorBytes)
		{
			Vector<byte> source = new(new ReadOnlySpan<byte>(target + index, vectorBytes));
			Vector.Widen(source, out Vector<ushort> low, out Vector<ushort> high);
			Vector.Widen(low, out Vector<uint> lowLow, out Vector<uint> lowHigh);
			Vector.Widen(high, out Vector<uint> highLow, out Vector<uint> highHigh);
			Vector<float> f0 = Vector.ConvertToSingle(lowLow);
			Vector<float> f1 = Vector.ConvertToSingle(lowHigh);
			Vector<float> f2 = Vector.ConvertToSingle(highLow);
			Vector<float> f3 = Vector.ConvertToSingle(highHigh);
			Vector<float> t0 = new(new ReadOnlySpan<float>(tint + index, lanes));
			Vector<float> t1 = new(new ReadOnlySpan<float>(tint + index + lanes, lanes));
			Vector<float> t2 = new(new ReadOnlySpan<float>(tint + index + lanes * 2, lanes));
			Vector<float> t3 = new(new ReadOnlySpan<float>(tint + index + lanes * 3, lanes));
			Vector<int> i0 = Vector.ConvertToInt32(Vector.Multiply(f0, t0) + half);
			Vector<int> i1 = Vector.ConvertToInt32(Vector.Multiply(f1, t1) + half);
			Vector<int> i2 = Vector.ConvertToInt32(Vector.Multiply(f2, t2) + half);
			Vector<int> i3 = Vector.ConvertToInt32(Vector.Multiply(f3, t3) + half);
			Vector<short> s01 = Vector.Narrow(i0, i1);
			Vector<short> s23 = Vector.Narrow(i2, i3);
			Vector<byte> result = Vector.Narrow(Vector.AsVectorUInt16(s01), Vector.AsVectorUInt16(s23));
			result.CopyTo(new Span<byte>(target + index, vectorBytes));
		}
		for (; index < byteCount; index += 4)
		{
			for (int channel = 0; channel < 4; channel++)
			{
				int value = (int)(target[index + channel] * tint[index + channel] + 0.5f);
				target[index + channel] = (byte)Math.Clamp(value, 0, 255);
			}
		}
	}

	private static void ApplyEdgePixel(byte* pixel, float* tint, byte coverage)
	{
		float c = coverage / 255f;
		float keep = 1f - c;
		for (int channel = 0; channel < 3; channel++)
		{
			int first = (int)(pixel[channel] * c + 0.5f);
			int value = (int)(first * (keep + c * tint[channel]) + 0.5f);
			pixel[channel] = (byte)Math.Clamp(value, 0, 255);
		}
		int alpha = (int)(pixel[3] * c + 0.5f);
		alpha = (int)(alpha * (keep + c * tint[3]) + 0.5f);
		pixel[3] = (byte)Math.Clamp(alpha, 0, 255);
	}
}
