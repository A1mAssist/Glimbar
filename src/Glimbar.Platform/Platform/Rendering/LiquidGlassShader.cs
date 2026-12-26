using System;
using System.Threading;
using Glimbar.Core.Clipboard;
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
	internal const float AcrylicBlurSigma = 16f;
	internal const float AcrylicBlurScale = 0.25f;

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

	// Build copies the uniforms. Keep the name/offset tables per render thread, never a backing image.
	private readonly record struct GlassStyle(float Scale, SKColor Color, float Tint, float Flare, float Edge, IslandSide Side, float Rim);
	[ThreadStatic] private static (SKRuntimeShaderBuilder? Builder, GlassStyle? Style) _glass;
	[ThreadStatic] private static (SKRuntimeShaderBuilder? Builder, GlassStyle? Style) _native;
	[ThreadStatic] private static SKRuntimeShaderBuilder? _lensBuilder;

	public static SKShader? CreateGlassShader(GlassBackdrop? backdrop, SKRect bounds, float radius, float scale, SKColor color, SKPointI windowOrigin, float flarePixels = 0f, float edge = 0f, IslandSide side = IslandSide.Top, float rimStrength = 1f)
	{
		if (backdrop is null || GetGlassEffect() is not { } effect)
			return null;
		var builder = _glass.Builder ??= new SKRuntimeShaderBuilder(effect);
		SetGlassUniforms(builder.Uniforms, bounds, radius, ref _glass.Style,
			new GlassStyle(scale, color, GetTintOpacity(backdrop), flarePixels, edge, side, rimStrength));
		using var image = CreateBackdropShader(backdrop, windowOrigin);
		return BuildWithBackdrop(builder, image);
	}

	private static float GetTintOpacity(GlassBackdrop backdrop)
	{
		return (0.22f + 0.36f * Math.Clamp(backdrop.Luminance, 0f, 1f)) * DisplayColorFilter.BlurLook.Tint;
	}

	public static float NativeTintOpacity => VolumeBlurMapper.GetNativeTintOpacity(DisplayColorFilter.GlassBlurPercent);

	// Windows supplies the live blur. Only the tint, rim and attached edge are baked here.
	public static SKShader? CreateNativeGlassShader(SKRect bounds, float radius, float scale, SKColor color, float tintOpacity, float flarePixels, float edge, IslandSide side, float rimStrength)
	{
		if (GetNativeGlassEffect() is not { } effect)
			return null;
		var builder = _native.Builder ??= new SKRuntimeShaderBuilder(effect);
		SetGlassUniforms(builder.Uniforms, bounds, radius, ref _native.Style,
			new GlassStyle(scale, color, tintOpacity, flarePixels, edge, side, rimStrength));
		return builder.Build();
	}

	private static SKShader BuildWithBackdrop(SKRuntimeShaderBuilder builder, SKShader image)
	{
		builder.Children["backdrop"] = image;
		try { return builder.Build(); }
		finally { builder.Children.Reset(); }
	}

	private static void SetGlassUniforms(SKRuntimeEffectUniforms uniforms, SKRect bounds, float radius,
		ref GlassStyle? previous, GlassStyle style)
	{
		// Each uniform assignment allocates in SkiaSharp. A normal reveal only changes the shape.
		SetShape(uniforms, bounds, radius);
		if (previous == style) return;
		if (previous?.Scale != style.Scale || previous?.Color != style.Color || previous?.Tint != style.Tint)
			SetMaterial(uniforms, style.Scale, style.Color, style.Tint);
		if (previous?.Flare != style.Flare) uniforms["flare"] = style.Flare;
		if (previous?.Edge != style.Edge) uniforms["edge"] = style.Edge;
		if (previous?.Rim != style.Rim) uniforms["rimk"] = Math.Clamp(style.Rim, 0f, 1f);
		if (previous?.Side != style.Side)
		{
			uniforms["side"] = (float)style.Side;
			float[] light = _lightUniforms ??= new float[2];
			(light[0], light[1]) = style.Side switch
			{
				IslandSide.Left => (-0.85f, -0.55f),
				IslandSide.Right => (0.85f, -0.55f),
				IslandSide.Bottom => (0.55f, 0.85f),
				_ => (-0.55f, -0.85f),
			};
			uniforms["light"] = light;
		}
		previous = style;
	}

	private static void SetShape(SKRuntimeEffectUniforms uniforms, SKRect bounds, float radius)
	{
		float[] rect = _rectUniforms ??= new float[4];
		(rect[0], rect[1], rect[2], rect[3]) = (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
		uniforms["rect"] = rect;
		uniforms["radius"] = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
	}

	private static void SetMaterial(SKRuntimeEffectUniforms uniforms, float scale, SKColor color, float tintOpacity)
	{
		uniforms["bend"] = _bendDip * scale;
		float[] tint = _tintUniforms ??= new float[4];
		(tint[0], tint[1], tint[2], tint[3]) = (color.Red / 255f, color.Green / 255f, color.Blue / 255f, tintOpacity);
		uniforms["tint"] = tint;
		uniforms["scale"] = scale;
	}

	private static float GetLensBend(GlassBackdrop backdrop)
	{
		return (0.06f + 0.12f * Math.Clamp(backdrop.Luminance, 0f, 1f)) * DisplayColorFilter.BlurLook.Tint;
	}

	// The caller clips in device pixels. Acrylic uses a fixed blur, not the glass slider or lens.
	internal static void DrawCapturedAcrylic(SKCanvas canvas, GlassBackdrop backdrop, SKPointI windowOrigin, SKColor tint)
	{
		float scale = backdrop.Scale > 0f ? backdrop.Scale : 1f;
		SKRect target = SKRect.Create(backdrop.Origin.X - windowOrigin.X, backdrop.Origin.Y - windowOrigin.Y,
			backdrop.Image.Width / scale, backdrop.Image.Height / scale);
		canvas.DrawImage(backdrop.Image, target, new SKSamplingOptions(SKFilterMode.Linear));
		canvas.DrawColor(tint, SKBlendMode.SrcOver);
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
		float coreInset = MathF.Max(_bendDip * _bandScale * scale, radius);
		SKRect coreBounds = new SKRect(MathF.Ceiling(bounds.Left + coreInset), MathF.Ceiling(bounds.Top + coreInset), MathF.Floor(bounds.Right - coreInset), MathF.Floor(bounds.Bottom - coreInset));
		bool hasCore = coreBounds.Width >= 1f && coreBounds.Height >= 1f;
		float clampedRadius = MathF.Min(radius, MathF.Min(bounds.Width, bounds.Height) / 2f);
		bool drawn = UseGlassLensRenderer && GlassLensRenderer.TryDraw(new(bounds, clampedRadius, _bendDip * scale, scale, hasCore ? coreBounds : SKRect.Empty),
			canvas, backdrop, windowOrigin, color, tintOpacity);
		if (drawn && !hasCore)
			return true;
		using SKShader backdropShader = CreateBackdropShader(backdrop, windowOrigin);
		if (!drawn)
		{
			var builder = _lensBuilder ??= new SKRuntimeShaderBuilder(lensEffect);
			SetShape(builder.Uniforms, bounds, radius);
			SetMaterial(builder.Uniforms, scale, color, tintOpacity);
			using SKShader lensShader = BuildWithBackdrop(builder, backdropShader);
			using var lensPaint = new SKPaint { Shader = lensShader, IsAntialias = true };
			int save = canvas.Save();
			try
			{
				if (hasCore) canvas.ClipRect(coreBounds, SKClipOperation.Difference);
				canvas.DrawRoundRect(bounds, radius, radius, lensPaint);
			}
			finally { canvas.RestoreToCount(save); }
		}
		if (hasCore) DrawLensCore(canvas, coreBounds, backdropShader, tintOpacity, color);
		return true;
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
