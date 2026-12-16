using System;
using System.Collections.Generic;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class IconPainter
{
	private static readonly Dictionary<(GlimbarIcon Icon, bool Filled), SKPath> _iconPathCache = new();
	private static readonly object _cacheLock = new();

	[ThreadStatic]
	private static SKPaint? _threadPaint;

	private static SKPaint ThreadPaint => _threadPaint ??= new SKPaint
	{
		IsAntialias = true
	};

	[ThreadStatic]
	private static float _pixelSnap;

	internal static float PixelSnap { get => _pixelSnap; set => _pixelSnap = value; }

	public static float SnapCenterX(SKCanvas canvas, float centerX, float size)
	{
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX != 0f || totalMatrix.SkewY != 0f || totalMatrix.ScaleX <= 0f || totalMatrix.ScaleY <= 0f)
		{
			return centerX;
		}
		float left = centerX - size / 2f;
		float deviceLeft = totalMatrix.MapPoint(new SKPoint(left, 0f)).X;
		return left + (1f - _pixelSnap) * (FrameRounding.RoundToPixel(deviceLeft) - deviceLeft) / totalMatrix.ScaleX + size / 2f;
	}

	public static void DrawIconInBounds(SKCanvas canvas, GlimbarIcon icon, SKRect bounds, SKColor color, bool filled = false)
	{
		SKPath path = GetIconPath(icon, filled);
		float size = MathF.Min(bounds.Width, bounds.Height);
		float iconScale = size / 24f;
		SKPaint paint = ThreadPaint;
		paint.Color = color;
		paint.Style = SKPaintStyle.Fill;
		SKPoint origin = new SKPoint(bounds.MidX - size / 2f, bounds.MidY - size / 2f);
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX == 0f && totalMatrix.SkewY == 0f && totalMatrix.ScaleX > 0f && totalMatrix.ScaleY > 0f)
		{
			SKPoint deviceOrigin = totalMatrix.MapPoint(origin);
			float snapWeight = 1f - _pixelSnap;
			origin.X += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.X) - deviceOrigin.X) / totalMatrix.ScaleX;
			origin.Y += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.Y) - deviceOrigin.Y) / totalMatrix.ScaleY;
		}
		canvas.Save();
		canvas.Translate(origin.X, origin.Y);
		canvas.Scale(iconScale);
		canvas.DrawPath(path, paint);
		canvas.Restore();
	}

	public static void DrawBatteryFill(SKCanvas canvas, float centerX, float centerY, float size, float fillWidth, SKColor color)
	{
		if (fillWidth <= 0f)
		{
			return;
		}
		float iconScale = size / 24f;
		SKPoint origin = new SKPoint(centerX - size / 2f, centerY - size / 2f);
		SKMatrix totalMatrix = canvas.TotalMatrix;
		if (totalMatrix.SkewX == 0f && totalMatrix.SkewY == 0f && totalMatrix.ScaleX > 0f && totalMatrix.ScaleY > 0f)
		{
			SKPoint deviceOrigin = totalMatrix.MapPoint(origin);
			float snapWeight = 1f - _pixelSnap;
			origin.X += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.X) - deviceOrigin.X) / totalMatrix.ScaleX;
			origin.Y += snapWeight * (FrameRounding.RoundToPixel(deviceOrigin.Y) - deviceOrigin.Y) / totalMatrix.ScaleY;
		}
		SKPaint paint = ThreadPaint;
		paint.Color = color;
		paint.Style = SKPaintStyle.Fill;
		canvas.Save();
		canvas.Translate(origin.X, origin.Y);
		canvas.Scale(iconScale);
		canvas.DrawRoundRect(SKRect.Create(4.5f, 9.5f, fillWidth, 5f), 0.8f, 0.8f, paint);
		canvas.Restore();
	}

	public static void DrawCenteredIcon(SKCanvas canvas, GlimbarIcon icon, float centerX, float centerY, float size, SKColor color, bool filled = false)
	{
		DrawIconInBounds(canvas, icon, SKRect.Create(centerX - size / 2f, centerY - size / 2f, size, size), color, filled);
	}

	private static SKPath GetIconPath(GlimbarIcon icon, bool filled)
	{
		lock (_cacheLock)
		{
			if (_iconPathCache.TryGetValue((icon, filled), out SKPath? cached))
			{
				return cached;
			}
			SKPath path = BuildIconPath(icon, filled);
			_iconPathCache[(icon, filled)] = path;
			return path;
		}
	}

	private static SKPath BuildIconPath(GlimbarIcon icon, bool filled)
	{
		if (icon == GlimbarIcon.Bell)
		{
			using SKPath? bell = SegoeFluentGlyphPaths.TryGetRinger();
			if (bell is null)
			{
				return new SKPath();
			}

			SKRect bounds = bell.Bounds;
			bell.Transform(SKMatrix.CreateTranslation(12f - bounds.MidX, 12f - bounds.MidY));
			return new SKPath(bell);
		}

		SKTypeface? typeface = FontCatalog.GetIconTypeface();
		if (typeface is null)
		{
			return new SKPath();
		}
		int codepoint = filled ? GlimbarIconGlyphs.Filled(icon) : GlimbarIconGlyphs.Line(icon);
		using SKFont font = new SKFont(typeface, 24f);
		var glyph = font.GetGlyph(codepoint);
		using SKPath? glyphPath = glyph != 0 ? font.GetGlyphPath(glyph) : null;
		using SKPathBuilder builder = new SKPathBuilder();
		if (glyphPath != null)
		{
			// Remix icons are designed on a 1200-unit em. Scaling to 24 puts them in
			// the same coordinate space as the old path data; translate to the top-left.
			builder.AddPath(glyphPath);
		}
		SKPath path = builder.Detach();
		path.Transform(SKMatrix.CreateTranslation(0f, -font.Metrics.Ascent));
		return path;
	}
}
