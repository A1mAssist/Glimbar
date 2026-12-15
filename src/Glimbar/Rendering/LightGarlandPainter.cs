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

	public static bool IsChristmasTheme(ThemePalette theme)
	{
		return theme.Name == ChristmasThemeName;
	}

	public static SKColor GetBulbColor(int index)
	{
		return BulbColors[(index % BulbColors.Length + BulbColors.Length) % BulbColors.Length];
	}

	public static void DrawBulb(SKCanvas canvas, SKPoint anchor, float bulbWidth, float rotationDegrees, SKColor color, float brightness, float opacity)
	{
		opacity = Clamp01(opacity);
		if (opacity <= 0.01f || bulbWidth <= 0.2f)
		{
			return;
		}
		float lightLevel = MathF.Max(0f, brightness);
		float angleRadians = rotationDegrees * MathF.PI / 180f;
		SKPoint glowCenter = new SKPoint(anchor.X - MathF.Sin(angleRadians) * bulbWidth * 1.05f, anchor.Y + MathF.Cos(angleRadians) * bulbWidth * 1.05f);
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true
		};
		float glowRadius = bulbWidth * (3.1f + 0.9f * MathF.Max(0f, lightLevel - 1f));
		float glowOpacity = Clamp01(lightLevel) * opacity;
		using (SKShader glowShader = SKShader.CreateRadialGradient(glowCenter, glowRadius, new SKColor[3]
		{
			color.WithAlpha((byte)(154f * glowOpacity)),
			color.WithAlpha((byte)(52f * glowOpacity)),
			color.WithAlpha(0)
		}, new float[3] { 0f, 0.38f, 1f }, SKShaderTileMode.Clamp))
		{
			paint.Shader = glowShader;
			canvas.DrawCircle(glowCenter, glowRadius, paint);
		}
		paint.Shader = null;
		canvas.Save();
		canvas.Translate(anchor.X, anchor.Y);
		canvas.RotateDegrees(rotationDegrees);
		SKRect bulbBounds = new SKRect((0f - bulbWidth) * 0.5f, bulbWidth * 0.34f, bulbWidth * 0.5f, bulbWidth * 1.78f);
		SKColor highlight = LerpColor(LerpColor(color, SKColors.Black, 0.55f), LerpColor(color, SKColors.White, 0.5f), Clamp01(lightLevel));
		SKColor shadow = LerpColor(LerpColor(color, SKColors.Black, 0.7f), color, Clamp01(lightLevel));
		using (SKShader bulbShader = SKShader.CreateRadialGradient(new SKPoint((0f - bulbWidth) * 0.1f, bulbWidth * 0.95f), bulbWidth * 0.95f, new SKColor[2]
		{
			highlight.WithAlpha((byte)(255f * opacity)),
			shadow.WithAlpha((byte)(255f * opacity))
		}, new float[2] { 0f, 1f }, SKShaderTileMode.Clamp))
		{
			paint.Shader = bulbShader;
			canvas.DrawOval(bulbBounds, paint);
		}
		paint.Shader = null;
		paint.Color = SocketColor.WithAlpha((byte)(255f * opacity));
		canvas.DrawRoundRect(new SKRect((0f - bulbWidth) * 0.3f, (0f - bulbWidth) * 0.04f, bulbWidth * 0.3f, bulbWidth * 0.5f), bulbWidth * 0.08f, bulbWidth * 0.08f, paint);
		paint.Color = SKColors.White.WithAlpha((byte)(200f * opacity * (0.45f + 0.55f * Clamp01(lightLevel))));
		canvas.DrawOval(new SKRect((0f - bulbWidth) * 0.3f, bulbWidth * 0.62f, (0f - bulbWidth) * 0.1f, bulbWidth * 1.08f), paint);
		canvas.Restore();
	}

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
		using var wire = new SKPathBuilder();
		wire.MoveTo(anchors[0]);
		for (int index = 0; index + 1 < anchors.Count; index++)
		{
			SKPoint start = anchors[index];
			SKPoint end = anchors[index + 1];
			wire.QuadTo((start.X + end.X) / 2f, (start.Y + end.Y) / 2f + 2f * sag, end.X, end.Y);
		}
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = strokeWidth,
			StrokeCap = SKStrokeCap.Round,
			Color = WireColor.WithAlpha((byte)(230f * Clamp01(opacity)))
		};
		using var wirePath = wire.Detach();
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

	public static void DrawHolly(SKCanvas canvas, SKPoint center, float size, float rotationDegrees, bool mirrorHorizontally, float opacity)
	{
		opacity = Clamp01(opacity);
		if (opacity <= 0.01f)
		{
			return;
		}
		canvas.Save();
		canvas.Translate(center.X, center.Y);
		if (mirrorHorizontally)
		{
			canvas.Scale(-1f, 1f);
		}
		canvas.RotateDegrees(rotationDegrees);
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true
		};
		float[] leafAngles = new float[2] { -32f, 212f };
		foreach (float degrees in leafAngles)
		{
			canvas.Save();
			canvas.RotateDegrees(degrees);
			canvas.Scale(size * 0.62f);
			using SKPath path = CreateHollyLeafPath();
			using (SKShader leafShader = SKShader.CreateLinearGradient(new SKPoint(0f, -0.2f), new SKPoint(0f, 0.2f), new SKColor[2]
			{
				LeafHighlight.WithAlpha((byte)(255f * opacity)),
				LeafShadow.WithAlpha((byte)(255f * opacity))
			}, SKShaderTileMode.Clamp))
			{
				paint.Shader = leafShader;
				canvas.DrawPath(path, paint);
			}
			paint.Shader = null;
			paint.Style = SKPaintStyle.Stroke;
			paint.StrokeWidth = 0.035f;
			paint.Color = new SKColor(143, 212, 159, (byte)(144f * opacity));
			canvas.DrawLine(0.06f, 0f, 0.9f, 0f, paint);
			paint.Style = SKPaintStyle.Fill;
			canvas.Restore();
		}
		float berryRadius = size * 0.13f;
		(float, float)[] berryOffsets = new (float, float)[3]
		{
			(-0.1f, 0.05f),
			(0.12f, 0.1f),
			(0.01f, -0.12f)
		};
		foreach (var (offsetX, offsetY) in berryOffsets)
		{
			SKPoint berryCenter = new SKPoint(offsetX * size, offsetY * size);
			using (SKShader berryShader = SKShader.CreateRadialGradient(new SKPoint(berryCenter.X - berryRadius * 0.35f, berryCenter.Y - berryRadius * 0.35f), berryRadius * 1.4f, new SKColor[3]
			{
				new SKColor(byte.MaxValue, 107, 107, (byte)(255f * opacity)),
				BerryColor.WithAlpha((byte)(255f * opacity)),
				new SKColor(122, 10, 20, (byte)(255f * opacity))
			}, new float[3] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp))
			{
				paint.Shader = berryShader;
				canvas.DrawCircle(berryCenter, berryRadius, paint);
			}
			paint.Shader = null;
			paint.Color = SKColors.White.WithAlpha((byte)(176f * opacity));
			canvas.DrawCircle(berryCenter.X - berryRadius * 0.38f, berryCenter.Y - berryRadius * 0.38f, berryRadius * 0.28f, paint);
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

	public static Func<float, float> DrawSnowDrift(SKCanvas canvas, float left, float right, Func<float, float> edgeY, float snowDepth, int seed, float opacity)
	{
		float DepthAt(float x)
		{
			float slope = MathF.Abs(edgeY(x + 0.75f) - edgeY(x - 0.75f)) / 1.5f;
			float attenuation = Clamp01(1f - slope * 0.85f);
			float section = (x - left) / SnowSectionWidth;
			int index = (int)MathF.Floor(section);
			float offset = 2f * (section - index) - 1f;
			float arc = MathF.Sqrt(MathF.Max(0f, 1f - offset * offset));
			float variation = 0.78f + 0.22f * HashToUnitFloat(index * 41 + seed);
			return snowDepth * (0.42f + 0.58f * arc * variation) * attenuation * attenuation;
		}

		float TopAt(float x) => edgeY(x) - DepthAt(x);

		opacity = Clamp01(opacity);
		if (opacity <= 0.01f || right - left < 4f)
		{
			return TopAt;
		}
		using var ridge = new SKPathBuilder();
		using var drift = new SKPathBuilder();
		drift.MoveTo(left, edgeY(left));
		for (float x = left; x <= right; x++)
		{
			float y = TopAt(x);
			drift.LineTo(x, y);
			if (x == left)
			{
				ridge.MoveTo(x, y);
			}
			else
			{
				ridge.LineTo(x, y);
			}
		}
		drift.LineTo(right, edgeY(right));
		for (float x = right; x >= left; x--)
		{
			float overhang = ((DepthAt(x) > snowDepth * 0.25f) ? (1.2f + GetSnowOverhang(x, seed)) : 0.2f);
			drift.LineTo(x, edgeY(x) + overhang);
		}
		drift.Close();
		using var ridgePath = ridge.Detach();
		using var driftPath = drift.Detach();
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true
		};
		using (SKMaskFilter maskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.3f))
		{
			paint.MaskFilter = maskFilter;
			paint.Color = new SKColor(5, 16, 24, (byte)(85f * opacity));
			canvas.Save();
			canvas.Translate(0f, 1.6f);
			canvas.DrawPath(driftPath, paint);
			canvas.Restore();
			paint.MaskFilter = null;
		}
		float midpointY = edgeY((left + right) / 2f);
		using (SKShader shader = SKShader.CreateLinearGradient(new SKPoint(0f, midpointY - snowDepth), new SKPoint(0f, midpointY + 2.5f), new SKColor[3]
		{
			SnowHighlight.WithAlpha((byte)(255f * opacity)),
			new SKColor(240, 245, 252, (byte)(255f * opacity)),
			SnowShadow.WithAlpha((byte)(255f * opacity))
		}, new float[3] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp))
		{
			paint.Color = SKColors.White;
			paint.Shader = shader;
			canvas.DrawPath(driftPath, paint);
		}
		paint.Shader = null;
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = 0.7f;
		paint.Color = new SKColor(127, 151, 178, (byte)(140f * opacity));
		canvas.DrawPath(ridgePath, paint);
		paint.Style = SKPaintStyle.Fill;
		int sparkleCount = (int)((right - left) / 7f);
		for (int index = 0; index < sparkleCount; index++)
		{
			float x = left + HashToUnitFloat(seed * 131 + index * 7) * (right - left);
			float depth = DepthAt(x);
			if (!(depth < snowDepth * 0.35f))
			{
				float y = TopAt(x) + 1f + HashToUnitFloat(seed * 17 + index * 13) * depth * 0.5f;
				paint.Color = SKColors.White.WithAlpha((byte)((160f + 95f * HashToUnitFloat(index * 3 + seed)) * opacity));
				canvas.DrawCircle(x, y, 0.4f + 0.35f * HashToUnitFloat(index * 5 + seed), paint);
			}
		}
		return TopAt;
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

	public static void DrawCornerSnowBanks(SKCanvas canvas, SKRect bounds, float cornerRadius, float bankHeight, float bankWidth, float opacity)
	{
		cornerRadius = MathF.Min(cornerRadius, bounds.Height / 2f);
		if (opacity <= 0.01f || bounds.Width < 2f * bankWidth + 20f || bankHeight < 3f)
		{
			return;
		}
		using var bank = new SKPathBuilder();
		using var edge = new SKPathBuilder();
		bool[] sides = new bool[2] { true, false };
		foreach (bool isLeft in sides)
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
				if (y < GetBottomEdgeY(bounds, cornerRadius, startX + direction * offset) - 0.3f)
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
		using var bankPath = bank.Detach();
		using var edgePath = edge.Detach();
		using SKShader shader = SKShader.CreateLinearGradient(new SKPoint(0f, bounds.Bottom - bankHeight), new SKPoint(0f, bounds.Bottom), new SKColor[2]
		{
			new SKColor(250, 252, byte.MaxValue, (byte)(240f * opacity)),
			new SKColor(210, 222, 236, (byte)(224f * opacity))
		}, SKShaderTileMode.Clamp);
		using SKPaint bankPaint = new SKPaint
		{
			IsAntialias = true,
			Color = SKColors.White,
			Shader = shader
		};
		canvas.DrawPath(bankPath, bankPaint);
		bankPaint.Shader = null;
		using SKPaint edgePaint = new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = 0.7f,
			Color = new SKColor(138, 160, 186, (byte)(128f * opacity))
		};
		canvas.DrawPath(edgePath, edgePaint);
		for (int index = 0; index < 14; index++)
		{
			bool isLeft = index % 2 == 0;
			float offset = 14f + HashToUnitFloat(index * 19 + 3) * (bankWidth * 0.6f);
			float falloff = MathF.Pow(1f - MathF.Pow(offset / bankWidth, 1.4f), 1.6f);
			float x = (isLeft ? (bounds.Left + offset) : (bounds.Right - offset));
			float y = bounds.Bottom - bankHeight * falloff * (0.25f + 0.6f * HashToUnitFloat(index * 23 + 5));
			if (!(y > GetBottomEdgeY(bounds, cornerRadius, x) - 1f))
			{
				bankPaint.Color = SKColors.White.WithAlpha((byte)((176f + 79f * HashToUnitFloat(index * 29)) * opacity));
				canvas.DrawCircle(x, y, 0.45f + 0.35f * HashToUnitFloat(index * 31 + 1), bankPaint);
			}
		}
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
