using System;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class TextWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private SKPaint? _textLetteringPaint;
	private TextShaperCache? _textShaperCache;
	private SKFont? _letteringFont;
	private float _letteringSize = -1f;
	private SKImage? _letteringImage;
	private (string Words, int Pixels) _letteringKey;

	internal TilePicture? RenderPicture(string text, float pixelScale, int sizePercent)
	{
		float size = 56f * (DatePartFormatter.ClampSize(sizePercent) / 100f) * pixelScale;
		using var image = RenderLetteringImage(LabelTextNormalizer.Normalize(text), size);
		if (image == null) return null;
		var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var surface = SKSurface.Create(info);
		if (surface == null) return null;
		surface.Canvas.Clear(new SKColor(0, 0, 0, 1));
		surface.Canvas.DrawImage(image, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Nearest));
		return TilePicture.ReadFrom(surface, info, info.Width / pixelScale, info.Height / pixelScale, []);
	}

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, string words)
	{
		RegisterHit(IslandHit.TextWidgetEdit, bounds);
		float scale = Math.Max(1f, canvas.TotalMatrix.ScaleX);
		string text = LabelTextNormalizer.Normalize(words);
		int pixels = (int)MathF.Round(30f * scale);
		if (_letteringImage == null || _letteringKey != (text, pixels))
		{
			var image = RenderLetteringImage(text, pixels);
			_letteringImage?.Dispose();
			_letteringImage = image;
			_letteringKey = (text, pixels);
		}
		if (_letteringImage is not { } lettering)
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Type, GlimbarLocalization.Translate("Click to write your words"), opacity);
			return;
		}
		var inner = SKRect.Inflate(bounds, -10f, -10f);
		float fit = Math.Min(1f, Math.Min(inner.Width * scale / lettering.Width, inner.Height * scale / lettering.Height));
		float width = lettering.Width * fit / scale;
		float height = lettering.Height * fit / scale;
		var destination = SKRect.Create(inner.MidX - width / 2, inner.MidY - height / 2, width, height);
		_textLetteringPaint ??= new SKPaint();
		_textLetteringPaint.Color = SKColors.White.WithAlpha((byte)(255 * opacity));
		canvas.DrawImage(lettering, destination, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), _textLetteringPaint);
	}

	private SKImage? RenderLetteringImage(string text, float size)
	{
		if (!BidiTextSegmenter.ContainsRightToLeft(text))
			return LetteringImageRenderer.RenderText(text, size, ShapeLetteringPath, ExtractDiacriticPath);
		using var path = ShapeLetteringPath(text, size).Path;
		return path == null ? null : LetteringImageRenderer.RenderPaths([path], [], size, size * 0.095f);
	}

	private (SKPath? Path, float Advance) ShapeLetteringPath(string text, float size)
	{
		_textShaperCache ??= new TextShaperCache();
		return _textShaperCache.ShapeTextPath(text, GetLetteringFont(size));
	}

	private SKPath? ExtractDiacriticPath(string text, char baseCharacter, float size)
	{
		using var combined = ShapeLetteringPath(text, size).Path;
		using var glyph = ShapeLetteringPath(baseCharacter.ToString(), size).Path;
		if (combined == null || glyph == null) return null;
		var mark = combined.Op(glyph, SKPathOp.Difference);
		if (mark == null || mark.IsEmpty)
		{
			mark?.Dispose();
			return null;
		}
		bool above = mark.TightBounds.MidY < -size * 0.5f;
		var offset = SKMatrix.CreateTranslation(-glyph.TightBounds.MidX, above ? -size * 0.12f : size * 0.06f);
		mark.Transform(in offset);
		return mark;
	}

	private SKFont GetLetteringFont(float size)
	{
		if (_letteringFont != null && _letteringSize == size) return _letteringFont;
		var typeface = FontCatalog.GetDefaultTypeface(SKFontStyleWeight.Bold) ?? SKTypeface.Default;
		using var probe = new SKFont(typeface, 100f);
		using var capital = probe.GetTextPath("H", SKPoint.Empty);
		float capHeight = capital.IsEmpty ? 0.7f : capital.TightBounds.Height / 100f;
		_letteringFont?.Dispose();
		_letteringFont = new SKFont(typeface, size / capHeight) { Subpixel = true, Edging = SKFontEdging.Antialias };
		_letteringSize = size;
		return _letteringFont;
	}

	private void ResetResources(bool releaseImage)
	{
		_textShaperCache?.Dispose();
		_textShaperCache = null;
		_letteringFont?.Dispose();
		_letteringFont = null;
		_letteringSize = -1f;
		if (!releaseImage) return;
		_letteringImage?.Dispose();
		_letteringImage = null;
		_letteringKey = default;
		_textLetteringPaint?.Dispose();
		_textLetteringPaint = null;
	}

	internal override void ResetCaches(bool releaseSurfaces) => ResetResources(releaseSurfaces);

	internal override void DisposeResources() => ResetResources(true);
}
