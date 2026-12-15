using System;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal static class BackdropBlur
{
	// Reduce in half-size steps before the final blur so small scales retain the same filtering.
	internal static GlassBackdrop Create(SKImage source, SKPointI origin, float luminance, float sigma,
		float scale, float blackShare = 0f, int sampleStep = 1)
	{
		bool resize = scale < 0.999f;
		int width = resize ? Math.Max(1, (int)Math.Round(source.Width * scale)) : source.Width;
		int height = resize ? Math.Max(1, (int)Math.Round(source.Height * scale)) : source.Height;
		SKImage current = source;
		try
		{
			while (current.Width != width || current.Height != height)
			{
				int nextWidth = Math.Max(width, (current.Width + 1) / 2);
				int nextHeight = Math.Max(height, (current.Height + 1) / 2);
				using var reduced = CreateSurface(nextWidth, nextHeight);
				reduced.Canvas.DrawImage(current, SKRect.Create(nextWidth, nextHeight),
					new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
				SKImage previous = current;
				current = reduced.Snapshot();
				if (previous != source)
				{
					previous.Dispose();
				}
			}

			using var output = CreateSurface(width, height);
			float sigmaX = resize ? sigma * width / source.Width : sigma;
			float sigmaY = resize ? sigma * height / source.Height : sigma;
			Draw(output.Canvas, current, sigmaX, sigmaY);
			float effectiveScale = (float)width / source.Width / sampleStep;
			return new GlassBackdrop(output.Snapshot(), origin, luminance, effectiveScale, blackShare);
		}
		finally
		{
			if (current != source)
			{
				current.Dispose();
			}
		}
	}

	internal static SKSurface CreateSurface(int width, int height) =>
		SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

	internal static void Draw(SKCanvas canvas, SKImage source, float sigmaX, float sigmaY)
	{
		using var filter = SKImageFilter.CreateBlur(sigmaX, sigmaY, SKShaderTileMode.Clamp);
		using var paint = new SKPaint { ImageFilter = filter };
		canvas.DrawImage(source, 0f, 0f, default(SKSamplingOptions), paint);
	}
}
