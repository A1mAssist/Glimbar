using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class BatteryGlyphPainter
{
	private const int MaxCachedGeometries = 32;
	private static readonly Dictionary<(SKPoint Center, float Scale), Geometry> Geometries = new();
	private static readonly object GeometryLock = new();
	internal static readonly SKColor ChargeFill = new(159, 216, 159);

	internal static SKColor StatusInk(int percent, bool powered, bool light, SKColor normal) =>
		percent is >= 0 and <= 15 && !powered ? light ? new SKColor(160, 57, 0) : new SKColor(255, 159, 10) : normal;

	internal static int CachedGeometryCount
	{
		get
		{
			lock (GeometryLock)
			{
				return Geometries.Count;
			}
		}
	}

	internal static void ClearGeometryCache()
	{
		lock (GeometryLock)
		{
			foreach (Geometry geometry in Geometries.Values)
			{
				geometry.Dispose();
			}
			Geometries.Clear();
		}
	}

	public static void Draw(SKCanvas canvas, SKPoint center, float scale, int percent, bool powered,
		SKColor outlineColor, SKColor chargeFillColor, SKColor boltBackdrop, SKPaint fillPaint, SKPaint strokePaint)
	{
		lock (GeometryLock)
		{
			percent = Math.Clamp(percent, 0, 100);
			var outer = SKRect.Create(center.X - 8.2f * scale, center.Y - 4.7f * scale, 16.4f * scale, 9.4f * scale);
			var rim = SKRect.Inflate(outer, -0.7f * scale, -0.7f * scale);
			var inner = SKRect.Inflate(outer, -2.3f * scale, -2.3f * scale);
			float fraction = percent / 100f;
			Geometry? geometry = null;
			if (fraction > 0f)
			{
				geometry = GetGeometry(center, scale, inner);
				int saved = canvas.Save();
				canvas.ClipRoundRect(geometry.Clip, SKClipOperation.Intersect, antialias: true);
				fillPaint.Style = SKPaintStyle.Fill;
				fillPaint.Color = powered ? chargeFillColor : outlineColor;
				canvas.DrawRect(SKRect.Create(inner.Left, inner.Top, inner.Width * fraction, inner.Height), fillPaint);
				canvas.RestoreToCount(saved);
			}

			strokePaint.Color = outlineColor;
			strokePaint.StrokeWidth = 1.4f * scale;
			strokePaint.Style = SKPaintStyle.Stroke;
			strokePaint.StrokeCap = SKStrokeCap.Round;
			strokePaint.StrokeJoin = SKStrokeJoin.Round;
			strokePaint.IsAntialias = true;
			canvas.DrawRoundRect(rim, 2.5f * scale, 2.5f * scale, strokePaint);
			fillPaint.Style = SKPaintStyle.Fill;
			fillPaint.Color = outlineColor;
			canvas.DrawRoundRect(SKRect.Create(outer.Right + 1.2f * scale, center.Y - 2.1f * scale, 1.9f * scale, 4.2f * scale),
				0.95f * scale, 0.95f * scale, fillPaint);

			if (!powered)
			{
				return;
			}

			geometry ??= GetGeometry(center, scale, inner);
			strokePaint.Color = boltBackdrop;
			strokePaint.StrokeWidth = 1.2f * scale;
			canvas.DrawPath(geometry.Bolt, strokePaint);
			fillPaint.Color = outlineColor;
			canvas.DrawPath(geometry.Bolt, fillPaint);
		}
	}

	private static Geometry GetGeometry(SKPoint center, float scale, SKRect clipBounds)
	{
		var key = (center, scale);
		if (Geometries.TryGetValue(key, out Geometry? geometry))
		{
			return geometry;
		}
		if (Geometries.Count >= MaxCachedGeometries)
		{
			foreach (Geometry cached in Geometries.Values)
			{
				cached.Dispose();
			}
			Geometries.Clear();
		}
		geometry = new Geometry(center, scale, clipBounds);
		Geometries[key] = geometry;
		return geometry;
	}

	private sealed class Geometry(SKPoint center, float scale, SKRect clipBounds) : IDisposable
	{
		internal SKRoundRect Clip { get; } = CreateClip(clipBounds, scale);
		internal SKPath Bolt { get; } = CreateBolt(center, scale);

		private static SKRoundRect CreateClip(SKRect bounds, float scale)
		{
			SKRoundRect clip = new();
			clip.SetRect(bounds, 1.3f * scale, 1.3f * scale);
			return clip;
		}

		private static SKPath CreateBolt(SKPoint center, float scale)
		{
			using var builder = new SKPathBuilder();
			builder.MoveTo(center.X + 0.6f * scale, center.Y - 7.1f * scale);
			builder.LineTo(center.X - 2.6f * scale, center.Y - 1.9f * scale);
			builder.LineTo(center.X - 0.3f * scale, center.Y - 1.9f * scale);
			builder.LineTo(center.X - 0.9f * scale, center.Y + 3.2f * scale);
			builder.LineTo(center.X + 2.8f * scale, center.Y - 2.4f * scale);
			builder.LineTo(center.X + 0.4f * scale, center.Y - 2.4f * scale);
			builder.Close();
			return builder.Detach();
		}

		public void Dispose()
		{
			Clip.Dispose();
			Bolt.Dispose();
		}
	}
}
