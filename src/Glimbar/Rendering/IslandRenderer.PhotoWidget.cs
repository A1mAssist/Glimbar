using System;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawPhotoWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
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
		SKImage? thumbnail = GetOrCreatePhotoThumbnail(photo, bounds, canvas.TotalMatrix.ScaleX);
		if (thumbnail != null)
		{
			canvas.DrawImage(thumbnail, bounds, _linearSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
		}
		RegisterHit(IslandHit.PhotoOpen, bounds, 64);
	}

	private SKImage? GetOrCreatePhotoThumbnail(SKImage image, SKRect bounds, float deviceScale)
	{
		int cacheIndex = (_renderingWidget ? 1 : 0);
		int width = Math.Max(32, (int)MathF.Ceiling(bounds.Width * deviceScale / 32f) * 32);
		int height = Math.Max(32, (int)MathF.Ceiling(bounds.Height * deviceScale / 32f) * 32);
		float radius = ScaleByPanelFactor(16f * width / bounds.Width);
		var key = (image, width, height, radius);
		SKImage? cachedImage = _artworkImageCache[cacheIndex];
		if (cachedImage != null && _artworkSourceSizes[cacheIndex] == key)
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
		_artworkImageCache[cacheIndex]?.Dispose();
		_artworkImageCache[cacheIndex] = surface.Snapshot();
		_artworkSourceSizes[cacheIndex] = key;
		return _artworkImageCache[cacheIndex];
	}

	private void ClearPhotoThumbnailCache()
	{
		for (int index = 0; index < _artworkImageCache.Length; index++)
		{
			_artworkImageCache[index]?.Dispose();
			_artworkImageCache[index] = null;
			_artworkSourceSizes[index] = default;
		}
	}
}
