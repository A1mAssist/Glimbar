using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class LetteringImageRenderer
{
	public sealed class ValueNoiseLayer(int seed)
	{
		private int _seed = seed;

		private float HashGridPoint(int x, int y)
		{
			int hash = x * 374761393 + y * 668265263 + _seed * 1442695041;
			int mixed = (hash ^ (hash >> 13)) * 1274126177;
			return (float)((mixed ^ (mixed >> 16)) & 0xFFFF) / 65535f;
		}

		public float Sample(float x, float y)
		{
			int gridX = (int)MathF.Floor(x);
			int gridY = (int)MathF.Floor(y);
			float tx = x - (float)gridX;
			float ty = y - (float)gridY;
			tx = tx * tx * (3f - 2f * tx);
			ty = ty * ty * (3f - 2f * ty);
			float top = HashGridPoint(gridX, gridY) + (HashGridPoint(gridX + 1, gridY) - HashGridPoint(gridX, gridY)) * tx;
			float bottom = HashGridPoint(gridX, gridY + 1) + (HashGridPoint(gridX + 1, gridY + 1) - HashGridPoint(gridX, gridY + 1)) * tx;
			return top + (bottom - top) * ty;
		}
	}

	[StructLayout(LayoutKind.Auto)]
	internal struct CanvasCursor
	{
		public SKPoint Center;

		public SKCanvas Canvas;
	}

	public static SKImage? RenderText(string text, float size, Func<string, float, (SKPath? Path, float Advance)>? other = null, Func<string, char, float, SKPath?>? accent = null, bool includeGlints = true)
	{
		if (string.IsNullOrWhiteSpace(text) || size < 8f)
		{
			return null;
		}
		var (parts, glints) = StylizedLettering.BuildLettering(text, size, other, accent);
		try
		{
			return RenderPaths(parts, includeGlints ? glints : new List<SKPoint>(), size, size * 0.095f);
		}
		finally
		{
			foreach (SKPath part in parts)
			{
				part.Dispose();
			}
		}
	}

	public static SKImage? RenderPaths(IReadOnlyList<SKPath> paths, IReadOnlyList<SKPoint> glints, float size, float bevelWidth)
	{
		if (paths.Count == 0)
		{
			return null;
		}
		SKRect bounds = SKRect.Empty;
		foreach (SKPath path in paths)
		{
			bounds = (bounds.IsEmpty ? path.TightBounds : SKRect.Union(bounds, path.TightBounds));
		}
		int padding = (int)Math.Ceiling(Math.Max(size * 0.5f, 12f));
		int width = (int)Math.Ceiling(bounds.Width) + padding * 2;
		int height = (int)Math.Ceiling(bounds.Height) + padding * 2;
		if ((long)width * (long)height > 24000000)
		{
			return null;
		}
		SKMatrix translation = SKMatrix.CreateTranslation((float)padding - bounds.Left, (float)padding - bounds.Top);
		var translatedPaths = paths.Select(path =>
		{
			var translatedPath = new SKPath(path);
			translatedPath.Transform(in translation);
			return translatedPath;
		}).ToList();
		float[] alpha = RasterizeAlphaMask(translatedPaths, width, height);
		float[] heightMap = BuildBevelHeightMap(alpha, width, height, Math.Max(2f, bevelWidth));
		int blurRadius = Math.Max(1, (int)MathF.Round(size * 0.011f));
		heightMap = BoxBlur(heightMap, width, height, blurRadius);
		byte[] pixels = ShadePixels(alpha, heightMap, width, height, size);
		SKImageInfo info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
		using SKSurface surface = SKSurface.Create(info);
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		using (SKPaint shadowPaint = new SKPaint
		{
			IsAntialias = true,
			Color = new SKColor(0, 0, 0, 160),
			ImageFilter = SKImageFilter.CreateBlur(size * 0.035f, size * 0.035f)
		})
		{
			foreach (SKPath path in translatedPaths)
			{
				canvas.DrawPath(path, shadowPaint);
			}
		}
		using (SKImage image = SKImage.FromPixelCopy(info, pixels))
		{
			canvas.DrawImage(image, 0f, 0f, SKSamplingOptions.Default);
		}
		foreach (SKPoint glint in glints)
		{
			DrawGlint(canvas, translation.MapPoint(glint), size * 0.42f);
		}
		foreach (SKPath path in translatedPaths)
		{
			path.Dispose();
		}
		return surface.Snapshot();
	}

	private static float SmoothStep(float start, float end, float value)
	{
		value = Math.Clamp((value - start) / (end - start), 0f, 1f);
		return value * value * (3f - 2f * value);
	}

	private static float EvaluateLightCone(float x, float y, float z, float lightX, float lightY, float lightZ, float angleDegrees, float featherDegrees)
	{
		float lightLength = MathF.Sqrt(lightX * lightX + lightY * lightY + lightZ * lightZ);
		float alignment = (x * lightX + y * lightY + z * lightZ) / lightLength;
		return SmoothStep(MathF.Cos((angleDegrees + featherDegrees) * (MathF.PI / 180f)), MathF.Cos(angleDegrees * (MathF.PI / 180f)), alignment);
	}

	private static float EvaluateReflection(float x, float y, float z, float lightX, float lightY, float intensity)
	{
		float planarLength = MathF.Sqrt(x * x + y * y) + 1E-05f;
		float alignment = (x * lightX + y * lightY) / planarLength;
		float facing = 0.5f + 0.5f * alignment;
		float baseLight = (0.05f + 0.55f * facing * facing * SmoothStep(-0.1f, 0.7f, z) + 0.07f * SmoothStep(0f, 1f, z)) * intensity
			+ 0.9f * SmoothStep(1.25f, 1.7f, intensity) * SmoothStep(0.35f, 0.8f, facing) * SmoothStep(-0.2f, 0.5f, z)
			+ 0.8f * SmoothStep(0.972f, 0.999f, z) * Math.Min(1f, 0.35f + intensity * 0.6f);
		float horizonBand = SmoothStep(-0.62f, -0.42f, z) * SmoothStep(-0.05f, -0.28f, z);
		float brightness = baseLight + horizonBand * (0.22f + 1f * facing);
		float shadowBand = SmoothStep(-0.6f, -0.7f, z) * SmoothStep(-0.97f, -0.88f, z);
		return brightness * (1f - shadowBand * (0.8f + 0.18f * (1f - facing)))
			+ 0.75f * EvaluateLightCone(x, y, z, -0.62f, -0.55f, 0.55f, 20f, 14f)
			+ 0.4f * EvaluateLightCone(x, y, z, 0.8f, 0.25f, 0.5f, 12f, 10f)
			+ 0.85f * SmoothStep(-0.9f, -0.985f, z);
	}

	private static byte[] ShadePixels(float[] alphaMask, float[] heightMap, int width, int height, float size)
	{
		byte[] pixels = new byte[width * height * 4];
		ValueNoiseLayer noise = new ValueNoiseLayer(23);
		float surfaceFrequency = 1f / Math.Max(10f, size * 0.5f);
		float lightFrequency = 1f / Math.Max(20f, size * 0.75f);
		Parallel.For(1, height - 1, (int y) =>
		{
			for (int x = 1; x < width - 1; x++)
			{
				int pixelIndex = y * width + x;
				float alpha = alphaMask[pixelIndex];
				if (!(alpha <= 0f))
				{
					float gradientX = (heightMap[pixelIndex + 1] - heightMap[pixelIndex - 1]) * 0.5f * 1.25f;
					float gradientY = (heightMap[pixelIndex + width] - heightMap[pixelIndex - width]) * 0.5f * 1.25f;
					float normalX = 0f - gradientX + (noise.Sample((float)x * surfaceFrequency, (float)y * surfaceFrequency) - 0.5f) * 0.16f;
					float normalY = 0f - gradientY + (noise.Sample((float)x * surfaceFrequency + 17f, (float)y * surfaceFrequency + 5f) - 0.5f) * 0.16f;
					var normal = NormalizeVector(normalX, normalY, 1f);
					float reflectedX = 2f * normal.Z * normal.X;
					float reflectedY = 2f * normal.Z * normal.Y;
					float reflectedZ = 2f * normal.Z * normal.Z - 1f;
					float angleOffset = (noise.Sample((float)x * lightFrequency + 71f, (float)y * lightFrequency * 0.4f + 13f) - 0.5f) * 2.6f;
					float lightX = MathF.Cos(-2.25f + angleOffset);
					float lightY = MathF.Sin(-2.25f + angleOffset);
					float lightNoise = noise.Sample((float)x * lightFrequency * 1.9f + 5f, (float)y * lightFrequency * 0.55f + 40f);
					float intensity = 0.28f + 1.6f * lightNoise * lightNoise * (3f - 2f * lightNoise);
					float brightness = EvaluateReflection(reflectedX, reflectedY, reflectedZ, lightX, lightY, intensity);
					brightness = brightness / (1f + 0.18f * brightness) * 1.18f;
					float red = brightness * 0.93f;
					float green = brightness * 0.975f;
					float blue = Math.Min(1f, brightness * 1.05f + 0.016f);
					int offset = pixelIndex * 4;
					pixels[offset] = (byte)(Math.Clamp(red, 0f, 1f) * alpha * 255f + 0.5f);
					pixels[offset + 1] = (byte)(Math.Clamp(green, 0f, 1f) * alpha * 255f + 0.5f);
					pixels[offset + 2] = (byte)(Math.Clamp(blue, 0f, 1f) * alpha * 255f + 0.5f);
					pixels[offset + 3] = (byte)(alpha * 255f + 0.5f);
				}
			}
		});
		return pixels;
	}

	public static void DrawGlint(SKCanvas canvas, SKPoint center, float radius)
	{
		var cursor = new CanvasCursor { Center = center, Canvas = canvas };
		using var glowPaint = new SKPaint
		{
			IsAntialias = true,
			BlendMode = SKBlendMode.Plus,
			Shader = SKShader.CreateRadialGradient(center, radius * 0.35f, new SKColor[3]
			{
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 192),
				new SKColor(200, 216, byte.MaxValue, 48),
				SKColors.Transparent
			}, new float[3] { 0f, 0.25f, 1f }, SKShaderTileMode.Clamp)
		};
		canvas.DrawCircle(center, radius * 0.35f, glowPaint);
		DrawGlintRay(0f, radius, radius * 0.035f, ref cursor);
		DrawGlintRay(MathF.PI / 2f, radius * 1.1f, radius * 0.035f, ref cursor);
		DrawGlintRay(MathF.PI / 4f, radius * 0.42f, radius * 0.02f, ref cursor);
		DrawGlintRay(-MathF.PI / 4f, radius * 0.42f, radius * 0.02f, ref cursor);
		using SKPaint corePaint = new SKPaint
		{
			IsAntialias = true,
			Color = SKColors.White,
			MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, radius * 0.02f)
		};
		canvas.DrawCircle(center, radius * 0.04f, corePaint);
	}

	private static float[] RasterizeAlphaMask(IReadOnlyList<SKPath> paths, int width, int height)
	{
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Alpha8, SKAlphaType.Premul));
		using (SKCanvas canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			using SKPaint paint = new SKPaint
			{
				IsAntialias = true,
				Color = SKColors.White
			};
			foreach (SKPath path in paths)
			{
				canvas.DrawPath(path, paint);
			}
		}
		Span<byte> pixelSpan = bitmap.GetPixelSpan();
		int rowBytes = bitmap.RowBytes;
		float[] alpha = new float[width * height];
		for (int y = 0; y < height; y++)
		{
			for (int x = 0; x < width; x++)
			{
				alpha[y * width + x] = (float)(int)pixelSpan[y * rowBytes + x] / 255f;
			}
		}
		return alpha;
	}

	private static float[] BuildBevelHeightMap(float[] alphaMask, int width, int height, float bevelWidth)
	{
		float maxDistanceSquared = (float)(width + height) * (float)(width + height);
		float[] distances = new float[width * height];
		for (int index = 0; index < distances.Length; index++)
		{
			distances[index] = ((alphaMask[index] >= 0.5f) ? maxDistanceSquared : 0f);
		}
		float[] line = new float[Math.Max(width, height)];
		float[] transformed = new float[Math.Max(width, height)];
		int[] sites = new int[Math.Max(width, height)];
		float[] breakpoints = new float[Math.Max(width, height) + 1];
		for (int x = 0; x < width; x++)
		{
			for (int y = 0; y < height; y++)
			{
				line[y] = distances[y * width + x];
			}
			SquaredDistanceTransform1D(line, transformed, height, sites, breakpoints);
			for (int y = 0; y < height; y++)
			{
				distances[y * width + x] = transformed[y];
			}
		}
		for (int y = 0; y < height; y++)
		{
			Array.Copy(distances, y * width, line, 0, width);
			SquaredDistanceTransform1D(line, transformed, width, sites, breakpoints);
			Array.Copy(transformed, 0, distances, y * width, width);
		}
		float[] heightMap = new float[width * height];
		for (int index = 0; index < heightMap.Length; index++)
		{
			if (!(alphaMask[index] <= 0f))
			{
				float edgeFraction = Math.Clamp((MathF.Sqrt(distances[index]) - 0.5f + alphaMask[index]) / bevelWidth, 0f, 1f);
				heightMap[index] = bevelWidth * MathF.Sqrt(1f - (1f - edgeFraction) * (1f - edgeFraction));
			}
		}
		return BoxBlur(heightMap, width, height, 1);
	}

	private static void SquaredDistanceTransform1D(float[] source, float[] distances, int length, int[] sites, float[] breakpoints)
	{
		int segment = 0;
		sites[0] = 0;
		breakpoints[0] = float.NegativeInfinity;
		breakpoints[1] = float.PositiveInfinity;
		for (int index = 1; index < length; index++)
		{
			float intersection = FindParabolaIntersection(source, index, sites[segment]);
			while (intersection <= breakpoints[segment])
			{
				segment--;
				intersection = FindParabolaIntersection(source, index, sites[segment]);
			}
			segment++;
			sites[segment] = index;
			breakpoints[segment] = intersection;
			breakpoints[segment + 1] = float.PositiveInfinity;
		}
		segment = 0;
		for (int index = 0; index < length; index++)
		{
			while (breakpoints[segment + 1] < index)
			{
				segment++;
			}
			int delta = index - sites[segment];
			distances[index] = (float)(delta * delta) + source[sites[segment]];
		}
	}

	private static float FindParabolaIntersection(float[] source, int right, int left)
	{
		return (source[right] + (float)right * (float)right - (source[left] + (float)left * (float)left)) / (2f * (float)right - 2f * (float)left);
	}

	private static float[] BoxBlur(float[] source, int width, int height, int radius)
	{
		float[] blurred = (float[])source.Clone();
		float[] horizontal = new float[blurred.Length];
		for (int pass = 0; pass < 2; pass++)
		{
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					float sum = 0f;
					int samples = 0;
					for (int dx = -radius; dx <= radius; dx++)
					{
						int sampleX = x + dx;
						if (sampleX >= 0 && sampleX < width)
						{
							sum += blurred[y * width + sampleX];
							samples++;
						}
					}
					horizontal[y * width + x] = sum / (float)samples;
				}
			}
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					float sum = 0f;
					int samples = 0;
					for (int dy = -radius; dy <= radius; dy++)
					{
						int sampleY = y + dy;
						if (sampleY >= 0 && sampleY < height)
						{
							sum += horizontal[sampleY * width + x];
							samples++;
						}
					}
					blurred[y * width + x] = sum / (float)samples;
				}
			}
		}
		return blurred;
	}

	private static (float X, float Y, float Z) NormalizeVector(float x, float y, float z)
	{
		float length = MathF.Sqrt(x * x + y * y + z * z);
		return (X: x / length, Y: y / length, Z: z / length);
	}

	internal static void DrawGlintRay(float angleRadians, float length, float halfWidth, ref CanvasCursor cursor)
	{
		using var builder = new SKPathBuilder();
		float cos = MathF.Cos(angleRadians);
		float sin = MathF.Sin(angleRadians);
		builder.MoveTo(cursor.Center.X - cos * length, cursor.Center.Y - sin * length);
		builder.LineTo(cursor.Center.X - sin * halfWidth, cursor.Center.Y + cos * halfWidth);
		builder.LineTo(cursor.Center.X + cos * length, cursor.Center.Y + sin * length);
		builder.LineTo(cursor.Center.X + sin * halfWidth, cursor.Center.Y - cos * halfWidth);
		builder.Close();
		using var glint = builder.Detach();
		using SKPaint paint = new SKPaint
		{
			IsAntialias = true,
			BlendMode = SKBlendMode.Plus,
			Shader = SKShader.CreateRadialGradient(cursor.Center, length, new SKColor[3]
			{
				SKColors.White,
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 96),
				SKColors.Transparent
			}, new float[3] { 0f, 0.35f, 1f }, SKShaderTileMode.Clamp)
		};
		cursor.Canvas.DrawPath(glint, paint);
	}
}
