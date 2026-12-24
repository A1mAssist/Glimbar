using System;
using System.Threading;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal static class LiquidGlassShader
{
	private static SKRuntimeEffect? _glassEffect;

	private static bool _glassEffectFailed;

	private static SKRuntimeEffect? _lensEffect;

	private static bool _lensEffectFailed;

	private static SKRuntimeEffect? _nativeGlassEffect;

	private static bool _nativeGlassEffectFailed;

	[ThreadStatic]
	private static float[]? _rectUniforms;

	[ThreadStatic]
	private static float[]? _tintUniforms;

	[ThreadStatic]
	private static float[]? _lightUniforms;

	private static readonly object _effectLock = new object();

	private const float _bendDip = 13f;

	private const float _bandScale = 2.4f;

	internal static bool UseGlassLensRenderer { get; set; } = true;

	private static SKRuntimeEffect? GetGlassEffect()
	{
		SKRuntimeEffect? effect = Volatile.Read(ref _glassEffect);
		if (effect != null || Volatile.Read(ref _glassEffectFailed))
			return effect;
		lock (_effectLock)
		{
			return CreateEffect(ref _glassEffect, ref _glassEffectFailed, ShaderSources.LiquidGlass);
		}
	}

	private static SKRuntimeEffect? GetLensEffect()
	{
		SKRuntimeEffect? effect = Volatile.Read(ref _lensEffect);
		if (effect != null || Volatile.Read(ref _lensEffectFailed))
			return effect;
		lock (_effectLock)
		{
			return CreateEffect(ref _lensEffect, ref _lensEffectFailed, ShaderSources.GlassLens);
		}
	}

	private static SKRuntimeEffect? GetNativeGlassEffect()
	{
		SKRuntimeEffect? effect = Volatile.Read(ref _nativeGlassEffect);
		if (effect != null || Volatile.Read(ref _nativeGlassEffectFailed))
			return effect;
		lock (_effectLock)
		{
			return CreateEffect(ref _nativeGlassEffect, ref _nativeGlassEffectFailed, ShaderSources.NativeGlass);
		}
	}

	private static SKRuntimeEffect? CreateEffect(ref SKRuntimeEffect? effect, ref bool failed, string source)
	{
		if ((effect != null) | failed)
		{
			return effect;
		}
		SKRuntimeEffect? created = SKRuntimeEffect.CreateShader(source, out var errors);
		if (created == null)
		{
			Volatile.Write(ref failed, true);
			PlatformLog.Log("Liquid glass shader: " + errors);
			return null;
		}
		Volatile.Write(ref effect, created);
		return created;
	}

	public static SKShader? CreateGlassShader(GlassBackdrop? backdrop, SKRect bounds, float radius, float scale, SKColor color, SKPointI windowOrigin, float flarePixels = 0f, float edge = 0f, IslandSide side = IslandSide.Top, float rimStrength = 1f)
	{
		if (backdrop is not null)
		{
			SKRuntimeEffect? effect = GetGlassEffect();
			if (effect != null)
			{
				float tintOpacity = GetTintOpacity(backdrop);
				using SKShader backdropShader = CreateBackdropShader(backdrop, windowOrigin);
				SKRuntimeShaderBuilder builder = new SKRuntimeShaderBuilder(effect);
				using (builder.Uniforms)
				{
					builder.Children["backdrop"] = backdropShader;
					float[] rectUniforms = _rectUniforms ??= new float[4];
					rectUniforms[0] = bounds.Left;
					rectUniforms[1] = bounds.Top;
					rectUniforms[2] = bounds.Right;
					rectUniforms[3] = bounds.Bottom;
					builder.Uniforms["rect"] = rectUniforms;
					builder.Uniforms["radius"] = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
					builder.Uniforms["bend"] = 13f * scale;
					float[] tintUniforms = _tintUniforms ??= new float[4];
					tintUniforms[0] = color.Red / 255f;
					tintUniforms[1] = color.Green / 255f;
					tintUniforms[2] = color.Blue / 255f;
					tintUniforms[3] = tintOpacity;
					builder.Uniforms["tint"] = tintUniforms;
					builder.Uniforms["scale"] = scale;
					builder.Uniforms["flare"] = flarePixels;
					builder.Uniforms["edge"] = edge;
					builder.Uniforms["side"] = (float)side;
					float[] lightUniforms = _lightUniforms ??= new float[2];
					(lightUniforms[0], lightUniforms[1]) = side switch
					{
						IslandSide.Left => (-0.85f, -0.55f),
						IslandSide.Right => (0.85f, -0.55f),
						IslandSide.Bottom => (0.55f, 0.85f),
						_ => (-0.55f, -0.85f),
					};
					builder.Uniforms["light"] = lightUniforms;
					builder.Uniforms["rimk"] = Math.Clamp(rimStrength, 0f, 1f);
					return builder.Build();
				}
			}
		}
		return null;
	}

	private static float GetTintOpacity(GlassBackdrop backdrop)
	{
		return (0.22f + 0.36f * Math.Clamp(backdrop.Luminance, 0f, 1f)) * DisplayColorFilter.BlurLook.Tint;
	}

	internal static float NativeTintOpacity => 0.40f * DisplayColorFilter.BlurLook.Tint;

	// The pane without its captured backdrop. Windows draws the blurred backdrop behind this window;
	// this shader only keeps the glass tint and the light along its rim and attached edge.
	public static SKShader? CreateNativeGlassShader(SKRect bounds, float radius, float scale, SKColor color, float flarePixels, float edge, IslandSide side, float rimStrength)
	{
		SKRuntimeEffect? effect = GetNativeGlassEffect();
		if (effect == null)
			return null;
		SKRuntimeShaderBuilder builder = new SKRuntimeShaderBuilder(effect);
		using (builder.Uniforms)
		{
			float[] rectUniforms = _rectUniforms ??= new float[4];
			rectUniforms[0] = bounds.Left;
			rectUniforms[1] = bounds.Top;
			rectUniforms[2] = bounds.Right;
			rectUniforms[3] = bounds.Bottom;
			builder.Uniforms["rect"] = rectUniforms;
			builder.Uniforms["radius"] = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
			builder.Uniforms["bend"] = 13f * scale;
			float[] tintUniforms = _tintUniforms ??= new float[4];
			tintUniforms[0] = color.Red / 255f;
			tintUniforms[1] = color.Green / 255f;
			tintUniforms[2] = color.Blue / 255f;
			tintUniforms[3] = NativeTintOpacity;
			builder.Uniforms["tint"] = tintUniforms;
			builder.Uniforms["scale"] = scale;
			builder.Uniforms["flare"] = flarePixels;
			builder.Uniforms["edge"] = edge;
			builder.Uniforms["side"] = (float)side;
			float[] lightUniforms = _lightUniforms ??= new float[2];
			(lightUniforms[0], lightUniforms[1]) = side switch
			{
				IslandSide.Left => (-0.85f, -0.55f),
				IslandSide.Right => (0.85f, -0.55f),
				IslandSide.Bottom => (0.55f, 0.85f),
				_ => (-0.55f, -0.85f),
			};
			builder.Uniforms["light"] = lightUniforms;
			builder.Uniforms["rimk"] = Math.Clamp(rimStrength, 0f, 1f);
			return builder.Build();
		}
	}

	private static float GetLensBend(GlassBackdrop backdrop)
	{
		return (0.06f + 0.12f * Math.Clamp(backdrop.Luminance, 0f, 1f)) * DisplayColorFilter.BlurLook.Tint;
	}

	private static SKShader CreateBackdropShader(GlassBackdrop backdrop, SKPointI windowOrigin)
	{
		SKMatrix localMatrix = SKMatrix.CreateTranslation(backdrop.Origin.X - windowOrigin.X, backdrop.Origin.Y - windowOrigin.Y);
		float backdropScale = backdrop.Scale;
		if (backdropScale > 0f && backdropScale != 1f)
		{
			localMatrix = localMatrix.PreConcat(SKMatrix.CreateScale(1f / backdrop.Scale, 1f / backdrop.Scale));
		}
		return backdrop.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear), localMatrix);
	}

	public static bool TryDrawLightlyTintedLens(SKCanvas canvas, SKRect bounds, float radius, float scale, GlassBackdrop? backdrop, SKColor color, SKPointI windowOrigin)
	{
		if (backdrop is not null)
		{
			return DrawGlassWithLens(canvas, bounds, radius, scale, backdrop, color, windowOrigin, GetLensBend(backdrop));
		}
		return TryDrawGlassRoundedRect(canvas, bounds, radius, scale, backdrop, color, windowOrigin);
	}

	public static bool TryDrawTintedLens(SKCanvas canvas, SKRect bounds, float radius, float scale, GlassBackdrop? backdrop, SKColor color, SKPointI windowOrigin)
	{
		if (backdrop is not null)
		{
			return DrawGlassWithLens(canvas, bounds, radius, scale, backdrop, color, windowOrigin, GetTintOpacity(backdrop));
		}
		return TryDrawGlassRoundedRect(canvas, bounds, radius, scale, backdrop, color, windowOrigin);
	}

	private static bool DrawGlassWithLens(SKCanvas canvas, SKRect bounds, float radius, float scale, GlassBackdrop backdrop, SKColor color, SKPointI windowOrigin, float tintOpacity)
	{
		SKRuntimeEffect? lensEffect = GetLensEffect();
		if (lensEffect == null)
		{
			return TryDrawGlassRoundedRect(canvas, bounds, radius, scale, backdrop, color, windowOrigin);
		}
		float coreInset = MathF.Max(31.2f * scale, radius);
		SKRect coreBounds = new SKRect(MathF.Ceiling(bounds.Left + coreInset), MathF.Ceiling(bounds.Top + coreInset), MathF.Floor(bounds.Right - coreInset), MathF.Floor(bounds.Bottom - coreInset));
		bool hasCore = coreBounds.Width >= 1f && coreBounds.Height >= 1f;
		using SKShader backdropShader = CreateBackdropShader(backdrop, windowOrigin);
		float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		if (UseGlassLensRenderer && GlassLensRenderer.GetOrCreate(bounds, clampedRadius, 13f * scale, scale, hasCore ? coreBounds : SKRect.Empty).TryDraw(canvas, backdrop, windowOrigin, color, tintOpacity))
		{
			if (hasCore)
			{
				DrawLensCore(canvas, coreBounds, backdropShader, tintOpacity, color);
			}
			return true;
		}
		SKRuntimeShaderBuilder builder = new SKRuntimeShaderBuilder(lensEffect);
		using (builder.Uniforms)
		{
			builder.Children["backdrop"] = backdropShader;
			float[] rectUniforms = _rectUniforms ??= new float[4];
			rectUniforms[0] = bounds.Left;
			rectUniforms[1] = bounds.Top;
			rectUniforms[2] = bounds.Right;
			rectUniforms[3] = bounds.Bottom;
			builder.Uniforms["rect"] = rectUniforms;
			builder.Uniforms["radius"] = clampedRadius;
			builder.Uniforms["bend"] = 13f * scale;
			float[] tintUniforms = _tintUniforms ??= new float[4];
			tintUniforms[0] = color.Red / 255f;
			tintUniforms[1] = color.Green / 255f;
			tintUniforms[2] = color.Blue / 255f;
			tintUniforms[3] = tintOpacity;
			builder.Uniforms["tint"] = tintUniforms;
			builder.Uniforms["scale"] = scale;
			using SKShader lensShader = builder.Build();
			canvas.Save();
			if (hasCore)
			{
				canvas.ClipRect(coreBounds, SKClipOperation.Difference);
			}
			using (SKPaint lensPaint = new SKPaint
			{
				Shader = lensShader,
				IsAntialias = true
			})
			{
				canvas.DrawRoundRect(bounds, radius, radius, lensPaint);
			}
			canvas.Restore();
			if (hasCore)
			{
				DrawLensCore(canvas, coreBounds, backdropShader, tintOpacity, color);
			}
			return true;
		}
	}

	private static void DrawLensCore(SKCanvas canvas, SKRect bounds, SKShader shader, float tintOpacity, SKColor color)
	{
		using (SKPaint backdropPaint = new SKPaint
		{
			Shader = shader
		})
		{
			canvas.DrawRect(bounds, backdropPaint);
		}
		using SKPaint tintPaint = new SKPaint
		{
			Color = color.WithAlpha((byte)MathF.Round(Math.Clamp(tintOpacity, 0f, 0.95f) * 255f))
		};
		canvas.DrawRect(bounds, tintPaint);
	}

	public static bool TryDrawGlassRoundedRect(SKCanvas canvas, SKRect bounds, float radius, float scale, GlassBackdrop? backdrop, SKColor color, SKPointI windowOrigin)
	{
		using SKShader? glassShader = CreateGlassShader(backdrop, bounds, radius, scale, color, windowOrigin);
		if (glassShader == null)
		{
			return false;
		}
		using SKPaint paint = new SKPaint
		{
			Shader = glassShader,
			IsAntialias = true
		};
		canvas.DrawRoundRect(bounds, radius, radius, paint);
		return true;
	}
}
