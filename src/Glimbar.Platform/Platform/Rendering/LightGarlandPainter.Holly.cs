using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	[ThreadStatic]
	private static SKPaint? _hollyPaint;

	private static readonly float[] LeafAngles = [-32f, 212f];

	private static readonly (float X, float Y)[] BerryOffsets = [(-0.1f, 0.05f), (0.12f, 0.1f), (0.01f, -0.12f)];

	private static readonly SKPath HollyLeafPath = CreateHollyLeafPath();

	private readonly record struct HollySnapshotKey(SKPoint Center, float Size, float RotationDegrees,
		bool Mirror, SKMatrix Matrix);

	private sealed class HollySnapshot(SKImage image, SKRectI bounds)
	{
		public SKImage Image { get; } = image;
		public SKRectI Bounds { get; } = bounds;
	}

	private const int MaxCachedHollySnapshots = 64;

	[ThreadStatic]
	private static Dictionary<HollySnapshotKey, HollySnapshot>? _hollySnapshots;

	[ThreadStatic]
	private static SKShader? _hollyLeafShader;

	[ThreadStatic]
	private static SKShader? _hollyBerryShader;

	public static void DrawHolly(SKCanvas canvas, SKPoint center, float size, float rotationDegrees, bool mirrorHorizontally, float opacity, bool allowSnapshot = false)
	{
		opacity = Clamp01(opacity);
		if (opacity <= 0.01f)
		{
			return;
		}
		if (allowSnapshot && opacity >= 0.999f && TryDrawHollySnapshot(canvas, center, size, rotationDegrees, mirrorHorizontally))
		{
			return;
		}
		DrawHollyDirect(canvas, center, size, rotationDegrees, mirrorHorizontally, opacity);
	}

	private static bool TryDrawHollySnapshot(SKCanvas canvas, SKPoint center, float size, float rotationDegrees, bool mirrorHorizontally)
	{
		SKMatrix matrix = canvas.TotalMatrix;
		var key = new HollySnapshotKey(center, size, rotationDegrees, mirrorHorizontally, matrix);
		Dictionary<HollySnapshotKey, HollySnapshot> cache = _hollySnapshots ??= new Dictionary<HollySnapshotKey, HollySnapshot>();
		if (!cache.TryGetValue(key, out HollySnapshot? snapshot))
		{
			float padding = size * 1.1f;
			SKRect device = matrix.MapRect(SKRect.Create(center.X - padding, center.Y - padding, padding * 2f, padding * 2f));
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
			DrawHollyDirect(target, center, size, rotationDegrees, mirrorHorizontally, 1f);
			SKImage? image = surface.Snapshot();
			if (image == null)
			{
				return false;
			}
			if (cache.Count >= MaxCachedHollySnapshots)
			{
				foreach (HollySnapshot cached in cache.Values)
				{
					cached.Image.Dispose();
				}
				cache.Clear();
			}
			snapshot = new HollySnapshot(image, new SKRectI(left, top, right, bottom));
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

	private static void DrawHollyDirect(SKCanvas canvas, SKPoint center, float size, float rotationDegrees, bool mirrorHorizontally, float opacity)
	{
		canvas.Save();
		canvas.Translate(center.X, center.Y);
		if (mirrorHorizontally)
		{
			canvas.Scale(-1f, 1f);
		}
		canvas.RotateDegrees(rotationDegrees);
		SKPaint paint = _hollyPaint ??= CreatePaint();
		SKShader leafShader = _hollyLeafShader ??= SKShader.CreateLinearGradient(new SKPoint(0f, -0.2f),
			new SKPoint(0f, 0.2f), [LeafHighlight, LeafShadow], SKShaderTileMode.Clamp);
		// The original translucent gradients also picked up the preceding vein or highlight's paint alpha.
		float fade = (byte)(255f * opacity) / 255f;
		float gradientAlpha = fade;
		SKColor vein = new(143, 212, 159, (byte)(144f * opacity));
		SKColor highlight = SKColors.White.WithAlpha((byte)(176f * opacity));
		foreach (float degrees in LeafAngles)
		{
			canvas.Save();
			canvas.RotateDegrees(degrees);
			canvas.Scale(size * 0.62f);
			paint.ColorF = new SKColorF(0f, 0f, 0f, gradientAlpha);
			paint.Shader = leafShader;
			canvas.DrawPath(HollyLeafPath, paint);
			paint.Shader = null;
			paint.Style = SKPaintStyle.Stroke;
			paint.StrokeWidth = 0.035f;
			paint.Color = vein;
			gradientAlpha = fade * (vein.Alpha / 255f);
			canvas.DrawLine(0.06f, 0f, 0.9f, 0f, paint);
			paint.Style = SKPaintStyle.Fill;
			canvas.Restore();
		}
		SKShader berryShader = _hollyBerryShader ??= SKShader.CreateRadialGradient(new SKPoint(-0.35f, -0.35f),
			1.4f, [new SKColor(255, 107, 107), BerryColor, new SKColor(122, 10, 20)], [0f, 0.55f, 1f], SKShaderTileMode.Clamp);
		foreach ((float offsetX, float offsetY) in BerryOffsets)
		{
			canvas.Save();
			canvas.Translate(offsetX * size, offsetY * size);
			canvas.Scale(size * 0.13f);
			paint.ColorF = new SKColorF(0f, 0f, 0f, gradientAlpha);
			paint.Shader = berryShader;
			canvas.DrawCircle(0f, 0f, 1f, paint);
			paint.Shader = null;
			paint.Color = highlight;
			gradientAlpha = fade * (highlight.Alpha / 255f);
			canvas.DrawCircle(-0.38f, -0.38f, 0.28f, paint);
			canvas.Restore();
		}
		canvas.Restore();
	}

	private static SKPath CreateHollyLeafPath()
	{
		using var builder = new SKPathBuilder();
		builder.MoveTo(0f, 0f);
		builder.QuadTo(0.12f, -0.02f, 0.2f, -0.2f);
		builder.QuadTo(0.3f, -0.1f, 0.42f, -0.24f);
		builder.QuadTo(0.52f, -0.12f, 0.66f, -0.22f);
		builder.QuadTo(0.76f, -0.1f, 0.88f, -0.14f);
		builder.QuadTo(0.92f, -0.04f, 1.04f, 0f);
		builder.QuadTo(0.92f, 0.04f, 0.88f, 0.14f);
		builder.QuadTo(0.76f, 0.1f, 0.66f, 0.22f);
		builder.QuadTo(0.52f, 0.12f, 0.42f, 0.24f);
		builder.QuadTo(0.3f, 0.1f, 0.2f, 0.2f);
		builder.QuadTo(0.12f, 0.02f, 0f, 0f);
		builder.Close();
		return builder.Detach();
	}
}
