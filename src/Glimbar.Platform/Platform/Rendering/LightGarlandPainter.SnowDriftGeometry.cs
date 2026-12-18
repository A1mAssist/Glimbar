using System;
using Glimbar.Platform.Graphics;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	private const float SnowSectionWidth = 19f;

	[ThreadStatic]
	private static SKPaint? _snowPaint;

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
