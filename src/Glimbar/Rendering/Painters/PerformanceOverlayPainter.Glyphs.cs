using System;
using System.Collections.Generic;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class PerformanceOverlayPainter
{
	private sealed class GlyphAtlasEntry(SKImage image, int offsetX, int offsetY)
	{
		public SKImage Image { get; } = image;
		public int OffsetX { get; } = offsetX;
		public int OffsetY { get; } = offsetY;
		public long LastUsedFrame { get; set; }
	}

	private readonly Dictionary<IslandRenderer.StripWordKey, GlyphAtlasEntry> _glyphAtlasCache = new();
	private nint _glyphContextHandle;
	private long _glyphFrameNumber;

	private void DrawOverlayText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, bool useCache)
	{
		if (!useCache || !TryDrawCachedOverlayText(canvas, text, x, y, alignment, font))
			DrawText(canvas, text, x, y, alignment, font, _textPaint);
	}

	private bool TryDrawCachedOverlayText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font)
	{
		if (string.IsNullOrEmpty(text))
			return true;
		GRRecordingContext? context = canvas.Context;
		if (context == null || context.IsAbandoned)
			return false;
		SKMatrix matrix = canvas.TotalMatrix;
		if (matrix.SkewX != 0f || matrix.SkewY != 0f || matrix.Persp0 != 0f || matrix.Persp1 != 0f ||
			matrix.Persp2 != 1f || matrix.ScaleX <= 0f || matrix.ScaleY <= 0f)
			return false;
		IslandRenderer.TextShape shape = GetOrCreateTextShape(text, font);
		if (shape.Blob == null)
			return true;
		float left = GetAlignedTextLeft(x, shape.Width, alignment);
		float deviceX = matrix.ScaleX * left + matrix.TransX;
		float deviceY = matrix.ScaleY * y + matrix.TransY;
		float pixelX = MathF.Floor(deviceX);
		float pixelY = MathF.Floor(deviceY);
		IslandRenderer.StripWordKey key = new(text, font, _textPaint.Color, matrix.ScaleX, matrix.ScaleY, deviceX - pixelX, deviceY - pixelY);
		if (context.Handle != _glyphContextHandle)
		{
			ClearGlyphAtlasCache();
			_glyphContextHandle = context.Handle;
		}
		if (!_glyphAtlasCache.TryGetValue(key, out GlyphAtlasEntry? entry) || !entry.Image.IsValid(context))
		{
			if (entry != null)
			{
				_glyphAtlasCache.Remove(key);
				entry.Image.Dispose();
			}
			entry = CreateGlyphAtlasEntry(context, shape.Blob, key);
			if (entry == null)
				return false;
			TrimGlyphAtlasCache();
			_glyphAtlasCache[key] = entry;
		}
		entry.LastUsedFrame = _glyphFrameNumber;
		canvas.Save();
		canvas.ResetMatrix();
		canvas.DrawImage(entry.Image, pixelX - entry.OffsetX, pixelY - entry.OffsetY, SKSamplingOptions.Default);
		canvas.Restore();
		return true;
	}

	private GlyphAtlasEntry? CreateGlyphAtlasEntry(GRRecordingContext context, SKTextBlob blob, IslandRenderer.StripWordKey key)
	{
		SKRect bounds = blob.Bounds;
		if (bounds.IsEmpty)
			return null;
		int paddingX = (int)MathF.Ceiling(10.5f * key.ScaleX);
		int paddingY = (int)MathF.Ceiling(10.5f * key.ScaleY);
		int left = (int)MathF.Floor(bounds.Left * key.ScaleX);
		int top = (int)MathF.Floor(bounds.Top * key.ScaleY);
		int right = (int)MathF.Ceiling(bounds.Right * key.ScaleX) + 1;
		int bottom = (int)MathF.Ceiling(bounds.Bottom * key.ScaleY) + 1;
		int width = right - left + 2 * paddingX;
		int height = bottom - top + 2 * paddingY;
		if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
			return null;
		SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var properties = new SKSurfaceProperties(SKPixelGeometry.Unknown);
		using SKSurface surface = SKSurface.Create(context, budgeted: true, info, properties);
		if (surface == null)
			return null;
		int offsetX = paddingX - left;
		int offsetY = paddingY - top;
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		SKMatrix transform = SKMatrix.CreateScaleTranslation(key.ScaleX, key.ScaleY, offsetX + key.PhaseX, offsetY + key.PhaseY);
		canvas.SetMatrix(in transform);
		canvas.DrawText(blob, 0f, 0f, _textPaint);
		SKImage image = surface.Snapshot();
		return image == null ? null : new GlyphAtlasEntry(image, offsetX, offsetY);
	}

	private void TrimGlyphAtlasCache()
	{
		const int capacity = 48;
		if (_glyphAtlasCache.Count < capacity)
			return;
		foreach (var (key, entry) in _glyphAtlasCache)
		{
			if (entry.LastUsedFrame >= _glyphFrameNumber)
				continue;
			_glyphAtlasCache.Remove(key);
			entry.Image.Dispose();
		}
		if (_glyphAtlasCache.Count >= capacity)
			ClearGlyphAtlasCache();
	}

	private void ClearGlyphAtlasCache()
	{
		foreach (GlyphAtlasEntry entry in _glyphAtlasCache.Values)
			entry.Image.Dispose();
		_glyphAtlasCache.Clear();
	}
}
