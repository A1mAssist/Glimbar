using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	internal const float GarlandBulbWidth = 3.3f;
	internal const float GarlandHollySize = 15f;

	internal static float GarlandBrightness(float time, int index) =>
		0.82f + 0.18f * MathF.Sin(time * 2.1f + index * 1.7f);

	// Layout changes every frame during expansion. Only the four colors and 24 GPU light levels are baked.
	internal sealed class BulbAtlas : IDisposable
	{
		private const int MinLightStep = 40; // round((0.82 - 0.18) * 63)
		private const int LightStepCount = BulbLightSteps - MinLightStep;
		private const float GlowOffset = GarlandBulbWidth * 1.05f;
		private const int TileSize = 24; // Center the entire 10.23 DIP glow, leaving room for filtering.
		private const int MinScale = 2;
		private const int MaxScale = 6;
		// Only the immutable raster is shared. Skia owns the upload in each GPU context.
		private static readonly (SKImage? Image, int Owners)[] Rasters = new (SKImage?, int)[MaxScale + 1];
		private (int Scale, SKImage? Image) _current, _previous;
		private readonly Dictionary<int, (SKRect[] Sources, SKRotationScaleMatrix[] Transforms)> _batches = [];

		internal void Draw(SKCanvas canvas, List<BulbPlace> bulbs, float[] angles, SKPoint[] anchors, float time)
		{
			// Oversample for rotation and fractional positions. Never key the texture by animated zoom or translation.
			int scale = Math.Clamp((int)MathF.Round(canvas.TotalMatrix.ScaleX * 1.5f), MinScale, MaxScale);
			int tile = TileSize * scale;
			float center = tile * 0.5f;
			// A zoom can cross the same scale boundary on every open and close. Keep both sides warm.
			if (_current.Scale != scale)
			{
				(_current, _previous) = (_previous, _current);
				if (_current.Scale != scale)
				{
					ReleaseImage(ref _current);
					lock (Rasters)
					{
						ref var raster = ref Rasters[scale];
						_current = (scale, raster.Image ??= CreateImage(scale));
						raster.Owners++;
					}
				}
			}
			// DrawAtlas uses the full array. A 400 DIP island crosses about ten batch sizes per reveal.
			int count = bulbs.Count + 2;
			if (!_batches.TryGetValue(count, out var batch))
			{
				if (_batches.Count >= 16) _batches.Clear();
				_batches[count] = batch = (new SKRect[count], new SKRotationScaleMatrix[count]);
			}
			for (int i = 0; i < bulbs.Count; i++)
			{
				BulbPlace bulb = bulbs[i];
				int step = (int)MathF.Round(GarlandBrightness(time, bulb.Index) * (BulbLightSteps - 1));
				batch.Sources[i] = SKRect.Create(bulb.Index % BulbColors.Length * tile, (step - MinLightStep) * tile, tile, tile);
				batch.Transforms[i] = SKRotationScaleMatrix.CreateDegrees(1f / scale, angles[i], bulb.At.X, bulb.At.Y,
					center, center - GlowOffset * scale);
			}
			for (int side = 0; side < 2; side++)
			{
				SKPoint point = HollyCenter(anchors, side);
				batch.Sources[bulbs.Count + side] = SKRect.Create(side * tile, LightStepCount * tile, tile, tile);
				batch.Transforms[bulbs.Count + side] = new SKRotationScaleMatrix(1f / scale, 0f,
					point.X - TileSize * 0.5f, point.Y - TileSize * 0.5f);
			}
			canvas.DrawAtlas(_current.Image!, batch.Sources, batch.Transforms, new SKSamplingOptions(SKFilterMode.Linear), null);
		}

		internal static SKPoint HollyCenter(SKPoint[] anchors, int side) => side == 0
			? new SKPoint(anchors[0].X - 2f, anchors[0].Y + 1.5f)
			: new SKPoint(anchors[^1].X + 2f, anchors[^1].Y + 1.5f);

		private static SKImage CreateImage(int scale)
		{
			int tile = TileSize * scale;
			using SKBitmap bitmap = new(new SKImageInfo(tile * BulbColors.Length, tile * (LightStepCount + 1),
				SKColorType.Bgra8888, SKAlphaType.Premul));
			using SKCanvas target = new(bitmap);
			target.Clear(SKColors.Transparent);
			target.Scale(scale);
			for (int column = 0; column < BulbColors.Length; column++)
			{
				float x = (column + 0.5f) * TileSize;
				SKColor color = BulbColors[column];
				for (int row = 0; row < LightStepCount; row++)
				{
					float y = (row + 0.5f) * TileSize;
					float level = (MinLightStep + row) / (float)(BulbLightSteps - 1);
					DrawBulbGlowDirect(target, new SKPoint(x, y), GarlandBulbWidth * 3.1f, color, level);
					DrawBulbBodyDirect(target, new SKPoint(x, y - GlowOffset), GarlandBulbWidth, 0f, color, level, 1f);
				}
				if (column < 2)
				{
					SKPoint point = new(x, (LightStepCount + 0.5f) * TileSize);
					DrawHollyDirect(target, point, GarlandHollySize, 20f, column == 1, 1f);
				}
			}
			bitmap.SetImmutable();
			return SKImage.FromBitmap(bitmap);
		}

		private static void ReleaseImage(ref (int Scale, SKImage? Image) slot)
		{
			if (slot.Image is null) return;
			lock (Rasters)
			{
				ref var raster = ref Rasters[slot.Scale];
				if (--raster.Owners == 0)
				{
					raster.Image = null;
					slot.Image.Dispose();
				}
			}
			slot = default;
		}

		public void Dispose()
		{
			ReleaseImage(ref _current);
			ReleaseImage(ref _previous);
			_batches.Clear();
		}
	}
}
