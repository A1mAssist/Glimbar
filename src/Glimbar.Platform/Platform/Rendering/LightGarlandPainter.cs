using System;
using System.Collections.Generic;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering;

public static class LightGarlandPainter
{
	public record struct BulbPlace(int Index, SKPoint At, float Slope);

	public const string ChristmasThemeName = "christmas";

	private static readonly SKColor[] BulbColors = new SKColor[4]
	{
		new SKColor(byte.MaxValue, 69, 58),
		new SKColor(byte.MaxValue, 196, 69),
		new SKColor(59, 217, 107),
		new SKColor(76, 158, byte.MaxValue)
	};

	private static readonly SKColor SocketColor = new SKColor(30, 59, 42);

	private static readonly SKColor WireColor = new SKColor(20, 42, 29);

	private static readonly SKColor SnowHighlight = new SKColor(250, 252, byte.MaxValue);

	private static readonly SKColor SnowShadow = new SKColor(200, 214, 230);

	private static readonly SKColor LeafShadow = new SKColor(15, 74, 38);

	private static readonly SKColor LeafHighlight = new SKColor(46, 138, 74);

	private static readonly SKColor BerryColor = new SKColor(216, 31, 46);

	private const float SnowSectionWidth = 19f;

	[ThreadStatic]
	private static SKPaint? _bulbPaint;

	[ThreadStatic]
	private static SKPaint? _wirePaint;

	[ThreadStatic]
	private static SKPaint? _hollyPaint;

	[ThreadStatic]
	private static SKPaint? _snowPaint;

	[ThreadStatic]
	private static SKPaint? _cornerSnowPaint;

	[ThreadStatic]
	private static SKColor[][]? _gradientColors;

	[ThreadStatic]
	private static float[][]? _gradientStops;

	private static readonly float[] LeafAngles = [-32f, 212f];

	private static readonly (float X, float Y)[] BerryOffsets = [(-0.1f, 0.05f), (0.12f, 0.1f), (0.01f, -0.12f)];

	private static readonly bool[] CornerSides = [true, false];

