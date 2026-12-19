using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class IconPainter
{
	private static readonly SKPath?[] _iconPathCache = new SKPath?[256];

	[ThreadStatic]
	private static SKPaint? _threadPaint;

	private static SKPaint ThreadPaint => _threadPaint ??= new SKPaint
	{
		IsAntialias = true
	};

	[ThreadStatic]
	private static float _pixelSnap;

	internal static float PixelSnap { get => _pixelSnap; set => _pixelSnap = value; }

	private readonly record struct IconSnapshotKey(GlimbarIcon Icon, bool Filled, SKRect Bounds, SKColor Color, SKMatrix Matrix);

	private sealed class IconSnapshot(SKImage image, SKRectI bounds)
	{
		public SKImage Image { get; } = image;
		public SKRectI Bounds { get; } = bounds;
	}

	private const int MaxCachedIconSnapshots = 512;

	[ThreadStatic]
	private static Dictionary<IconSnapshotKey, IconSnapshot>? _iconSnapshots;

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
		if (_pixelSnap == 0f && canvas.Context == null &&
			TryDrawIconSnapshot(canvas, icon, bounds, color, filled))
		{
			return;
		}
		DrawIconInBoundsDirect(canvas, icon, bounds, color, filled);
	}

	internal static void DrawIconInBoundsDirect(SKCanvas canvas, GlimbarIcon icon, SKRect bounds, SKColor color, bool filled = false, SKMatrix? snapMatrix = null)
	{
		SKPath path = GetIconPath(icon, filled);
		float size = MathF.Min(bounds.Width, bounds.Height);
		float iconScale = size / 24f;
		SKPaint paint = ThreadPaint;
		paint.Color = color;
		paint.Style = SKPaintStyle.Fill;
		SKPoint origin = new SKPoint(bounds.MidX - size / 2f, bounds.MidY - size / 2f);
		SKMatrix totalMatrix = snapMatrix ?? canvas.TotalMatrix;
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

	private static bool TryDrawIconSnapshot(SKCanvas canvas, GlimbarIcon icon, SKRect bounds, SKColor color, bool filled)
	{
		SKMatrix matrix = canvas.TotalMatrix;
		var key = new IconSnapshotKey(icon, filled, bounds, color, matrix);
		Dictionary<IconSnapshotKey, IconSnapshot> cache = _iconSnapshots ??= new Dictionary<IconSnapshotKey, IconSnapshot>();
		if (!cache.TryGetValue(key, out IconSnapshot? snapshot))
		{
			SKRect local = SKRect.Inflate(bounds, 2f, 2f);
			SKRect device = matrix.MapRect(local);
			int left = (int)MathF.Floor(device.Left);
			int top = (int)MathF.Floor(device.Top);
			int right = (int)MathF.Ceiling(device.Right);
			int bottom = (int)MathF.Ceiling(device.Bottom);
			int width = right - left;
			int height = bottom - top;
			if (width <= 0 || height <= 0 || width > 256 || height > 256 || (long)width * height > 65_536)
			{
				return false;
			}
			SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKSurface? surface = SKSurface.Create(info);
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Concat(matrix);
			DrawIconInBoundsDirect(target, icon, bounds, color, filled, matrix);
			SKImage? image = surface.Snapshot();
			if (image == null)
			{
				return false;
			}
			if (cache.Count >= MaxCachedIconSnapshots)
			{
				foreach (IconSnapshot cached in cache.Values)
				{
					cached.Image.Dispose();
				}
				cache.Clear();
			}
			snapshot = new IconSnapshot(image, new SKRectI(left, top, right, bottom));
			cache[key] = snapshot;
		}
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(snapshot.Image, snapshot.Bounds.Left, snapshot.Bounds.Top, new SKSamplingOptions(SKFilterMode.Nearest));
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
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

	public static void DrawCenteredIconRotated(SKCanvas canvas, GlimbarIcon icon, float centerX, float centerY, float size, SKColor color, float degrees)
	{
		if (MathF.Abs(degrees) < 0.01f)
		{
			DrawCenteredIcon(canvas, icon, centerX, centerY, size, color);
			return;
		}
		int save = canvas.Save();
		try
		{
			// Rotated icons bypass the axis-aligned snapshot cache so each frame is drawn directly.
			canvas.RotateDegrees(degrees, centerX, centerY);
			DrawIconInBoundsDirect(canvas, icon, SKRect.Create(centerX - size / 2f, centerY - size / 2f, size, size), color, filled: false);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
	}

	private static SKPath GetIconPath(GlimbarIcon icon, bool filled)
	{
		int index = ((int)icon << 1) | (filled ? 1 : 0);
		if ((uint)index < (uint)_iconPathCache.Length && Volatile.Read(ref _iconPathCache[index]) is { } cached)
		{
			return cached;
		}
		SKPath path = BuildIconPath(icon, filled);
		if ((uint)index >= (uint)_iconPathCache.Length)
		{
			return path;
		}
		if (Interlocked.CompareExchange(ref _iconPathCache[index], path, null) is { } existing)
		{
			path.Dispose();
			return existing;
		}
		return path;
	}

	private static SKPath BuildIconPath(GlimbarIcon icon, bool filled)
	{
		if (icon == GlimbarIcon.Island)
		{
			return BuildIslandIconPath(filled);
		}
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

	private static SKPath BuildIslandIconPath(bool filled)
	{
		const float radius = 5f;
		using SKPathBuilder builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
		builder.AddRoundRect(new SKRect(2f, 7f, 22f, 17f), radius, radius);
		if (filled)
		{
			builder.AddCircle(15.8f, 12f, 1.2f);
		}
		else
		{
			builder.AddRoundRect(new SKRect(3.8f, 8.8f, 20.2f, 15.2f), radius - 1.8f, radius - 1.8f);
			builder.AddCircle(15.8f, 12f, 1.05f);
		}
		return builder.Detach();
	}
}
