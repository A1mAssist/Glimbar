using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public static class ChromaShader
{
	private static readonly object _effectLock = new object();

	private static SKRuntimeEffect? _chromaEffect;

	private static bool _chromaEffectFailed;

	[ThreadStatic]
	private static float[]? _rectUniforms;

	// Effect is immutable. Uniform writes are per render thread, including the WPF raster workers.
	[ThreadStatic]
	private static SKRuntimeShaderBuilder? _shaderBuilder;

	private const int _uniformVectorSize = 4;

	private const float _edgeBleed = 6f;

	public static float GetRimWidth(SKRect bounds, float scale)
	{
		return MathF.Min(MathF.Min(bounds.Height, bounds.Width) * 0.42f, 11f * scale);
	}

	public static SKShader? CreateShader(ChromaFinish finish, SKRect bounds, float radius, float scale, float flarePixels = 0f, float edge = 0f, IslandSide side = IslandSide.Top, float? rimWidth = null, ChromaPart part = ChromaPart.Whole)
	{
		var builder = _shaderBuilder;
		if (builder is null)
		{
			var effect = GetOrCreateEffect();
			if (effect is null) return null;
			_shaderBuilder = builder = new SKRuntimeShaderBuilder(effect);
		}
		float[] rectUniforms = _rectUniforms ??= new float[4];
		rectUniforms[0] = bounds.Left;
		rectUniforms[1] = bounds.Top;
		rectUniforms[2] = bounds.Right;
		rectUniforms[3] = bounds.Bottom;
		builder.Uniforms["rect"] = rectUniforms;
		builder.Uniforms["radius"] = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		builder.Uniforms["rim"] = MathF.Max(1f, rimWidth ?? GetRimWidth(bounds, scale));
		builder.Uniforms["scale"] = scale;
		builder.Uniforms["time"] = IslandClock.GetAnimationSeconds();
		builder.Uniforms["light"] = finish.Light;
		builder.Uniforms["hold"] = finish.Hold;
		builder.Uniforms["part"] = (float)part;
		builder.Uniforms["flare"] = flarePixels;
		builder.Uniforms["edge"] = edge;
		builder.Uniforms["side"] = (float)side;
		return builder.Build();
	}

	public static bool TryDrawRoundedRect(SKCanvas canvas, ChromaFinish finish, SKRect bounds, float radius, float scale)
	{
		using SKShader? shader = CreateShader(finish, bounds, radius, scale);
		if (shader == null)
		{
			return false;
		}
		using SKPaint paint = new SKPaint
		{
			Shader = shader,
			IsAntialias = true
		};
		float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		canvas.DrawRoundRect(bounds, clampedRadius, clampedRadius, paint);
		return true;
	}

	public static bool TryRenderFlowPixels(ChromaFinish finish, SKRect bounds, float radius, float scale, int downsampleFactor, byte[] pixels, int width, int height)
	{
		GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul), pinnedPixels.AddrOfPinnedObject(), width * 4);
			if (surface != null)
			{
				SKShader? flowShader = CreateShader(finish, bounds, radius, scale, 0f, 0f, IslandSide.Top, null, ChromaPart.Flow);
				if (flowShader != null)
				{
					using SKPaint paint = new SKPaint
					{
						Shader = flowShader,
						BlendMode = SKBlendMode.Src
					};
					surface.Canvas.Scale(1f / (float)downsampleFactor);
					surface.Canvas.DrawRect(0f, 0f, width * downsampleFactor, height * downsampleFactor, paint);
					surface.Canvas.Flush();
					flowShader.Dispose();
					return true;
				}
			}
			return false;
		}
		finally
		{
			pinnedPixels.Free();
		}
	}

	public static byte[]? RenderRimPixels(ChromaFinish finish, SKRect bounds, int width, int height, float radius, float scale)
	{
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || bounds.IsEmpty || GetOrCreateEffect() == null)
		{
			return null;
		}
		byte[] pixels = new byte[width * 4 * height];
		float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		float rimWidth = GetRimWidth(bounds, scale);
		using var innerClip = new SKRoundRect(SKRect.Inflate(bounds, -rimWidth, -rimWidth), MathF.Max(0f, clampedRadius - rimWidth));
		return RenderToPixelBuffer(pixels, width, height, canvas =>
		{
			using var rimShader = CreateShader(finish, bounds, radius, scale, 0f, 0f, IslandSide.Top, null, ChromaPart.Edge);
			if (rimShader is null) return false;
			using var paint = new SKPaint { Shader = rimShader, IsAntialias = true };
			canvas.ClipRoundRect(innerClip, SKClipOperation.Difference);
			canvas.DrawRoundRect(bounds, clampedRadius, clampedRadius, paint);
			return true;
		}) ? pixels : null;
	}

	public static byte[]? RenderSurfacePixels(ChromaFinish finish, SKRect bounds, int width, int height, float radius, float scale)
	{
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || bounds.IsEmpty || GetOrCreateEffect() == null)
		{
			return null;
		}
		byte[] pixels = new byte[width * 4 * height];
		float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		float interiorInset = GetRimWidth(bounds, scale) + 6f;
		SKRect interiorBounds = new SKRect(bounds.Left + interiorInset, bounds.Top + interiorInset, bounds.Right - interiorInset, bounds.Bottom - interiorInset);
		if (interiorBounds.Width < 16f || interiorBounds.Height < 16f)
		{
			return RenderToPixelBuffer(pixels, width, height, canvas => TryDrawRoundedRect(canvas, finish, bounds, radius, scale))
				? pixels : null;
		}
		// Keep the rim sharp and sample the interior at quarter resolution.
		const int downsample = 4;
		int sampleWidth = (width + downsample - 1) / downsample;
		int sampleHeight = (height + downsample - 1) / downsample;
		byte[] samplePixels = new byte[sampleWidth * 4 * sampleHeight];
		if (!RenderToPixelBuffer(samplePixels, sampleWidth, sampleHeight, canvas =>
		{
			canvas.Scale(1f / downsample);
			return TryDrawRoundedRect(canvas, finish, bounds, radius, scale);
		}))
		{
			return null;
		}
		GCHandle pinnedSamples = GCHandle.Alloc(samplePixels, GCHandleType.Pinned);
		try
		{
			var info = new SKImageInfo(sampleWidth, sampleHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var sampleImage = SKImage.FromPixels(info, pinnedSamples.AddrOfPinnedObject(), sampleWidth * 4);
			if (sampleImage is null) return null;
			var destination = new SKRect(0f, 0f, sampleWidth * downsample, sampleHeight * downsample);
			var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
			using var interiorClip = new SKRoundRect(interiorBounds, MathF.Max(0f, clampedRadius - interiorInset));
			SKRect cutoutBounds = SKRect.Inflate(interiorBounds, -1.5f, -1.5f);
			using var rimCutout = new SKRoundRect(cutoutBounds, MathF.Max(0f, clampedRadius - interiorInset - 1.5f));
			return RenderToPixelBuffer(pixels, width, height, canvas =>
			{
				canvas.Save();
				canvas.ClipRoundRect(rimCutout, SKClipOperation.Difference);
				bool rimDrawn = TryDrawRoundedRect(canvas, finish, bounds, radius, scale);
				canvas.Restore();
				canvas.Save();
				canvas.ClipRoundRect(interiorClip, SKClipOperation.Intersect, antialias: true);
				canvas.DrawImage(sampleImage, destination, sampling);
				canvas.Restore();
				return rimDrawn;
			}) ? pixels : null;
		}
		finally
		{
			pinnedSamples.Free();
		}
	}

	private static bool RenderToPixelBuffer(byte[] pixels, int width, int height, Func<SKCanvas, bool> render)
	{
		int rowBytes = width * 4;
		int workerCount = Math.Clamp(Environment.ProcessorCount, 1, Math.Max(1, height / 16));
		int renderFailed = 0;
		GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			nint pixelAddress = pinnedPixels.AddrOfPinnedObject();
			Parallel.For(0, workerCount, (int worker) =>
			{
				int startRow = (int)((long)height * (long)worker / workerCount);
				int endRow = (int)((long)height * (long)(worker + 1) / workerCount);
				if (endRow <= startRow)
				{
					return;
				}
				using SKSurface surface = SKSurface.Create(new SKImageInfo(width, endRow - startRow, SKColorType.Bgra8888, SKAlphaType.Premul), pixelAddress + startRow * rowBytes, rowBytes);
				if (surface == null)
				{
					Interlocked.Exchange(ref renderFailed, 1);
				}
				else
				{
					surface.Canvas.Translate(0f, -startRow);
					if (!render(surface.Canvas))
					{
						Interlocked.Exchange(ref renderFailed, 1);
					}
					surface.Canvas.Flush();
				}
			});
		}
		finally
		{
			pinnedPixels.Free();
		}
		return renderFailed == 0;
	}

	private static SKRuntimeEffect? GetOrCreateEffect()
	{
		lock (_effectLock)
		{
			if (_chromaEffect != null || _chromaEffectFailed)
			{
				return _chromaEffect;
			}
			_chromaEffect = SKRuntimeEffect.CreateShader(ShaderSources.Chroma, out var errors);
			if (_chromaEffect == null)
			{
				_chromaEffectFailed = true;
				AppLogger.Log("Chroma shader: " + errors);
			}
			return _chromaEffect;
		}
	}
}
