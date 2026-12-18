using System;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class PhotoWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);
	private readonly SKImage?[] _imageCache = new SKImage[2];
	private readonly (SKImage? Source, int Width, int Height, float Radius)[] _sourceSizes =
		new (SKImage?, int, int, float)[2];

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		SKImage? photo = extras.Photo;
		if (photo == null)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Image, bounds.MidX, bounds.MidY - 8f, 18f, GetMutedTextColor(153, opacity));
			_textPaint.Color = GetMutedTextColor(153, opacity);
			string status = ((extras.PhotoStatus.Length > 0) ? extras.PhotoStatus : GlimbarLocalization.Translate("Looking for pictures"));
			DrawText(canvas, EllipsizeText(status, _captionFont, bounds.Width - 20f), bounds.MidX, bounds.MidY + 16f, SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}
		SKImage? thumbnail = GetOrCreateThumbnail(photo, bounds, canvas.TotalMatrix.ScaleX);
		if (thumbnail != null)
		{
			canvas.DrawImage(thumbnail, bounds, LinearSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
		}
		RegisterHit(IslandHit.PhotoOpen, bounds, 64);
	}

	private SKImage? GetOrCreateThumbnail(SKImage image, SKRect bounds, float deviceScale)
	{
		int cacheIndex = (_renderingWidget ? 1 : 0);
		int width = Math.Max(32, (int)MathF.Ceiling(bounds.Width * deviceScale / 32f) * 32);
		int height = Math.Max(32, (int)MathF.Ceiling(bounds.Height * deviceScale / 32f) * 32);
		float radius = ScaleByPanelFactor(16f * width / bounds.Width);
		var key = (image, width, height, radius);
		SKImage? cachedImage = _imageCache[cacheIndex];
		if (cachedImage != null && _sourceSizes[cacheIndex] == key)
		{
			return cachedImage;
		}
		using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		SKRect target = SKRect.Create(0f, 0f, width, height);
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		ClipRoundRect(canvas, target, radius);
		canvas.DrawImage(image, GetAspectFillRect(image, target), new SKSamplingOptions(SKCubicResampler.Mitchell));
		_imageCache[cacheIndex]?.Dispose();
		_imageCache[cacheIndex] = surface.Snapshot();
		_sourceSizes[cacheIndex] = key;
		return _imageCache[cacheIndex];
	}

	private void ClearCache()
	{
		for (int index = 0; index < _imageCache.Length; index++)
		{
			_imageCache[index]?.Dispose();
			_imageCache[index] = null;
			_sourceSizes[index] = default;
		}
	}

	internal override void DisposeResources()
	{
		ClearCache();
	}
}
