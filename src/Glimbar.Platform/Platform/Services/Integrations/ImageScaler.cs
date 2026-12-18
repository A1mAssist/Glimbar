using System;
using SkiaSharp;

namespace Glimbar.Services.Integrations;

internal static class ImageScaler
{
	public const long _maxPixelCount = 40000000L;

	private static readonly SKSamplingOptions _samplingOptions = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

	public static SKSizeI FitWithin(int width, int height, int maxDimension)
	{
		float scale = Math.Min(1f, (float)maxDimension / (float)Math.Max(1, Math.Max(width, height)));
		return new SKSizeI(Math.Max(1, (int)MathF.Round((float)width * scale)), Math.Max(1, (int)MathF.Round((float)height * scale)));
	}

	public static SKSizeI FitWithinBounds(int width, int height, int maxWidth, int maxHeight)
	{
		float scale = Math.Min(1f, Math.Max((float)maxWidth / (float)Math.Max(1, width), (float)maxHeight / (float)Math.Max(1, height)));
		return new SKSizeI(Math.Max(1, (int)MathF.Ceiling((float)width * scale)), Math.Max(1, (int)MathF.Ceiling((float)height * scale)));
	}

	public static SKBitmap? DecodeScaled(SKCodec codec, int maxDimension)
	{
		SKImageInfo info = codec.Info;
		if (info.Width <= 0 || info.Height <= 0)
		{
			return null;
		}
		SKSizeI targetSize = FitWithin(info.Width, info.Height, maxDimension);
		SKSizeI scaledDimensions = codec.GetScaledDimensions((float)targetSize.Width / (float)info.Width);
		if ((long)scaledDimensions.Width * (long)scaledDimensions.Height > 40000000)
		{
			return null;
		}
		SKImageInfo decodeInfo = new SKImageInfo(scaledDimensions.Width, scaledDimensions.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		SKBitmap bitmap = new SKBitmap(decodeInfo);
		SKCodecResult decodeResult = codec.GetPixels(decodeInfo, bitmap.GetPixels());
		if ((uint)decodeResult > 1u)
		{
			bitmap.Dispose();
			if ((long)info.Width * (long)info.Height > 40000000)
			{
				return null;
			}
			bitmap = SKBitmap.Decode(codec);
			if (bitmap == null)
			{
				return null;
			}
		}
		return ResizeIfNeeded(bitmap, targetSize);
	}

	public static SKBitmap ResizeIfNeeded(SKBitmap bitmap, SKSizeI targetSize)
	{
		if (bitmap.Width <= targetSize.Width && bitmap.Height <= targetSize.Height)
		{
			return bitmap;
		}
		SKBitmap resized = bitmap.Resize(new SKImageInfo(targetSize.Width, targetSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul), _samplingOptions);
		if (resized == null)
		{
			return bitmap;
		}
		bitmap.Dispose();
		return resized;
	}
}
