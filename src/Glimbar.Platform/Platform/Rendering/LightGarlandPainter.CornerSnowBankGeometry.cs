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
}
