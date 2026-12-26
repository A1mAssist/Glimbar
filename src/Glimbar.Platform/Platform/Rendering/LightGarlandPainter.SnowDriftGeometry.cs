using System;
using System.Buffers;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	private const float SnowSectionWidth = 19f;
	private const float SnowShadowOffset = 1.6f;
	private const float SnowShadowSigma = 1.3f;

	[ThreadStatic]
	private static SKPaint? _snowPaint;

	[ThreadStatic]
	private static SKMaskFilter? _snowShadowBlur;

	[ThreadStatic]
	private static SKImageFilter? _snowDropShadow;

	public sealed class SnowDriftGeometry : IDisposable
	{
		private float _left;
		private float _right;
		private float _snowDepth;
		private readonly int _seed;
		private readonly Func<float, float>? _edgeY;
		private SKRect _island;
		private float _radius;
		private float _midpointY;
		private SKPath? _ridgePath;
		private SKPath? _driftPath;
		private bool _pathsReady;
		private SKShader? _snowShader;
		private float _shaderOpacity = float.NaN;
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

		internal SnowDriftGeometry(int seed) => _seed = seed;

		internal bool UpdateIslandTop(SKRect bounds, float radius)
		{
			if (_island.Left == bounds.Left && _island.Right == bounds.Right && _island.Top == bounds.Top && _radius == radius)
				return false;

			_island = bounds;
			_radius = radius;
			_left = bounds.Left + 1f;
			_right = bounds.Right - 1f;
			float depth = MathF.Min(5f, bounds.Top - 0.5f);
			float midpoint = EdgeY((_left + _right) / 2f);
			if (_midpointY != midpoint || _snowDepth != depth) _shaderOpacity = float.NaN;
			_midpointY = midpoint;
			_snowDepth = depth;
			_pathsReady = false;
			ReleaseSnapshot();
			return true;
		}

		private float EdgeY(float x) => _edgeY is null ? GetTopEdgeY(_island, _radius, x) : _edgeY(x);

		public float TopAt(float x) => EdgeY(x) - DepthAt(x);

		public void Draw(SKCanvas canvas, float opacity) => Draw(canvas, opacity, allowSnapshot: true);

		internal void Draw(SKCanvas canvas, float opacity, bool allowSnapshot)
		{
			opacity = Clamp01(opacity);
			if (opacity <= 0.01f || _right - _left < 4f)
			{
				return;
			}
			EnsurePaths();
			if (allowSnapshot && opacity >= 0.999f && TryDrawSnapshot(canvas))
			{
				return;
			}
			DrawDirect(canvas, opacity);
		}

		private void DrawDirect(SKCanvas canvas, float opacity)
		{
			if (_snowShader is null || _shaderOpacity != opacity)
			{
				_snowShader?.Dispose();
				SKColor[] snowColors = GradientColors(3);
				snowColors[0] = SnowHighlight.WithAlpha((byte)(255f * opacity));
				snowColors[1] = new SKColor(240, 245, 252, (byte)(255f * opacity));
				snowColors[2] = SnowShadow.WithAlpha((byte)(255f * opacity));
				float[] snowStops = GradientStops(3);
				snowStops[0] = 0f;
				snowStops[1] = 0.5f;
				snowStops[2] = 1f;
				_snowShader = SKShader.CreateLinearGradient(new SKPoint(0f, _midpointY - _snowDepth),
					new SKPoint(0f, _midpointY + 2.5f), snowColors, snowStops, SKShaderTileMode.Clamp);
				_shaderOpacity = opacity;
			}
			SKPaint paint = _snowPaint ??= CreatePaint();
			SKColor shadow = new(5, 16, 24, (byte)(85f * opacity));
			// Only an opaque fill can supply the shadow mask without applying the fade twice.
			if (opacity == 1f && canvas.Context != null && PreferDropShadow(canvas.TotalMatrix))
			{
				paint.ImageFilter = _snowDropShadow ??= SKImageFilter.CreateDropShadow(
					0f, SnowShadowOffset, SnowShadowSigma, SnowShadowSigma, shadow);
			}
			else
			{
				paint.MaskFilter = _snowShadowBlur ??= SKMaskFilter.CreateBlur(SKBlurStyle.Normal, SnowShadowSigma);
				paint.Color = shadow;
				canvas.Save();
				canvas.Translate(0f, SnowShadowOffset);
				canvas.DrawPath(_driftPath!, paint);
				canvas.Restore();
				paint.MaskFilter = null;
			}
			paint.Color = SKColors.White;
			paint.Shader = _snowShader;
			canvas.DrawPath(_driftPath!, paint);
			paint.ImageFilter = null;
			paint.Shader = null;
			paint.Style = SKPaintStyle.Stroke;
			paint.StrokeWidth = 0.7f;
			paint.Color = new SKColor(127, 151, 178, (byte)(140f * opacity));
			canvas.DrawPath(_ridgePath!, paint);
			paint.Style = SKPaintStyle.Fill;
			DrawSparkles(canvas, paint, opacity);
		}

		private static bool PreferDropShadow(SKMatrix matrix)
		{
			// The extra filtered layer costs more above a 2 px sigma. Whole-pixel shifts already reuse Skia's path mask.
			if (matrix.MapRadius(SnowShadowSigma) > 2f) return false;
			SKPoint shift = matrix.MapVector(0f, SnowShadowOffset);
			return shift.X != MathF.Round(shift.X) || shift.Y != MathF.Round(shift.Y);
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
			ReleaseSnapshot();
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
			using var properties = context == null ? null : new SKSurfaceProperties(SKPixelGeometry.Unknown);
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

		private void DrawSparkles(SKCanvas canvas, SKPaint paint, float opacity)
		{
			int sparkleCount = (int)((_right - _left) / 7f);
			for (int index = 0; index < sparkleCount; index++)
			{
				float x = _left + HashToUnitFloat(_seed * 131 + index * 7) * (_right - _left);
				float depth = DepthAt(x);
				if (!(depth < _snowDepth * 0.35f))
				{
					float y = EdgeY(x) - depth + 1f + HashToUnitFloat(_seed * 17 + index * 13) * depth * 0.5f;
					float alpha = 160f + 95f * HashToUnitFloat(index * 3 + _seed);
					float radius = 0.4f + 0.35f * HashToUnitFloat(index * 5 + _seed);
					paint.Color = SKColors.White.WithAlpha((byte)(alpha * opacity));
					canvas.DrawCircle(x, y, radius, paint);
				}
			}
		}

		private void EnsurePaths()
		{
			if (_pathsReady)
			{
				return;
			}
			// The ridge is also the first edge of the drift. Submit both polylines in bulk.
			int samples = (int)MathF.Ceiling(_right - _left) + 1;
			SKPoint[] points = ArrayPool<SKPoint>.Shared.Rent(samples * 2 + 2);
			try
			{
				int count = 0;
				points[count++] = new SKPoint(_left, EdgeY(_left));
				for (float x = _left; x <= _right; x++)
					points[count++] = new SKPoint(x, TopAt(x));
				int ridgeCount = count - 1;
				points[count++] = new SKPoint(_right, EdgeY(_right));
				int start = count;
				for (float x = _right; x >= _left; x--)
				{
					// A flat island edge has at least 0.42 * depth, always above the overhang threshold.
					bool flat = IsFlat(x);
					float overhang = flat || DepthAt(x) > _snowDepth * 0.25f ? 1.2f + GetSnowOverhang(x, _seed) : 0.2f;
					float y = (flat ? _island.Top : EdgeY(x)) + overhang;
					// Only coalesce exactly horizontal runs. Keep every sample along the ridge, corners and icicles.
					if (count >= start + 2 && y == points[count - 1].Y && y == points[count - 2].Y) count--;
					points[count++] = new SKPoint(x, y);
				}
#pragma warning disable CS0618 // Reuse the path wrappers instead of detaching two new ones on each resize.
				(_ridgePath ??= new SKPath()).Rewind();
				(_driftPath ??= new SKPath()).Rewind();
				_ridgePath.AddPoly(points.AsSpan(1, ridgeCount), false);
				_driftPath.AddPoly(points.AsSpan(0, count), true);
#pragma warning restore CS0618
				_pathsReady = true;
			}
			finally
			{
				ArrayPool<SKPoint>.Shared.Return(points);
			}
		}

		private bool IsFlat(float x) => _edgeY is null && x - 0.75f - _island.Left >= _radius
			&& _island.Right - (x + 0.75f) >= _radius;

		private float DepthAt(float x)
		{
			float section = (x - _left) / SnowSectionWidth;
			int index = (int)MathF.Floor(section);
			float offset = 2f * (section - index) - 1f;
			float arc = MathF.Sqrt(MathF.Max(0f, 1f - offset * offset));
			float variation = 0.78f + 0.22f * HashToUnitFloat(index * 41 + _seed);
			float depth = _snowDepth * (0.42f + 0.58f * arc * variation);
			if (IsFlat(x)) return depth;
			float slope = MathF.Abs(EdgeY(x + 0.75f) - EdgeY(x - 0.75f)) / 1.5f;
			float attenuation = Clamp01(1f - slope * 0.85f);
			return depth * attenuation * attenuation;
		}

		private void ReleaseSnapshot()
		{
			_snapshot?.Dispose();
			_snapshot = null;
			_snapshotKey = null;
		}

		public void Dispose()
		{
			_ridgePath?.Dispose();
			_driftPath?.Dispose();
			_ridgePath = null;
			_driftPath = null;
			_pathsReady = false;
			_snowShader?.Dispose();
			_snowShader = null;
			ReleaseSnapshot();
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
}
