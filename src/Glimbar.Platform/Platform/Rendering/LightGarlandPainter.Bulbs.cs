using System;
using System.Collections.Generic;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	[ThreadStatic]
	private static SKPaint? _bulbPaint;

	private readonly record struct BulbShaderKey(float BulbWidth, SKColor BulbHighlight, SKColor BulbShadow);

	private const int MaxCachedBulbShaders = 4096;

	[ThreadStatic]
	private static Dictionary<BulbShaderKey, SKShader>? _bulbShaders;

	private readonly record struct BulbGlowShaderKey(SKColor HighColor, SKColor MidColor);

	private const int MaxCachedBulbGlowShaders = 2048;

	[ThreadStatic]
	private static Dictionary<BulbGlowShaderKey, SKShader>? _bulbGlowShaders;

	private readonly record struct BulbGlowSnapshotKey(SKPoint Center, float Radius, SKColor Color, SKMatrix Matrix, nint Context);

	private sealed class BulbGlowSnapshot(SKImage image, SKRectI bounds)
	{
		public SKImage Image { get; } = image;
		public SKRectI Bounds { get; } = bounds;
	}

	private const int MaxCachedBulbGlowSnapshots = 192;

	[ThreadStatic]
	private static Dictionary<BulbGlowSnapshotKey, BulbGlowSnapshot>? _bulbGlowSnapshots;

	[ThreadStatic]
	private static nint _bulbGlowSnapshotContext;

	private readonly record struct BulbSnapshotKey(SKPoint Anchor, float BulbWidth, float RotationDegrees,
		SKColor Color, int LightStep, SKMatrix Matrix);

	private sealed class BulbSnapshot(SKImage image, SKRectI bounds)
	{
		public SKImage Image { get; } = image;
		public SKRectI Bounds { get; } = bounds;
	}

	private const int BulbLightSteps = 64;
	private const int MaxCachedBulbSnapshots = 4096;
	private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest);

	[ThreadStatic]
	private static Dictionary<BulbSnapshotKey, BulbSnapshot>? _bulbSnapshots;

	public static void DrawBulb(SKCanvas canvas, SKPoint anchor, float bulbWidth, float rotationDegrees, SKColor color, float brightness, float opacity, bool allowSnapshot = false)
	{
		opacity = Clamp01(opacity);
		if (opacity <= 0.01f || bulbWidth <= 0.2f)
		{
			return;
		}
		float lightLevel = MathF.Max(0f, brightness);
		float angleRadians = rotationDegrees * MathF.PI / 180f;
		SKPoint glowCenter = new SKPoint(anchor.X - MathF.Sin(angleRadians) * bulbWidth * 1.05f,
			anchor.Y + MathF.Cos(angleRadians) * bulbWidth * 1.05f);
		float glowRadius = bulbWidth * (3.1f + 0.9f * MathF.Max(0f, lightLevel - 1f));
		if (allowSnapshot && opacity >= 0.999f && lightLevel <= 1f &&
			TryDrawBulbSnapshot(canvas, anchor, bulbWidth, rotationDegrees, color, lightLevel, glowCenter, glowRadius))
		{
			return;
		}
		if (opacity >= 0.999f && lightLevel <= 1f &&
			TryDrawBulbGlowSnapshot(canvas, glowCenter, glowRadius, color, lightLevel))
		{
			DrawBulbBodyDirect(canvas, anchor, bulbWidth, rotationDegrees, color, lightLevel, opacity);
			return;
		}
		if (canvas.Context != null && lightLevel > 0f && lightLevel <= 1f)
		{
			// Keep GPU gradient shaders bounded: continuous brightness would mint a new shader per bulb per frame.
			lightLevel = MathF.Round(lightLevel * (BulbLightSteps - 1)) / (BulbLightSteps - 1);
		}
		DrawBulbGlowDirect(canvas, glowCenter, glowRadius, color, Clamp01(lightLevel) * opacity);
		DrawBulbBodyDirect(canvas, anchor, bulbWidth, rotationDegrees, color, lightLevel, opacity);
	}

	private static bool TryDrawBulbSnapshot(SKCanvas canvas, SKPoint anchor, float bulbWidth, float rotationDegrees,
		SKColor color, float lightLevel, SKPoint glowCenter, float glowRadius)
	{
		int lightStep = (int)MathF.Round(Clamp01(lightLevel) * (BulbLightSteps - 1));
		SKMatrix matrix = canvas.TotalMatrix;
		var key = new BulbSnapshotKey(anchor, bulbWidth, rotationDegrees, color, lightStep, matrix);
		Dictionary<BulbSnapshotKey, BulbSnapshot> cache = _bulbSnapshots ??= new Dictionary<BulbSnapshotKey, BulbSnapshot>();
		if (!cache.TryGetValue(key, out BulbSnapshot? snapshot))
		{
			float padding = MathF.Max(bulbWidth * 2f, glowRadius + 2f);
			SKRect device = matrix.MapRect(SKRect.Create(anchor.X - padding, anchor.Y - padding, padding * 2f, padding * 2f));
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
			float quantizedLevel = lightStep / (float)(BulbLightSteps - 1);
			DrawBulbGlowDirect(target, glowCenter, glowRadius, color, quantizedLevel);
			DrawBulbBodyDirect(target, anchor, bulbWidth, rotationDegrees, color, quantizedLevel, 1f);
			SKImage? image = surface.Snapshot();
			if (image == null)
			{
				return false;
			}
			if (cache.Count >= MaxCachedBulbSnapshots)
			{
				foreach (BulbSnapshot cached in cache.Values)
				{
					cached.Image.Dispose();
				}
				cache.Clear();
			}
			snapshot = new BulbSnapshot(image, new SKRectI(left, top, right, bottom));
			cache[key] = snapshot;
		}
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(snapshot.Image, snapshot.Bounds.Left, snapshot.Bounds.Top, NearestSampling);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private static void DrawBulbBodyDirect(SKCanvas canvas, SKPoint anchor, float bulbWidth, float rotationDegrees, SKColor color, float lightLevel, float opacity)
	{
		SKPaint paint = _bulbPaint ??= CreatePaint();
		paint.Shader = null;
		paint.Color = SKColors.Black;
		canvas.Save();
		canvas.Translate(anchor.X, anchor.Y);
		canvas.RotateDegrees(rotationDegrees);
		SKRect bulbBounds = new SKRect((0f - bulbWidth) * 0.5f, bulbWidth * 0.34f, bulbWidth * 0.5f, bulbWidth * 1.78f);
		SKColor highlight = LerpColor(LerpColor(color, SKColors.Black, 0.55f), LerpColor(color, SKColors.White, 0.5f), Clamp01(lightLevel));
		SKColor shadow = LerpColor(LerpColor(color, SKColors.Black, 0.7f), color, Clamp01(lightLevel));
		SKColor[] bulbColors = GradientColors(2);
		bulbColors[0] = highlight.WithAlpha((byte)(255f * opacity));
		bulbColors[1] = shadow.WithAlpha((byte)(255f * opacity));
		float[] bulbStops = GradientStops(2);
		bulbStops[0] = 0f;
		bulbStops[1] = 1f;
		SKShader bulbShader;
		var key = new BulbShaderKey(bulbWidth, bulbColors[0], bulbColors[1]);
		Dictionary<BulbShaderKey, SKShader> cache = _bulbShaders ??= new Dictionary<BulbShaderKey, SKShader>();
		if (!cache.TryGetValue(key, out bulbShader!))
		{
			bulbShader = CreateBulbShader(bulbWidth, bulbColors, bulbStops);
			if (cache.Count >= MaxCachedBulbShaders)
			{
				DisposeShaderCache(cache);
			}
			cache[key] = bulbShader;
		}
		try
		{
			paint.Shader = bulbShader;
			canvas.DrawOval(bulbBounds, paint);
		}
		finally
		{
			paint.Shader = null;
		}
		paint.Color = SocketColor.WithAlpha((byte)(255f * opacity));
		canvas.DrawRoundRect(new SKRect((0f - bulbWidth) * 0.3f, (0f - bulbWidth) * 0.04f, bulbWidth * 0.3f, bulbWidth * 0.5f), bulbWidth * 0.08f, bulbWidth * 0.08f, paint);
		paint.Color = SKColors.White.WithAlpha((byte)(200f * opacity * (0.45f + 0.55f * Clamp01(lightLevel))));
		canvas.DrawOval(new SKRect((0f - bulbWidth) * 0.3f, bulbWidth * 0.62f, (0f - bulbWidth) * 0.1f, bulbWidth * 1.08f), paint);
		canvas.Restore();
	}

	private static bool TryDrawBulbGlowSnapshot(SKCanvas canvas, SKPoint center, float radius, SKColor color, float lightLevel)
	{
		GRRecordingContext? context = canvas.Context;
		if (context != null)
		{
			return false;
		}
		nint contextHandle = 0;
		Dictionary<BulbGlowSnapshotKey, BulbGlowSnapshot> cache = _bulbGlowSnapshots ??= new Dictionary<BulbGlowSnapshotKey, BulbGlowSnapshot>();
		if (_bulbGlowSnapshotContext != contextHandle)
		{
			DisposeBulbGlowSnapshots(cache);
			_bulbGlowSnapshotContext = contextHandle;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		var key = new BulbGlowSnapshotKey(center, radius, color, matrix, contextHandle);
		if (!cache.TryGetValue(key, out BulbGlowSnapshot? snapshot))
		{
			SKRect local = SKRect.Create(center.X - radius, center.Y - radius, radius * 2f, radius * 2f);
			local.Inflate(2f, 2f);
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
			using SKSurfaceProperties properties = new(SKPixelGeometry.Unknown);
			using SKSurface? surface = context == null
				? SKSurface.Create(info)
				: SKSurface.Create(context, budgeted: true, info, properties);
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Concat(matrix);
			DrawBulbGlowDirect(target, center, radius, color, 1f);
			SKImage? image = surface.Snapshot();
			if (image == null)
			{
				return false;
			}
			if (cache.Count >= MaxCachedBulbGlowSnapshots)
			{
				DisposeBulbGlowSnapshots(cache);
			}
			snapshot = new BulbGlowSnapshot(image, new SKRectI(left, top, right, bottom));
			cache[key] = snapshot;
		}
		SKPaint paint = _bulbPaint ??= CreatePaint();
		paint.Shader = null;
		paint.MaskFilter = null;
		paint.Color = SKColors.White.WithAlpha((byte)(255f * lightLevel));
		int save = canvas.Save();
		try
		{
			canvas.ResetMatrix();
			canvas.DrawImage(snapshot.Image, snapshot.Bounds.Left, snapshot.Bounds.Top, new SKSamplingOptions(SKFilterMode.Nearest), paint);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private static void DrawBulbGlowDirect(SKCanvas canvas, SKPoint glowCenter, float glowRadius, SKColor color, float glowOpacity)
	{
		SKPaint paint = _bulbPaint ??= CreatePaint();
		paint.Color = SKColors.Black;
		SKColor[] glowColors = GradientColors(3);
		glowColors[0] = color.WithAlpha((byte)(154f * glowOpacity));
		glowColors[1] = color.WithAlpha((byte)(52f * glowOpacity));
		glowColors[2] = color.WithAlpha(0);
		float[] glowStops = GradientStops(3);
		glowStops[0] = 0f;
		glowStops[1] = 0.38f;
		glowStops[2] = 1f;
		var glowKey = new BulbGlowShaderKey(glowColors[0], glowColors[1]);
		Dictionary<BulbGlowShaderKey, SKShader> glowCache = _bulbGlowShaders ??= new Dictionary<BulbGlowShaderKey, SKShader>();
		if (!glowCache.TryGetValue(glowKey, out SKShader? glowShader))
		{
			glowShader = CreateBulbGlowShader(SKPoint.Empty, 1f, glowColors, glowStops);
			if (glowCache.Count >= MaxCachedBulbGlowShaders)
			{
				DisposeShaderCache(glowCache);
			}
			glowCache[glowKey] = glowShader;
		}
		int glowSave = canvas.Save();
		try
		{
			canvas.Translate(glowCenter.X, glowCenter.Y);
			canvas.Scale(glowRadius);
			paint.Shader = glowShader;
			canvas.DrawCircle(0f, 0f, 1f, paint);
		}
		finally
		{
			canvas.RestoreToCount(glowSave);
			paint.Shader = null;
		}
	}

	private static void DisposeBulbGlowSnapshots(Dictionary<BulbGlowSnapshotKey, BulbGlowSnapshot> cache)
	{
		foreach (BulbGlowSnapshot snapshot in cache.Values)
		{
			snapshot.Image.Dispose();
		}
		cache.Clear();
	}

	private static SKShader CreateBulbGlowShader(SKPoint center, float radius, SKColor[] colors, float[] stops) =>
		SKShader.CreateRadialGradient(center, radius, colors, stops, SKShaderTileMode.Clamp);

	private static void DisposeShaderCache<TKey>(Dictionary<TKey, SKShader> cache) where TKey : notnull
	{
		foreach (SKShader shader in cache.Values)
		{
			shader.Dispose();
		}
		cache.Clear();
	}

	private static SKShader CreateBulbShader(float bulbWidth, SKColor[] colors, float[] stops) =>
		SKShader.CreateRadialGradient(new SKPoint((0f - bulbWidth) * 0.1f, bulbWidth * 0.95f),
			bulbWidth * 0.95f, colors, stops, SKShaderTileMode.Clamp);
}
