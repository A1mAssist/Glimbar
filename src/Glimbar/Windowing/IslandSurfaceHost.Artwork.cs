using System;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed partial class IslandSurfaceHost
{
	private static void DrawPreviewBackdrop(SKCanvas canvas, int width, int height, float scale)
	{
		canvas.Clear(new SKColor(15, 18, 34));
		using var paint = new SKPaint { IsAntialias = true };
		using (var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height),
			[new SKColor(27, 36, 64), new SKColor(15, 18, 34)], SKShaderTileMode.Clamp))
		{
			paint.Shader = gradient;
			canvas.DrawRect(0, 0, width, height, paint);
		}
		using (var blueGlow = SKShader.CreateRadialGradient(new SKPoint(width * 0.2f, height * 1.1f), width * 0.6f,
			[new SKColor(43, 74, 143), new SKColor(43, 74, 143, 0)], SKShaderTileMode.Clamp))
		{
			paint.Shader = blueGlow;
			canvas.DrawRect(0, 0, width, height, paint);
		}
		using (var violetGlow = SKShader.CreateRadialGradient(new SKPoint(width * 0.9f, 0), width * 0.5f,
			[new SKColor(107, 43, 110), new SKColor(107, 43, 110, 0)], SKShaderTileMode.Clamp))
		{
			paint.Shader = violetGlow;
			canvas.DrawRect(0, 0, width, height, paint);
		}

		paint.Shader = null;
		float iconSize = 40f * scale;
		float top = 44f * scale;
		for (int icon = 0; icon < 2; icon++)
		{
			float left = (14f + icon * 70f) * scale;
			paint.Color = icon == 0 ? new SKColor(239, 237, 232, 48) : new SKColor(255, 200, 74, 176);
			var bounds = SKRect.Create(left + 8f * scale, top, iconSize, iconSize * (icon == 0 ? 1f : 0.8f));
			canvas.DrawRoundRect(bounds, 6f * scale, 6f * scale, paint);
			paint.Color = new SKColor(239, 237, 232, 96);
			var label = SKRect.Create(left, top + iconSize + 6f * scale, iconSize + 16f * scale, 5f * scale);
			canvas.DrawRoundRect(label, 2.5f * scale, 2.5f * scale, paint);
		}
	}

	private static SKImage? CreatePreviewCover(int index)
	{
		using var surface = SKSurface.Create(new SKImageInfo(240, 240, SKColorType.Rgba8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		using var paint = new SKPaint { IsAntialias = true };
		switch (index)
		{
			case 0:
				DrawSunset(surface.Canvas, paint);
				break;
			case 1:
				DrawWaves(surface.Canvas, paint);
				break;
			default:
				DrawFlowers(surface.Canvas, paint);
				break;
		}
		return surface.Snapshot();
	}

	private static void DrawSunset(SKCanvas canvas, SKPaint paint)
	{
		using var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 240),
			[new SKColor(255, 106, 61), new SKColor(212, 36, 110), new SKColor(58, 15, 92)],
			[0f, 0.55f, 1f], SKShaderTileMode.Clamp);
		paint.Shader = gradient;
		canvas.DrawRect(0, 0, 240, 240, paint);
		paint.Shader = null;
		paint.Color = new SKColor(255, 209, 102);
		using var builder = new SKPathBuilder();
		builder.AddArc(new SKRect(66, 74, 174, 182), 180, 180);
		builder.Close();
		using var sun = builder.Detach();
		canvas.DrawPath(sun, paint);
		paint.Color = new SKColor(58, 15, 92);
		for (int stripe = 0; stripe < 6; stripe++)
		{
			canvas.DrawRect(40, 132 + stripe * 13, 160, 5 + stripe, paint);
		}
		paint.Color = new SKColor(27, 7, 48);
		canvas.DrawRect(0, 196, 240, 44, paint);
	}

	private static void DrawWaves(SKCanvas canvas, SKPaint paint)
	{
		using var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(240, 240),
			[new SKColor(11, 61, 145), new SKColor(0, 180, 216)], SKShaderTileMode.Clamp);
		paint.Shader = gradient;
		canvas.DrawRect(0, 0, 240, 240, paint);
		paint.Shader = null;
		paint.Style = SKPaintStyle.Stroke;
		paint.StrokeWidth = 6f;
		using var builder = new SKPathBuilder();
		for (int row = 0; row < 7; row++)
		{
			float baseline = 60 + row * 26;
			builder.MoveTo(0, baseline + MathF.Sin(row) * 9f);
			for (int x = 8; x <= 240; x += 8)
			{
				builder.LineTo(x, baseline + MathF.Sin(x / 22f + row) * 9f);
			}
			using var wave = builder.Detach();
			paint.Color = new SKColor(202, 240, 248, (byte)(255f * (0.25f + row * 0.1f)));
			canvas.DrawPath(wave, paint);
		}
		paint.Style = SKPaintStyle.Fill;
		paint.Color = new SKColor(255, 255, 255, 208);
		canvas.DrawCircle(178, 52, 18, paint);
	}

	private static void DrawFlowers(SKCanvas canvas, SKPaint paint)
	{
		var background = new SKColor(18, 53, 36);
		canvas.Clear(background);
		(float X, float Y, SKColor Color)[] flowers =
		[
			(70, 80, new SKColor(181, 228, 140)),
			(160, 70, new SKColor(255, 230, 109)),
			(120, 160, new SKColor(82, 183, 136)),
			(190, 175, new SKColor(217, 237, 146)),
			(50, 185, new SKColor(118, 200, 147))
		];
		foreach (var (x, y, color) in flowers)
		{
			paint.Color = color;
			for (int petal = 0; petal < 6; petal++)
			{
				canvas.Save();
				canvas.Translate(x + MathF.Cos(petal) * 18f, y + MathF.Sin(petal) * 18f);
				canvas.RotateRadians(petal);
				canvas.DrawOval(0, 0, 20, 10, paint);
				canvas.Restore();
			}
			paint.Color = background;
			canvas.DrawCircle(x, y, 9, paint);
		}
	}
}
