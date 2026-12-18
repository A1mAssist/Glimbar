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
	private static Dictionary<float, SKShader[]>? _hollyBerryShaders;

	private const int MaxCachedHollySizes = 8;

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
		paint.Color = SKColors.Black;
		SKColor[] leafColors = GradientColors(2);
		leafColors[0] = LeafHighlight.WithAlpha((byte)(255f * opacity));
		leafColors[1] = LeafShadow.WithAlpha((byte)(255f * opacity));
		bool cacheLeaf = opacity == 1f;
		bool ownsLeaf = false;
		SKShader leafShader;
		if (cacheLeaf)
		{
			leafShader = _hollyLeafShader ??= SKShader.CreateLinearGradient(new SKPoint(0f, -0.2f),
				new SKPoint(0f, 0.2f), leafColors, SKShaderTileMode.Clamp);
		}
		else
		{
			leafShader = SKShader.CreateLinearGradient(new SKPoint(0f, -0.2f), new SKPoint(0f, 0.2f),
				leafColors, SKShaderTileMode.Clamp);
			ownsLeaf = true;
		}
		foreach (float degrees in LeafAngles)
		{
			canvas.Save();
			canvas.RotateDegrees(degrees);
			canvas.Scale(size * 0.62f);
			paint.Shader = leafShader;
			canvas.DrawPath(HollyLeafPath, paint);
			paint.Shader = null;
			paint.Style = SKPaintStyle.Stroke;
			paint.StrokeWidth = 0.035f;
			paint.Color = new SKColor(143, 212, 159, (byte)(144f * opacity));
			canvas.DrawLine(0.06f, 0f, 0.9f, 0f, paint);
			paint.Style = SKPaintStyle.Fill;
			canvas.Restore();
		}
		float berryRadius = size * 0.13f;
		SKColor[] berryColors = GradientColors(3);
		berryColors[0] = new SKColor(byte.MaxValue, 107, 107, (byte)(255f * opacity));
		berryColors[1] = BerryColor.WithAlpha((byte)(255f * opacity));
		berryColors[2] = new SKColor(122, 10, 20, (byte)(255f * opacity));
		float[] berryStops = GradientStops(3);
		berryStops[0] = 0f;
		berryStops[1] = 0.55f;
		berryStops[2] = 1f;
		bool ownsBerries = false;
		SKShader[] berryShaders;
		if (opacity == 1f)
		{
			Dictionary<float, SKShader[]> berryCache = _hollyBerryShaders ??= new Dictionary<float, SKShader[]>();
			if (!berryCache.TryGetValue(size, out berryShaders!))
			{
				berryShaders = CreateHollyBerryShaders(size, opacity, berryColors, berryStops);
				if (berryCache.Count < MaxCachedHollySizes)
				{
					berryCache[size] = berryShaders;
				}
				else
				{
					ownsBerries = true;
				}
			}
		}
		else
		{
			berryShaders = CreateHollyBerryShaders(size, opacity, berryColors, berryStops);
			ownsBerries = true;
		}
		for (int index = 0; index < BerryOffsets.Length; index++)
		{
			(float offsetX, float offsetY) = BerryOffsets[index];
			SKPoint berryCenter = new SKPoint(offsetX * size, offsetY * size);
			paint.Shader = berryShaders[index];
			canvas.DrawCircle(berryCenter, berryRadius, paint);
			paint.Shader = null;
			paint.Color = SKColors.White.WithAlpha((byte)(176f * opacity));
			canvas.DrawCircle(berryCenter.X - berryRadius * 0.38f, berryCenter.Y - berryRadius * 0.38f,
				berryRadius * 0.28f, paint);
		}
		if (ownsBerries)
		{
			foreach (SKShader shader in berryShaders)
			{
				shader.Dispose();
			}
		}
		if (ownsLeaf)
		{
			leafShader.Dispose();
		}
		canvas.Restore();
	}

	private static SKShader[] CreateHollyBerryShaders(float size, float opacity, SKColor[] colors, float[] stops)
	{
		float berryRadius = size * 0.13f;
		SKShader[] shaders = new SKShader[BerryOffsets.Length];
		for (int index = 0; index < BerryOffsets.Length; index++)
		{
			(float offsetX, float offsetY) = BerryOffsets[index];
			SKPoint center = new SKPoint(offsetX * size, offsetY * size);
			shaders[index] = SKShader.CreateRadialGradient(
				new SKPoint(center.X - berryRadius * 0.35f, center.Y - berryRadius * 0.35f),
				berryRadius * 1.4f, colors, stops, SKShaderTileMode.Clamp);
		}
		return shaders;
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
