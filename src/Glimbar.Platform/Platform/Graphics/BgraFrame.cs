using System;
using Glimbar.Core.Common;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

// A borrowed view. The mapped texture, DIB or pixmap must outlive this view and any image wrapping it.
internal readonly record struct BgraFrame(nint Pixels, int RowBytes, int Width, int Height)
{
	internal const ulong FingerprintSeed = 1469598103934665603UL;

	internal static ulong MixFingerprint(ulong fingerprint, ulong sample) =>
		unchecked((fingerprint ^ sample) * 1099511628211UL);

	internal unsafe ulong ComputeSampledFrameFingerprint()
	{
		ulong fingerprint = MixFingerprint(MixFingerprint(FingerprintSeed, (ulong)Width), (ulong)Height);
		int stepX = Math.Max(1, Width / 64);
		int stepY = Math.Max(1, Height / 32);
		for (int y = 0; y < Height; y += stepY)
		{
			uint* row = (uint*)((byte*)Pixels + (long)y * RowBytes);
			for (int x = 0; x < Width; x += stepX)
			{
				fingerprint = MixFingerprint(fingerprint, row[x]);
			}
		}
		return fingerprint;
	}

	internal unsafe float MeasureAverageLuminance()
	{
		double sum = 0;
		int samples = 0;
		int stepX = Math.Max(1, Width / BlackFrameDetector.SampleColumns);
		int stepY = Math.Max(1, Height / BlackFrameDetector.SampleRows);
		for (int y = 0; y < Height; y += stepY)
		{
			byte* row = (byte*)Pixels + (long)y * RowBytes;
			for (int x = 0; x < Width; x += stepX)
			{
				byte* pixel = row + x * 4;
				sum += (0.0722 * pixel[0] + 0.7152 * pixel[1] + 0.2126 * pixel[2]) / 255.0;
				samples++;
			}
		}
		return samples == 0 ? 0f : (float)(sum / samples);
	}

	internal unsafe float MeasureBlackPixelRatio()
	{
		var bytes = new ReadOnlySpan<byte>((void*)Pixels, RowBytes * (Height - 1) + Width * 4);
		return BlackFrameDetector.MeasureBlackPixelRatio(bytes, RowBytes, Width, Height);
	}

	internal SKImage WrapOpaquePixels() => SKImage.FromPixels(
		new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Opaque), Pixels, RowBytes);
}
