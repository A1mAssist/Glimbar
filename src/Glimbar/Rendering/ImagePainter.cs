using Glimbar.Core.Media.Lyrics;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class ImagePainter
{
	public static SKRect GetSourceCrop(SKImage image, SKRect bounds)
	{
		var crop = LayoutPart.Fit(image.Width, image.Height, bounds.Width, bounds.Height);
		return SKRect.Create(crop.X, crop.Y, crop.Width, crop.Height);
	}

	public static void DrawCropped(SKCanvas canvas, SKImage image, SKRect bounds, SKSamplingOptions sampling, SKPaint? paint = null)
	{
		var source = GetSourceCrop(image, bounds);
		if (source.Width > 0 && source.Height > 0)
			canvas.DrawImage(image, source, bounds, sampling, paint);
	}
}
