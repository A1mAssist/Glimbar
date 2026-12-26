using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public static partial class LightGarlandPainter
{
	[ThreadStatic]
	private static SKPaint? _cornerSnowPaint;

	private static readonly bool[] CornerSides = [true, false];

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

		private SKRect _bounds;
		private float _cornerRadius;
		private float _bankHeight;
		private float _bankWidth;
		private readonly SKPath _bankPath = new();
		private readonly SKPath _edgePath = new();
		private bool _valid;
		private SKShader? _bankShader;
		private float _shaderOpacity = float.NaN;
		private readonly Sparkle[] _sparkles = new Sparkle[14];
		private int _sparkleCount;

		internal CornerSnowBankGeometry() { }

		internal bool Update(SKRect bounds, float cornerRadius, float bankHeight, float bankWidth)
		{
			cornerRadius = MathF.Min(cornerRadius, bounds.Height / 2f);
			if (_bounds == bounds && _cornerRadius == cornerRadius && _bankHeight == bankHeight && _bankWidth == bankWidth)
				return false;

			if (_bounds.Bottom != bounds.Bottom || _bankHeight != bankHeight) _shaderOpacity = float.NaN;
			_bounds = bounds;
			_cornerRadius = cornerRadius;
			_bankHeight = bankHeight;
			_bankWidth = bankWidth;
			_valid = bounds.Width >= 2f * bankWidth + 20f && bankHeight >= 3f;
			if (!_valid) return true;
#pragma warning disable CS0618 // Keep both native paths while the banks move with the island.
			_bankPath.Rewind();
			_edgePath.Rewind();
			int capacity = (int)(bankWidth / 1.5f) + 3;
			Span<SKPoint> points = capacity <= 96 ? stackalloc SKPoint[96] : new SKPoint[capacity];
			foreach (bool isLeft in CornerSides)
			{
				float startX = isLeft ? bounds.Left : bounds.Right;
				float direction = isLeft ? 1f : -1f;
				int count = 0;
				points[count++] = new SKPoint(startX, bounds.Bottom + 1f);
				for (float offset = 0f; offset <= bankWidth; offset += 1.5f)
				{
					float falloff = MathF.Pow(1f - MathF.Pow(offset / bankWidth, 1.4f), 1.6f);
					float ripple = 1f + 0.06f * MathF.Sin(offset * 0.42f + (isLeft ? 0f : 2.1f));
					points[count++] = new SKPoint(startX + direction * offset, bounds.Bottom - bankHeight * falloff * ripple);
				}
				points[count++] = new SKPoint(startX + direction * bankWidth, bounds.Bottom + 1f);
				_bankPath.AddPoly(points[..count], true);

				int edgeCount = 0;
				foreach (SKPoint point in points[1..(count - 1)])
					if (point.Y < GetBottomEdgeY(bounds, _cornerRadius, point.X) - 0.3f)
						points[edgeCount++] = point;
				if (edgeCount > 0) _edgePath.AddPoly(points[..edgeCount], false);
			}
#pragma warning restore CS0618
			_sparkleCount = CreateSparkles();
			return true;
		}

		private int CreateSparkles()
		{
			int count = 0;
			for (int index = 0; index < _sparkles.Length; index++)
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
					_sparkles[count++] = new Sparkle(x, y, radius, alpha);
				}
			}
			return count;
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
				SKColor[] colors = GradientColors(2);
				colors[0] = new SKColor(250, 252, byte.MaxValue, (byte)(240f * opacity));
				colors[1] = new SKColor(210, 222, 236, (byte)(224f * opacity));
				_bankShader = SKShader.CreateLinearGradient(new SKPoint(0f, _bounds.Bottom - _bankHeight),
					new SKPoint(0f, _bounds.Bottom), colors, SKShaderTileMode.Clamp);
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
			for (int index = 0; index < _sparkleCount; index++)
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

	public static CornerSnowBankGeometry CreateCornerSnowBanksGeometry(SKRect bounds, float cornerRadius, float bankHeight, float bankWidth)
	{
		var geometry = new CornerSnowBankGeometry();
		geometry.Update(bounds, cornerRadius, bankHeight, bankWidth);
		return geometry;
	}

	public static void DrawCornerSnowBanks(SKCanvas canvas, SKRect bounds, float cornerRadius, float bankHeight, float bankWidth, float opacity)
	{
		using var geometry = CreateCornerSnowBanksGeometry(bounds, cornerRadius, bankHeight, bankWidth);
		geometry.Draw(canvas, opacity);
	}
}
