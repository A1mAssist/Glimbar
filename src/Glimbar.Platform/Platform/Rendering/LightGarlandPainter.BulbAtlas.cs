using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	private const int GarlandMinLightStep = 40;
	private const int GarlandLightStepCount = 24;
	private const int MaxCachedBulbAtlases = 4;
	private const int MaxBulbAtlasPixels = 4_000_000;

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
}