	private static readonly SKPath HollyLeafPath = CreateHollyLeafPath();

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
	private const int GarlandMinLightStep = 40;
	private const int GarlandLightStepCount = 24;
	private const int MaxCachedBulbAtlases = 4;
	private const int MaxBulbAtlasPixels = 4_000_000;
	private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest);

	[ThreadStatic]
	private static Dictionary<BulbSnapshotKey, BulbSnapshot>? _bulbSnapshots;

	internal readonly record struct BulbAtlasKey(SKRect Bounds, float Radius, float Flare, SKMatrix Matrix, float BulbWidth);

	private sealed class BulbAtlas : IDisposable
	{
		private readonly SKRect[] _sources;
		private readonly SKRotationScaleMatrix[] _transforms;
		private readonly SKRect[] _drawSources;
		private readonly int _bulbCount;

		public SKImage Image { get; }

		public BulbAtlas(SKImage image, SKRect[] sources, SKRotationScaleMatrix[] transforms, int bulbCount, int hollyCount)
		{
			Image = image;
			_sources = sources;
			_transforms = transforms;
			_bulbCount = bulbCount;
			_drawSources = new SKRect[bulbCount + hollyCount];
		}

		public void Draw(SKCanvas canvas, float time)
		{
			for (int bulbIndex = 0; bulbIndex < _bulbCount; bulbIndex++)
			{
				float brightness = 0.82f + 0.18f * MathF.Sin(time * 2.1f + bulbIndex * 1.7f);
				int lightStep = (int)MathF.Round(Clamp01(brightness) * (BulbLightSteps - 1));
				int variant = Math.Clamp(lightStep - GarlandMinLightStep, 0, GarlandLightStepCount - 1);
				_drawSources[bulbIndex] = _sources[bulbIndex * GarlandLightStepCount + variant];
			}
			for (int index = _bulbCount; index < _drawSources.Length; index++)
				_drawSources[index] = _sources[index * GarlandLightStepCount];
			int save = canvas.Save();
			try
			{
				canvas.ResetMatrix();
				canvas.DrawAtlas(Image, _drawSources, _transforms, NearestSampling, null);
			}
			finally
			{
				canvas.RestoreToCount(save);
			}
		}

		public void Dispose()
		{
			Image.Dispose();
		}
	}

	[ThreadStatic]
	private static Dictionary<BulbAtlasKey, BulbAtlas>? _bulbAtlases;

	[ThreadStatic]
	private static List<BulbAtlasKey>? _bulbAtlasOrder;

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

	private static SKPaint CreatePaint() => new SKPaint { IsAntialias = true };

	private static SKColor[] GradientColors(int count)
	{
		SKColor[][] cache = _gradientColors ??= new SKColor[5][];
		return cache[count] ??= new SKColor[count];
	}

	private static float[] GradientStops(int count)
	{
		float[][] cache = _gradientStops ??= new float[5][];
		return cache[count] ??= new float[count];
	}

	public static bool IsChristmasTheme(ThemePalette theme)
	{
		return theme.Name == ChristmasThemeName;
	}

	public static SKColor GetBulbColor(int index)
	{
		return BulbColors[(index % BulbColors.Length + BulbColors.Length) % BulbColors.Length];
	}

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

	internal static bool TryDrawBulbAtlas(SKCanvas canvas, IReadOnlyList<BulbPlace> bulbs, IReadOnlyList<float> angles,
		float bulbWidth, float time, BulbAtlasKey key, IReadOnlyList<SKPoint> anchors)
	{
		if (canvas.Context == null || bulbs.Count == 0 || bulbs.Count != angles.Count || bulbs.Count > 32 || anchors.Count == 0)
		{
			return false;
		}
		Dictionary<BulbAtlasKey, BulbAtlas> cache = _bulbAtlases ??= new Dictionary<BulbAtlasKey, BulbAtlas>();
		List<BulbAtlasKey> order = _bulbAtlasOrder ??= new List<BulbAtlasKey>();
		if (!cache.TryGetValue(key, out BulbAtlas? atlas))
		{
			atlas = CreateBulbAtlas(bulbs, angles, bulbWidth, key, anchors);
			if (atlas == null)
			{
				return false;
			}
			if (cache.Count >= MaxCachedBulbAtlases)
			{
				BulbAtlasKey oldest = order[0];
				order.RemoveAt(0);
				cache[oldest].Dispose();
				cache.Remove(oldest);
			}
			cache[key] = atlas;
			order.Add(key);
		}
		atlas.Draw(canvas, time);
		return true;
	}

	private static BulbAtlas? CreateBulbAtlas(IReadOnlyList<BulbPlace> bulbs, IReadOnlyList<float> angles,
		float bulbWidth, BulbAtlasKey key, IReadOnlyList<SKPoint> anchors)
	{
		float glowRadius = bulbWidth * 3.1f;
		float padding = MathF.Max(bulbWidth * 2f, glowRadius + 2f);
		const float hollySize = 15f;
		float hollyPadding = hollySize * 1.1f;
		SKPoint[] hollyCenters =
		[
			new SKPoint(anchors[0].X - 2f, anchors[0].Y + 1.5f),
			new SKPoint(anchors[^1].X + 2f, anchors[^1].Y + 1.5f)
		];
		bool[] hollyMirror = [false, true];
		int columnCount = bulbs.Count + 2;
		SKRect[] bounds = new SKRect[columnCount];
		int maxWidth = 0;
		int maxHeight = 0;
		for (int bulbIndex = 0; bulbIndex < columnCount; bulbIndex++)
		{
			SKPoint anchor = bulbIndex < bulbs.Count ? bulbs[bulbIndex].At : hollyCenters[bulbIndex - bulbs.Count];
			float tilePadding = bulbIndex < bulbs.Count ? padding : hollyPadding;
			SKRect device = key.Matrix.MapRect(SKRect.Create(anchor.X - tilePadding, anchor.Y - tilePadding, tilePadding * 2f, tilePadding * 2f));
			int left = (int)MathF.Floor(device.Left);
			int top = (int)MathF.Floor(device.Top);
			int right = (int)MathF.Ceiling(device.Right);
			int bottom = (int)MathF.Ceiling(device.Bottom);
			int width = right - left;
			int height = bottom - top;
			if (width <= 0 || height <= 0 || width > 256 || height > 256)
			{
				return null;
			}
			bounds[bulbIndex] = new SKRect(left, top, right, bottom);
			maxWidth = Math.Max(maxWidth, width);
			maxHeight = Math.Max(maxHeight, height);
		}
		long atlasPixelCount = (long)maxWidth * columnCount * maxHeight * GarlandLightStepCount;
		int atlasWidth = maxWidth * columnCount;
		int atlasHeight = maxHeight * GarlandLightStepCount;
		if (atlasWidth > 4096 || atlasHeight > 4096 || atlasPixelCount > MaxBulbAtlasPixels)
		{
			return null;
		}
		using SKBitmap atlasBitmap = new(new SKImageInfo(atlasWidth, atlasHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
		atlasBitmap.Erase(SKColors.Transparent);
		using SKBitmap tileBitmap = new(new SKImageInfo(maxWidth, maxHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
		using SKCanvas tileCanvas = new(tileBitmap);
		Span<byte> atlasPixelBuffer = atlasBitmap.GetPixelSpan();
		int atlasStride = atlasBitmap.RowBytes;
		int tileStride = tileBitmap.RowBytes;
		SKRect[] sources = new SKRect[columnCount * GarlandLightStepCount];
		SKRotationScaleMatrix[] transforms = new SKRotationScaleMatrix[columnCount];
		for (int bulbIndex = 0; bulbIndex < bulbs.Count; bulbIndex++)
		{
			BulbPlace bulb = bulbs[bulbIndex];
			SKColor color = GetBulbColor(bulb.Index);
			float angleDegrees = angles[bulbIndex];
			float angleRadians = angleDegrees * MathF.PI / 180f;
			SKPoint glowCenter = new SKPoint(bulb.At.X - MathF.Sin(angleRadians) * bulbWidth * 1.05f,
				bulb.At.Y + MathF.Cos(angleRadians) * bulbWidth * 1.05f);
			SKRect tileBounds = bounds[bulbIndex];
			int tileWidth = (int)tileBounds.Width;
			int tileHeight = (int)tileBounds.Height;
			int cellX = bulbIndex * maxWidth;
			for (int variant = 0; variant < GarlandLightStepCount; variant++)
			{
				int cellY = variant * maxHeight;
				float lightLevel = (GarlandMinLightStep + variant) / (float)(BulbLightSteps - 1);
				tileCanvas.Clear(SKColors.Transparent);
				tileCanvas.ResetMatrix();
				tileCanvas.Translate(-tileBounds.Left, -tileBounds.Top);
				tileCanvas.Concat(key.Matrix);
				DrawBulbGlowDirect(tileCanvas, glowCenter, glowRadius, color, lightLevel);
				DrawBulbBodyDirect(tileCanvas, bulb.At, bulbWidth, angleDegrees, color, lightLevel, 1f);
				tileCanvas.Flush();
				Span<byte> tilePixels = tileBitmap.GetPixelSpan();
				for (int row = 0; row < tileHeight; row++)
				{
					tilePixels.Slice(row * tileStride, tileWidth * 4)
						.CopyTo(atlasPixelBuffer.Slice((cellY + row) * atlasStride + cellX * 4, tileWidth * 4));
				}
				sources[bulbIndex * GarlandLightStepCount + variant] = new SKRect(cellX, cellY, cellX + tileWidth, cellY + tileHeight);
			}
			transforms[bulbIndex] = new SKRotationScaleMatrix(1f, 0f, tileBounds.Left, tileBounds.Top);
		}
		for (int hollyIndex = 0; hollyIndex < 2; hollyIndex++)
		{
			int column = bulbs.Count + hollyIndex;
			SKRect tileBounds = bounds[column];
			int tileWidth = (int)tileBounds.Width;
			int tileHeight = (int)tileBounds.Height;
			int cellX = column * maxWidth;
			tileCanvas.Clear(SKColors.Transparent);
			tileCanvas.ResetMatrix();
			tileCanvas.Translate(-tileBounds.Left, -tileBounds.Top);
			tileCanvas.Concat(key.Matrix);
			DrawHollyDirect(tileCanvas, hollyCenters[hollyIndex], hollySize, 20f, hollyMirror[hollyIndex], 1f);
			tileCanvas.Flush();
			Span<byte> tilePixels = tileBitmap.GetPixelSpan();
			for (int row = 0; row < tileHeight; row++)
			{
				tilePixels.Slice(row * tileStride, tileWidth * 4)
					.CopyTo(atlasPixelBuffer.Slice(row * atlasStride + cellX * 4, tileWidth * 4));
			}
			sources[column * GarlandLightStepCount] = new SKRect(cellX, 0, cellX + tileWidth, tileHeight);
			transforms[column] = new SKRotationScaleMatrix(1f, 0f, tileBounds.Left, tileBounds.Top);
		}
		atlasBitmap.SetImmutable();
		return new BulbAtlas(SKImage.FromBitmap(atlasBitmap), sources, transforms, bulbs.Count, 2);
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

	public static List<BulbPlace> LayoutBulbs(IReadOnlyList<SKPoint> anchors, float sag, int bulbsPerSpan)
	{
		List<BulbPlace> bulbs = new List<BulbPlace>();
		for (int span = 0; span + 1 < anchors.Count; span++)
		{
			for (int slot = 0; slot < bulbsPerSpan; slot++)
			{
				float t = ((float)slot + 0.5f) / (float)bulbsPerSpan;
				var (point, slope) = SampleWire(anchors[span], anchors[span + 1], sag, t);
				bulbs.Add(new BulbPlace(bulbs.Count, point, slope));
			}
		}
		return bulbs;
	}

	public static void DrawWire(SKCanvas canvas, IReadOnlyList<SKPoint> anchors, float sag, float strokeWidth, float opacity)
	{
		if (anchors.Count < 2 || opacity <= 0.01f)
		{
			return;
		}
		using SKPath? wirePath = CreateWirePath(anchors, sag);
		if (wirePath is not null)
		{
			DrawWire(canvas, wirePath, strokeWidth, opacity);
		}
	}

	public static SKPath? CreateWirePath(IReadOnlyList<SKPoint> anchors, float sag)
	{
		if (anchors.Count < 2)
		{
			return null;
		}
		using var wire = new SKPathBuilder();
		wire.MoveTo(anchors[0]);
		for (int index = 0; index + 1 < anchors.Count; index++)
		{
			SKPoint start = anchors[index];
			SKPoint end = anchors[index + 1];
			wire.QuadTo((start.X + end.X) / 2f, (start.Y + end.Y) / 2f + 2f * sag, end.X, end.Y);
		}
		return wire.Detach();
	}

	public static void DrawWire(SKCanvas canvas, SKPath wirePath, float strokeWidth, float opacity)
	{
		if (opacity <= 0.01f)
		{
			return;
		}
		SKPaint paint = _wirePaint ??= CreatePaint();
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = strokeWidth;
		paint.StrokeCap = SKStrokeCap.Round;
		paint.Color = WireColor.WithAlpha((byte)(230f * Clamp01(opacity)));
		canvas.DrawPath(wirePath, paint);
	}

	private static (SKPoint Point, float Slope) SampleWire(SKPoint start, SKPoint end, float sag, float t)
	{
		SKPoint control = new SKPoint((start.X + end.X) / 2f, (start.Y + end.Y) / 2f + 2f * sag);
		float u = 1f - t;
		SKPoint point = new SKPoint(
			u * u * start.X + 2f * u * t * control.X + t * t * end.X,
			u * u * start.Y + 2f * u * t * control.Y + t * t * end.Y);
		float dx = 2f * u * (control.X - start.X) + 2f * t * (end.X - control.X);
		float dy = 2f * u * (control.Y - start.Y) + 2f * t * (end.Y - control.Y);
		return (Point: point, Slope: (MathF.Abs(dx) < 0.001f) ? 0f : (dy / dx));
	}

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

	public sealed class SnowDriftGeometry : IDisposable
	{
		private readonly record struct Sparkle(float X, float Y, float Radius, float Alpha);

		private readonly float _left;
		private readonly float _right;
		private readonly float _snowDepth;
		private readonly int _seed;
		private readonly Func<float, float> _edgeY;
		private readonly float _midpointY;
		private SKPath? _ridgePath;
		private SKPath? _driftPath;
		private SKMaskFilter? _shadowBlur;
		private readonly SKColor[] _snowColors = new SKColor[3];
		private SKShader? _snowShader;
		private float _shaderOpacity = float.NaN;
		private Sparkle[]? _sparkles;
		private SKImage? _snapshot;
		private SKRectI _snapshotBounds;
		private (SKMatrix Matrix, nint Context)? _snapshotKey;

		internal SnowDriftGeometry(float left, float right, Func<float, float> edgeY, float snowDepth, int seed)
		{
			_left = left;
			_right = right;
			_edgeY = edgeY;
			_snowDepth = snowDepth;
			_seed = seed;
			_midpointY = edgeY((left + right) / 2f);
		}

		public float TopAt(float x) => _edgeY(x) - DepthAt(x);

		public void Draw(SKCanvas canvas, float opacity)
		{
			opacity = Clamp01(opacity);
			if (opacity <= 0.01f || _right - _left < 4f)
			{
				return;
			}
			EnsurePaths();
			if (opacity >= 0.999f && TryDrawSnapshot(canvas))
			{
				return;
			}
			DrawDirect(canvas, opacity);
		}

		private void DrawDirect(SKCanvas canvas, float opacity)
		{
			SKPaint paint = _snowPaint ??= CreatePaint();
			paint.MaskFilter = _shadowBlur;
			paint.Color = new SKColor(5, 16, 24, (byte)(85f * opacity));
			canvas.Save();
			canvas.Translate(0f, 1.6f);
			canvas.DrawPath(_driftPath!, paint);
			canvas.Restore();
			paint.MaskFilter = null;
			if (_snowShader is null || _shaderOpacity != opacity)
			{
				_snowShader?.Dispose();
				_snowColors[0] = SnowHighlight.WithAlpha((byte)(255f * opacity));
				_snowColors[1] = new SKColor(240, 245, 252, (byte)(255f * opacity));
				_snowColors[2] = SnowShadow.WithAlpha((byte)(255f * opacity));
				float[] snowStops = GradientStops(3);
				snowStops[0] = 0f;
				snowStops[1] = 0.5f;
				snowStops[2] = 1f;
				_snowShader = SKShader.CreateLinearGradient(new SKPoint(0f, _midpointY - _snowDepth),
					new SKPoint(0f, _midpointY + 2.5f), _snowColors, snowStops, SKShaderTileMode.Clamp);
				_shaderOpacity = opacity;
			}
			paint.Color = SKColors.White;
			paint.Shader = _snowShader;
			canvas.DrawPath(_driftPath!, paint);
			paint.Shader = null;
			paint.Style = SKPaintStyle.Stroke;
			paint.StrokeWidth = 0.7f;
			paint.Color = new SKColor(127, 151, 178, (byte)(140f * opacity));
			canvas.DrawPath(_ridgePath!, paint);
			paint.Style = SKPaintStyle.Fill;
			Sparkle[] sparkles = _sparkles ??= CreateSparkles();
			for (int index = 0; index < sparkles.Length; index++)
			{
				Sparkle sparkle = sparkles[index];
				paint.Color = SKColors.White.WithAlpha((byte)(sparkle.Alpha * opacity));
				canvas.DrawCircle(sparkle.X, sparkle.Y, sparkle.Radius, paint);
			}
		}

		private bool TryDrawSnapshot(SKCanvas canvas)
		{
			SKMatrix matrix = canvas.TotalMatrix;
			GRRecordingContext? context = canvas.Context;
			nint contextHandle = context?.Handle ?? 0;
			if (context is { IsAbandoned: true })
			{
				return false;
			}
			if (_snapshot != null && _snapshotKey == (matrix, contextHandle) &&
				(context == null || _snapshot.IsValid(context)))
			{
				DrawSnapshot(canvas);
				return true;
			}
			_snapshot?.Dispose();
			_snapshot = null;
			_snapshotKey = null;
			SKRect local = _driftPath!.Bounds;
			if (_ridgePath is not null)
			{
				local.Union(_ridgePath.Bounds);
			}
			local.Inflate(8f, 8f);
			SKRect device = matrix.MapRect(local);
			int left = (int)MathF.Floor(device.Left);
			int top = (int)MathF.Floor(device.Top);
			int right = (int)MathF.Ceiling(device.Right);
			int bottom = (int)MathF.Ceiling(device.Bottom);
			int width = right - left;
			int height = bottom - top;
			if (width <= 0 || height <= 0 || width > 8192 || height > 2048 || (long)width * height > 4_000_000)
			{
				return false;
			}
			SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKSurface? surface = context == null
				? SKSurface.Create(info)
				: SKSurface.Create(context, budgeted: true, info, new SKSurfaceProperties(SKPixelGeometry.Unknown));
			if (surface == null)
			{
				return false;
			}
			SKCanvas target = surface.Canvas;
			target.Clear(SKColors.Transparent);
			target.Translate(-left, -top);
			target.Concat(matrix);
			DrawDirect(target, 1f);
			_snapshot = surface.Snapshot();
			if (_snapshot == null)
			{
				return false;
			}
			_snapshotBounds = new SKRectI(left, top, right, bottom);
			_snapshotKey = (matrix, contextHandle);
			DrawSnapshot(canvas);
			return true;
		}

		private void DrawSnapshot(SKCanvas canvas)
		{
			int save = canvas.Save();
			try
			{
				canvas.ResetMatrix();
				canvas.DrawImage(_snapshot!, _snapshotBounds.Left, _snapshotBounds.Top, new SKSamplingOptions(SKFilterMode.Nearest));
			}
			finally
			{
				canvas.RestoreToCount(save);
			}
		}

		private Sparkle[] CreateSparkles()
		{
			int sparkleCount = (int)((_right - _left) / 7f);
			Sparkle[] sparkles = new Sparkle[sparkleCount];
			int count = 0;
			for (int index = 0; index < sparkleCount; index++)
			{
				float x = _left + HashToUnitFloat(_seed * 131 + index * 7) * (_right - _left);
				float depth = DepthAt(x);
				if (!(depth < _snowDepth * 0.35f))
				{
					float y = TopAt(x) + 1f + HashToUnitFloat(_seed * 17 + index * 13) * depth * 0.5f;
					float alpha = 160f + 95f * HashToUnitFloat(index * 3 + _seed);
					float radius = 0.4f + 0.35f * HashToUnitFloat(index * 5 + _seed);
					sparkles[count++] = new Sparkle(x, y, radius, alpha);
				}
			}
			if (count != sparkles.Length)
			{
				Array.Resize(ref sparkles, count);
			}
			return sparkles;
		}

		private void EnsurePaths()
		{
			if (_ridgePath is not null)
			{
				return;
			}
			using var ridge = new SKPathBuilder();
			using var drift = new SKPathBuilder();
			drift.MoveTo(_left, _edgeY(_left));
			for (float x = _left; x <= _right; x++)
			{
				float y = TopAt(x);
				drift.LineTo(x, y);
				if (x == _left)
				{
					ridge.MoveTo(x, y);
				}
				else
				{
					ridge.LineTo(x, y);
				}
			}
			drift.LineTo(_right, _edgeY(_right));
			for (float x = _right; x >= _left; x--)
			{
				float overhang = ((DepthAt(x) > _snowDepth * 0.25f) ? (1.2f + GetSnowOverhang(x, _seed)) : 0.2f);
				drift.LineTo(x, _edgeY(x) + overhang);
			}
			drift.Close();
			_ridgePath = ridge.Detach();
			_driftPath = drift.Detach();
			_shadowBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.3f);
		}

		private float DepthAt(float x)
		{
			float slope = MathF.Abs(_edgeY(x + 0.75f) - _edgeY(x - 0.75f)) / 1.5f;
			float attenuation = Clamp01(1f - slope * 0.85f);
			float section = (x - _left) / SnowSectionWidth;
			int index = (int)MathF.Floor(section);
			float offset = 2f * (section - index) - 1f;
			float arc = MathF.Sqrt(MathF.Max(0f, 1f - offset * offset));
			float variation = 0.78f + 0.22f * HashToUnitFloat(index * 41 + _seed);
			return _snowDepth * (0.42f + 0.58f * arc * variation) * attenuation * attenuation;
		}

		public void Dispose()
		{
			_ridgePath?.Dispose();
			_driftPath?.Dispose();
			_shadowBlur?.Dispose();
			_ridgePath = null;
			_driftPath = null;
			_shadowBlur = null;
			_snowShader?.Dispose();
			_snowShader = null;
			_snapshot?.Dispose();
			_snapshot = null;
			_snapshotKey = null;
		}
	}

	public static SnowDriftGeometry CreateSnowDriftGeometry(float left, float right, Func<float, float> edgeY, float snowDepth, int seed) =>
		new(left, right, edgeY, snowDepth, seed);

	public static Func<float, float> DrawSnowDrift(SKCanvas canvas, float left, float right, Func<float, float> edgeY, float snowDepth, int seed, float opacity)
	{
		using SnowDriftGeometry geometry = new(left, right, edgeY, snowDepth, seed);
		geometry.Draw(canvas, opacity);
		return geometry.TopAt;
	}

	public static float GetBottomEdgeY(SKRect bounds, float cornerRadius, float x)
	{
		return bounds.Bottom - GetRoundedCornerInset(bounds, cornerRadius, x);
	}

	public static float GetTopEdgeY(SKRect bounds, float cornerRadius, float x)
	{
		return bounds.Top + GetRoundedCornerInset(bounds, cornerRadius, x);
	}

	private static float GetRoundedCornerInset(SKRect bounds, float cornerRadius, float x)
	{
		float distanceToSide = MathF.Min(x - bounds.Left, bounds.Right - x);
		if (distanceToSide >= cornerRadius)
		{
			return 0f;
		}
		float offset = cornerRadius - MathF.Max(0f, distanceToSide);
		return cornerRadius - MathF.Sqrt(MathF.Max(0f, cornerRadius * cornerRadius - offset * offset));
	}

	public sealed class CornerSnowBankGeometry : IDisposable
	{
		private readonly record struct Sparkle(float X, float Y, float Radius, float Alpha);

		private readonly SKRect _bounds;
		private readonly float _cornerRadius;
		private readonly float _bankHeight;
		private readonly float _bankWidth;
		private readonly SKPath _bankPath;
		private readonly SKPath _edgePath;
		private readonly bool _valid;
		private readonly SKColor[] _bankColors = new SKColor[2];
		private SKShader? _bankShader;
		private float _shaderOpacity = float.NaN;
		private readonly Sparkle[] _sparkles;

		internal CornerSnowBankGeometry(SKRect bounds, float cornerRadius, float bankHeight, float bankWidth)
		{
			_bounds = bounds;
			_cornerRadius = MathF.Min(cornerRadius, bounds.Height / 2f);
			_bankHeight = bankHeight;
			_bankWidth = bankWidth;
			_valid = bounds.Width >= 2f * bankWidth + 20f && bankHeight >= 3f;
			using var bank = new SKPathBuilder();
			using var edge = new SKPathBuilder();
			if (_valid)
			{
				foreach (bool isLeft in CornerSides)
				{
					float startX = (isLeft ? bounds.Left : bounds.Right);
					float direction = (isLeft ? 1f : (-1f));
					bank.MoveTo(startX, bounds.Bottom + 1f);
					bool startEdge = true;
					for (float offset = 0f; offset <= bankWidth; offset += 1.5f)
					{
						float falloff = MathF.Pow(1f - MathF.Pow(offset / bankWidth, 1.4f), 1.6f);
						float ripple = 1f + 0.06f * MathF.Sin(offset * 0.42f + (isLeft ? 0f : 2.1f));
						float y = bounds.Bottom - bankHeight * falloff * ripple;
						bank.LineTo(startX + direction * offset, y);
						if (y < GetBottomEdgeY(bounds, _cornerRadius, startX + direction * offset) - 0.3f)
						{
							if (startEdge)
							{
								edge.MoveTo(startX + direction * offset, y);
								startEdge = false;
							}
							else
							{
								edge.LineTo(startX + direction * offset, y);
							}
						}
					}
					bank.LineTo(startX + direction * bankWidth, bounds.Bottom + 1f);
					bank.Close();
				}
			}
			_bankPath = bank.Detach();
			_edgePath = edge.Detach();
			_sparkles = CreateSparkles();
		}

		private Sparkle[] CreateSparkles()
		{
			Sparkle[] sparkles = new Sparkle[14];
			int count = 0;
			for (int index = 0; index < 14; index++)
			{
				bool isLeft = index % 2 == 0;
				float offset = 14f + HashToUnitFloat(index * 19 + 3) * (_bankWidth * 0.6f);
				float falloff = MathF.Pow(1f - MathF.Pow(offset / _bankWidth, 1.4f), 1.6f);
				float x = (isLeft ? (_bounds.Left + offset) : (_bounds.Right - offset));
				float y = _bounds.Bottom - _bankHeight * falloff * (0.25f + 0.6f * HashToUnitFloat(index * 23 + 5));
				if (!(y > GetBottomEdgeY(_bounds, _cornerRadius, x) - 1f))
				{
					float radius = 0.45f + 0.35f * HashToUnitFloat(index * 31 + 1);
					float alpha = 176f + 79f * HashToUnitFloat(index * 29);
					sparkles[count++] = new Sparkle(x, y, radius, alpha);
				}
			}
			if (count != sparkles.Length)
			{
				Array.Resize(ref sparkles, count);
			}
			return sparkles;
		}

		public void Draw(SKCanvas canvas, float opacity)
		{
			opacity = Clamp01(opacity);
			if (!_valid || opacity <= 0.01f)
			{
				return;
			}
			if (_bankShader is null || _shaderOpacity != opacity)
			{
				_bankShader?.Dispose();
				_bankColors[0] = new SKColor(250, 252, byte.MaxValue, (byte)(240f * opacity));
				_bankColors[1] = new SKColor(210, 222, 236, (byte)(224f * opacity));
				_bankShader = SKShader.CreateLinearGradient(new SKPoint(0f, _bounds.Bottom - _bankHeight),
					new SKPoint(0f, _bounds.Bottom), _bankColors, SKShaderTileMode.Clamp);
				_shaderOpacity = opacity;
			}
			SKPaint bankPaint = _cornerSnowPaint ??= CreatePaint();
			bankPaint.Color = SKColors.White;
			bankPaint.Shader = _bankShader;
			canvas.DrawPath(_bankPath, bankPaint);
			bankPaint.Shader = null;
			bankPaint.Style = SKPaintStyle.Stroke;
			bankPaint.StrokeWidth = 0.7f;
			bankPaint.Color = new SKColor(138, 160, 186, (byte)(128f * opacity));
			canvas.DrawPath(_edgePath, bankPaint);
			bankPaint.Style = SKPaintStyle.Fill;
			bankPaint.Color = SKColors.White;
			for (int index = 0; index < _sparkles.Length; index++)
			{
				Sparkle sparkle = _sparkles[index];
				bankPaint.Color = SKColors.White.WithAlpha((byte)(sparkle.Alpha * opacity));
				canvas.DrawCircle(sparkle.X, sparkle.Y, sparkle.Radius, bankPaint);
			}
		}

		public void Dispose()
		{
			_bankPath.Dispose();
			_edgePath.Dispose();
			_bankShader?.Dispose();
			_bankShader = null;
		}
	}

	public static CornerSnowBankGeometry CreateCornerSnowBanksGeometry(SKRect bounds, float cornerRadius, float bankHeight, float bankWidth) =>
		new(bounds, cornerRadius, bankHeight, bankWidth);

	public static void DrawCornerSnowBanks(SKCanvas canvas, SKRect bounds, float cornerRadius, float bankHeight, float bankWidth, float opacity)
	{
		using CornerSnowBankGeometry geometry = new(bounds, cornerRadius, bankHeight, bankWidth);
		geometry.Draw(canvas, opacity);
	}

	private static float GetSnowOverhang(float x, int seed)
	{
		int section = (int)MathF.Floor(x / 23f);
		if (HashToUnitFloat(section * 29 + seed) < 0.55f)
		{
			return 0f;
		}
		float center = ((float)section + 0.3f + 0.4f * HashToUnitFloat(section * 31 + seed + 1)) * 23f;
		float height = 1f + 1.8f * HashToUnitFloat(section * 37 + seed + 2);
		float offset = (x - center) / 4.2f;
		return height * MathF.Exp((0f - offset) * offset * offset * offset);
	}

	public static void DrawSnowflake(SKCanvas canvas, SKPaint paint, float x, float y, float radius, float rotationDegrees, SKColor color)
	{
		canvas.Save();
		canvas.Translate(x, y);
		canvas.RotateDegrees(rotationDegrees);
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = MathF.Max(0.8f, radius * 0.16f);
		paint.StrokeCap = SKStrokeCap.Round;
		paint.Color = color;
		for (int arm = 0; arm < 6; arm++)
		{
			canvas.DrawLine(0f, 0f, 0f, 0f - radius, paint);
			canvas.DrawLine(0f, (0f - radius) * 0.6f, (0f - radius) * 0.28f, (0f - radius) * 0.84f, paint);
			canvas.DrawLine(0f, (0f - radius) * 0.6f, radius * 0.28f, (0f - radius) * 0.84f, paint);
			canvas.RotateDegrees(60f);
		}
		canvas.Restore();
	}

	public static float HashToUnitFloat(int seed)
	{
		int hash = seed * -1640531535;
		int mixed = (hash ^ (hash >>> 15)) * -2048144777;
		return (float)(uint)((mixed ^ (mixed >>> 13)) & 0xFFFFFF) / 16777216f;
	}

	public static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);

	private static SKColor LerpColor(SKColor fromColor, SKColor toColor, float amount)
	{
		amount = Clamp01(amount);
		return new SKColor(
			(byte)(fromColor.Red + (toColor.Red - fromColor.Red) * amount),
			(byte)(fromColor.Green + (toColor.Green - fromColor.Green) * amount),
			(byte)(fromColor.Blue + (toColor.Blue - fromColor.Blue) * amount),
			(byte)(fromColor.Alpha + (toColor.Alpha - fromColor.Alpha) * amount));
	}
}
