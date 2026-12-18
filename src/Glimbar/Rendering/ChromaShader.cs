using System;
using System.Runtime.InteropServices;
using System.Threading;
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

	[ThreadStatic]
	private static ChromaCpuRasterizer? _cpuRasterizer;

	private static ChromaCpuRasterizer CpuRasterizer => _cpuRasterizer ??= new ChromaCpuRasterizer();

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
		if (downsampleFactor <= 0 || width <= 0 || height <= 0 || pixels.Length < width * height * 4 || bounds.IsEmpty)
		{
			return false;
		}
		GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			CpuRasterizer.RenderOpaque(finish, bounds, radius, scale, GetRimWidth(bounds, scale),
				0f, 0f, IslandSide.Top, ChromaPart.Flow, IslandClock.GetAnimationSeconds(),
				0f, 0f, downsampleFactor, width, height, pinnedPixels.AddrOfPinnedObject(), width * 4);
			return true;
		}
		finally
		{
			pinnedPixels.Free();
		}
	}

	public static byte[]? RenderRimPixels(ChromaFinish finish, SKRect bounds, int width, int height, float radius, float scale)
	{
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || bounds.IsEmpty)
		{
			return null;
		}
		byte[] source = new byte[width * 4 * height];
		byte[] pixels = new byte[width * 4 * height];
		GCHandle pin = GCHandle.Alloc(source, GCHandleType.Pinned);
		try
		{
			CpuRasterizer.RenderOpaque(finish, bounds, radius, scale, GetRimWidth(bounds, scale),
				0f, 0f, IslandSide.Top, ChromaPart.Edge, IslandClock.GetAnimationSeconds(),
				0f, 0f, 1f, width, height, pin.AddrOfPinnedObject(), width * 4);
		}
		finally
		{
			pin.Free();
		}
		return ClipToRoundedRect(source, pixels, width, height, bounds, radius) ? pixels : null;
	}

	public static byte[]? RenderSurfacePixels(ChromaFinish finish, SKRect bounds, int width, int height, float radius, float scale)
	{
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || bounds.IsEmpty)
		{
			return null;
		}
		byte[] source = new byte[width * 4 * height];
		byte[] pixels = new byte[width * 4 * height];
		GCHandle pin = GCHandle.Alloc(source, GCHandleType.Pinned);
		try
		{
			CpuRasterizer.RenderOpaque(finish, bounds, radius, scale, GetRimWidth(bounds, scale),
				0f, 0f, IslandSide.Top, ChromaPart.Whole, IslandClock.GetAnimationSeconds(),
				0f, 0f, 1f, width, height, pin.AddrOfPinnedObject(), width * 4);
		}
		finally
		{
			pin.Free();
		}
		return ClipToRoundedRect(source, pixels, width, height, bounds, radius) ? pixels : null;
	}

	private static bool ClipToRoundedRect(byte[] source, byte[] pixels, int width, int height, SKRect bounds, float radius)
	{
		GCHandle sourcePin = GCHandle.Alloc(source, GCHandleType.Pinned);
		GCHandle pixelsPin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
		try
		{
			var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
			using SKImage? image = SKImage.FromPixels(info, sourcePin.AddrOfPinnedObject(), width * 4);
			using SKSurface? surface = SKSurface.Create(info, pixelsPin.AddrOfPinnedObject(), width * 4);
			if (image is null || surface is null)
			{
				return false;
			}
			SKCanvas canvas = surface.Canvas;
			canvas.Clear(SKColors.Transparent);
			float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
			using var round = new SKRoundRect(bounds, clampedRadius);
			canvas.ClipRoundRect(round, SKClipOperation.Intersect, antialias: true);
			canvas.DrawImage(image, 0f, 0f, new SKSamplingOptions(SKFilterMode.Nearest), null);
			canvas.Flush();
			return true;
		}
		finally
		{
			pixelsPin.Free();
			sourcePin.Free();
		}
	}

	private static SKRuntimeEffect? GetOrCreateEffect()
	{
		SKRuntimeEffect? effect = Volatile.Read(ref _chromaEffect);
		if (effect != null || Volatile.Read(ref _chromaEffectFailed))
		{
			return effect;
		}
		lock (_effectLock)
		{
			if (_chromaEffect != null || _chromaEffectFailed)
			{
				return _chromaEffect;
			}
			SKRuntimeEffect? created = SKRuntimeEffect.CreateShader(ShaderSources.Chroma, out var errors);
			if (created == null)
			{
				Volatile.Write(ref _chromaEffectFailed, true);
				AppLogger.Log("Chroma shader: " + errors);
				return null;
			}
			Volatile.Write(ref _chromaEffect, created);
			return created;
		}
	}
}
