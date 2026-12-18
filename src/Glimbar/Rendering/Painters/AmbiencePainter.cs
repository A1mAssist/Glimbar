using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class AmbiencePainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private record struct AmbienceField(float Left, float Top, float Width, float Span, float Bottom, float Time)
	{
		public float GetParticleVerticalOffset(float startFraction, float speed) =>
			(startFraction * Span + Time * speed) % Span;

		public float GetParticleHorizontalPosition(float startFraction, float offset)
		{
			float period = Width + 20f;
			float wrapped = (startFraction * Width + offset) % period;
			return Left + (wrapped + Width + 20f) % period - 10f;
		}

		public bool IsOutsideVerticalBounds(float y) => y > Bottom + 10f || y < Top - 14f;
	}

	private static readonly SKPath SparklePath = CreateSparklePath();
	private static readonly float[] PeachGlowStops = [0f, 0.65f, 1f];
	private const int MaxCachedPeachGlowShaders = 2048;
	private readonly Dictionary<(float Radius, SKColor Color, byte Alpha), SKShader> _peachGlowShaders = new();
	private SKRect _garlandAnchorBounds;
	private float _garlandAnchorRadius;
	private float _garlandAnchorFlare;
	private SKPoint[] _garlandAnchors = [];
	private List<LightGarlandPainter.BulbPlace> _garlandBulbs = [];
	private float[] _garlandBulbAngles = [];
	private SKPath? _garlandWirePath;
	private LightGarlandPainter.SnowDriftGeometry? _garlandSnowGeometry;
	private (SKRect Bounds, float Radius, float Flare, float Height)? _garlandSnowKey;
	private LightGarlandPainter.CornerSnowBankGeometry? _garlandCornerSnowGeometry;
	private (SKRect Bounds, float Radius, float BankHeight, float BankWidth)? _garlandCornerSnowKey;
	private readonly OrbitParticles _orbitParticles = new OrbitParticles();

	internal void DrawThemeAmbience(SKCanvas canvas, SKRect bounds, float expansion, float cornerRadius, bool coveredByOpaqueContent = false)
	{
		if (expansion < 0.05f) return;
		if (ReduceMotion)
		{
			if (!coveredByOpaqueContent && LightGarlandPainter.IsChristmasTheme(Theme))
			{
				DrawGarlandCorner(canvas, bounds, cornerRadius, expansion);
			}
			return;
		}

		AmbienceField field = new(bounds.MidX - _metrics.ExpandedWidth / 2f, bounds.Top, _metrics.ExpandedWidth,
			_metrics.MaxExpandedHeight + 24f, bounds.Bottom, (float)_animationClock);
		switch (Theme.Name)
		{
			case "sakura":
				if (!coveredByOpaqueContent) DrawSakuraPetals(canvas, field, expansion);
				break;
			case "rose":
				if (!coveredByOpaqueContent) DrawRoseHearts(canvas, field, expansion);
				break;
			case "lavender":
				if (!coveredByOpaqueContent) DrawLavenderSparkles(canvas, field, expansion);
				break;
			case "peach":
				if (!coveredByOpaqueContent) DrawPeachGlow(canvas, field, expansion);
				break;
			case "candyglass":
				if (!coveredByOpaqueContent) DrawAmbienceBubbles(canvas, field, expansion);
				break;
			case "christmas":
				if (!coveredByOpaqueContent) DrawChristmasParticles(canvas, field, expansion, bounds, cornerRadius);
				break;
			default:
				return;
		}
		RequestAnimationFrameIfMotionEnabled("DrawThemeAmbience");
	}

	private void DrawSakuraPetals(SKCanvas canvas, AmbienceField field, float opacity)
	{
		for (int i = 0; i < 11; i++)
		{
			float fallDistance = field.GetParticleVerticalOffset(GetParticleRandomFraction(i * 3 + 7), 9f + 7f * GetParticleRandomFraction(i * 17 + 2));
			float y = field.Top - 12f + fallDistance;
			if (!field.IsOutsideVerticalBounds(y))
			{
				float sway = MathF.Sin(field.Time * (0.6f + 0.5f * GetParticleRandomFraction(i * 9 + 4)) + i) * 14f;
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 23 + 1), sway + fallDistance * 0.25f);
				float radius = 4.6f + 2.6f * GetParticleRandomFraction(i * 29 + 8);
				canvas.Save();
				canvas.Translate(x, y);
				canvas.RotateDegrees(field.Time * (40f + 50f * GetParticleRandomFraction(i * 11 + 6)) + i * 40f);
				_fillPaint.Shader = null;
				_fillPaint.Color = new SKColor(byte.MaxValue, 196, 210, (byte)(112f * opacity));
				canvas.DrawOval(0f, 0f, radius, radius * 0.62f, _fillPaint);
				canvas.Restore();
			}
		}
	}

	private void DrawRoseHearts(SKCanvas canvas, AmbienceField field, float opacity)
	{
		for (int i = 0; i < 9; i++)
		{
			float riseDistance = field.GetParticleVerticalOffset(GetParticleRandomFraction(i * 5 + 3), 7f + 6f * GetParticleRandomFraction(i * 13 + 1));
			float y = field.Top + field.Span - 12f - riseDistance;
			if (!field.IsOutsideVerticalBounds(y))
			{
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 19 + 2), MathF.Sin(field.Time * 0.9f + i * 1.7f) * 10f);
				float fadeIn = MathF.Min(1f, riseDistance / 40f);
				float size = 9f + 6f * GetParticleRandomFraction(i * 7 + 9);
				ProgressPainter.DrawHeart(canvas, _fillPaint, _hairlineStrokePaint, x, y, size,
					new SKColor(byte.MaxValue, 143, 177, (byte)(140f * opacity * fadeIn)), true);
			}
		}
	}

	private void DrawLavenderSparkles(SKCanvas canvas, AmbienceField field, float opacity)
	{
		for (int i = 0; i < 16; i++)
		{
			float y = field.Top + field.GetParticleVerticalOffset(GetParticleRandomFraction(i * 7 + 2), 2.5f);
			if (!field.IsOutsideVerticalBounds(y))
			{
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 31 + 5), field.Time * 1.5f);
				float twinkle = MathF.Pow(0.5f + 0.5f * MathF.Sin(field.Time * (0.9f + 1.4f * GetParticleRandomFraction(i * 3 + 1)) + i * 2.1f), 2f);
				SKColor color = ((i % 4 == 0) ? GetForegroundColor() : new SKColor(195, 166, byte.MaxValue)).WithAlpha((byte)((32f + 128f * twinkle) * opacity));
				DrawSparkle(canvas, x, y, 2.2f + 2.6f * twinkle * GetParticleRandomFraction(i * 11 + 4) + 1f, color);
			}
		}
	}

	private void DrawPeachGlow(SKCanvas canvas, AmbienceField field, float opacity)
	{
		for (int i = 0; i < 7; i++)
		{
			float y = field.Top + GetParticleRandomFraction(i * 13 + 6) * field.Span + MathF.Sin(field.Time * 0.4f + i) * 8f;
			if (!field.IsOutsideVerticalBounds(y))
			{
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 17 + 3), field.Time * (4f + 4f * GetParticleRandomFraction(i * 5 + 2)));
				float radius = 18f + 16f * GetParticleRandomFraction(i * 23 + 7);
				SKColor color = GetParticleRandomFraction(i * 2 + 9) > 0.5f ? new SKColor(255, 179, 138) : new SKColor(255, 214, 168);
				byte alpha = (byte)((68f + 24f * MathF.Sin(field.Time * 0.7f + i * 1.3f)) * opacity);
				if (!_peachGlowShaders.TryGetValue((radius, color, alpha), out SKShader? shader))
				{
					if (_peachGlowShaders.Count >= MaxCachedPeachGlowShaders)
						DisposePeachGlowShaders();
					shader = SKShader.CreateRadialGradient(SKPoint.Empty, radius,
						[color.WithAlpha(alpha), color.WithAlpha((byte)(alpha / 3)), color.WithAlpha(0)],
						PeachGlowStops, SKShaderTileMode.Clamp);
					_peachGlowShaders[(radius, color, alpha)] = shader;
				}
				int saveCount = canvas.Save();
				try
				{
					canvas.Translate(x, y);
					_fillPaint.Color = SKColors.White;
					_fillPaint.Shader = shader;
					canvas.DrawCircle(0f, 0f, radius, _fillPaint);
				}
				finally
				{
					_fillPaint.Shader = null;
					canvas.RestoreToCount(saveCount);
				}
			}
		}
	}

	internal void DisposePeachGlowShaders()
	{
		foreach (SKShader shader in _peachGlowShaders.Values)
		{
			shader.Dispose();
		}
		_peachGlowShaders.Clear();
	}

	private void DrawAmbienceBubbles(SKCanvas canvas, AmbienceField field, float opacity)
	{
		for (int i = 0; i < 12; i++)
		{
			float riseDistance = field.GetParticleVerticalOffset(GetParticleRandomFraction(i * 3 + 5), 11f + 9f * GetParticleRandomFraction(i * 7 + 3));
			float y = field.Top + field.Span - 10f - riseDistance;
			if (!field.IsOutsideVerticalBounds(y))
			{
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 29 + 4), MathF.Sin(field.Time * 1.3f + i * 2.3f) * 6f);
				float radius = 2.4f + 3.6f * GetParticleRandomFraction(i * 17 + 1);
				float fadeIn = MathF.Min(1f, riseDistance / 30f);
				_hairlineStrokePaint.StrokeWidth = 1f;
				_hairlineStrokePaint.Color = new SKColor(byte.MaxValue, 228, 240, (byte)(128f * opacity * fadeIn));
				canvas.DrawCircle(x, y, radius, _hairlineStrokePaint);
				_fillPaint.Shader = null;
				_fillPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, (byte)(144f * opacity * fadeIn));
				canvas.DrawCircle(x - radius * 0.35f, y - radius * 0.35f, MathF.Max(0.8f, radius * 0.22f), _fillPaint);
			}
		}
	}

	internal static float GetParticleRandomFraction(int seed)
	{
		int hash = seed * -1640531535;
		int mixed = (hash ^ (hash >>> 15)) * -2048144777;
		return (float)(uint)((mixed ^ (mixed >>> 13)) & 0xFFFFFF) / 16777216f;
	}

	internal void DrawGarlandFinish(SKCanvas canvas, SKRect bounds, float cornerRadius, float notchFlare)
	{
		if (bounds.Width < 40f || bounds.Height < 8f)
		{
			return;
		}
		cornerRadius = MathF.Min(cornerRadius, bounds.Height / 2f);
		if (notchFlare <= 0.01f && bounds.Top >= 3f)
		{
			float snowHeight = MathF.Min(5f, bounds.Top - 0.5f);
			var snowKey = (bounds, cornerRadius, notchFlare, snowHeight);
			if (_garlandSnowGeometry is null || _garlandSnowKey != snowKey)
			{
				_garlandSnowGeometry?.Dispose();
				_garlandSnowGeometry = LightGarlandPainter.CreateSnowDriftGeometry(bounds.Left + 1f, bounds.Right - 1f,
					sampleX => LightGarlandPainter.GetTopEdgeY(bounds, cornerRadius, sampleX), snowHeight, 3);
				_garlandSnowKey = snowKey;
			}
			_garlandSnowGeometry.Draw(canvas, 1f);
		}
		float inset = MathF.Min(cornerRadius * 0.55f, bounds.Width * 0.12f);
		float left = bounds.Left + inset;
		float right = bounds.Right - inset;
		int segments = Math.Max(2, (int)MathF.Round((right - left) / 30f));
		bool stableLayout = _garlandAnchors.Length == segments + 1 && _garlandAnchorBounds == bounds &&
			_garlandAnchorRadius == cornerRadius && _garlandAnchorFlare == notchFlare;
		if (!stableLayout)
		{
			_garlandAnchorBounds = bounds;
			_garlandAnchorRadius = cornerRadius;
			_garlandAnchorFlare = notchFlare;
			SKPoint[] anchors = new SKPoint[segments + 1];
			for (int i = 0; i <= segments; i++)
			{
				float x = left + (right - left) * i / segments;
				anchors[i] = new SKPoint(x, LightGarlandPainter.GetBottomEdgeY(bounds, cornerRadius, x) - 0.6f);
			}
			_garlandAnchors = anchors;
			_garlandBulbs = LightGarlandPainter.LayoutBulbs(anchors, 4.2f, 2);
			_garlandBulbAngles = new float[_garlandBulbs.Count];
			for (int index = 0; index < _garlandBulbs.Count; index++)
			{
				_garlandBulbAngles[index] = MathF.Atan(_garlandBulbs[index].Slope) * 180f / MathF.PI * 0.35f;
			}
			_garlandWirePath?.Dispose();
			_garlandWirePath = LightGarlandPainter.CreateWirePath(anchors, 4.2f);
		}
		SKPoint[] garlandAnchors = _garlandAnchors;
		if (_garlandWirePath is not null)
		{
			LightGarlandPainter.DrawWire(canvas, _garlandWirePath, 0.9f, 1f);
		}
		float time = (float)_animationClock;
		var bulbAtlasKey = new LightGarlandPainter.BulbAtlasKey(bounds, cornerRadius, notchFlare, canvas.TotalMatrix, 3.3f);
		if (!stableLayout || !LightGarlandPainter.TryDrawBulbAtlas(canvas, _garlandBulbs, _garlandBulbAngles, 3.3f, time, bulbAtlasKey, garlandAnchors))
		{
			for (int index = 0; index < _garlandBulbs.Count; index++)
			{
				LightGarlandPainter.BulbPlace bulb = _garlandBulbs[index];
				float brightness = 0.82f + 0.18f * MathF.Sin(time * 2.1f + bulb.Index * 1.7f);
				LightGarlandPainter.DrawBulb(canvas, bulb.At, 3.3f, _garlandBulbAngles[index], LightGarlandPainter.GetBulbColor(bulb.Index), brightness, 1f, stableLayout);
			}
			LightGarlandPainter.DrawHolly(canvas, new SKPoint(garlandAnchors[0].X - 2f, garlandAnchors[0].Y + 1.5f), 15f, 20f, false, 1f, stableLayout);
			LightGarlandPainter.DrawHolly(canvas, new SKPoint(garlandAnchors[^1].X + 2f, garlandAnchors[^1].Y + 1.5f), 15f, 20f, true, 1f, stableLayout);
		}
	}

	private void DrawChristmasParticles(SKCanvas canvas, AmbienceField field, float opacity, SKRect bounds, float cornerRadius)
	{
		SKPoint? localPointer = GetPanelPointer() is { } pointer
			? new SKPoint(pointer.X - field.Left, pointer.Y - field.Top)
			: null;
		_orbitParticles.Update(_frameDeltaSeconds, field.Width, field.Span, localPointer);
		_orbitParticles.Draw(canvas, new SKPoint(field.Left, field.Top), field.Bottom, opacity, _fillPaint, _hairlineStrokePaint);
		for (int i = 0; i < 5; i++)
		{
			float y = field.Top + 10f + GetParticleRandomFraction(i * 41 + 7) * (field.Span - 20f);
			if (!field.IsOutsideVerticalBounds(y))
			{
				float x = field.GetParticleHorizontalPosition(GetParticleRandomFraction(i * 43 + 9), 0f);
				float twinkle = MathF.Pow(0.5f + 0.5f * MathF.Sin(field.Time * (0.8f + 0.9f * GetParticleRandomFraction(i * 3 + 4)) + i * 2.7f), 2f);
				DrawSparkle(canvas, x, y, 1.8f + 2.2f * twinkle, new SKColor(246, 212, 122, (byte)((48f + 144f * twinkle) * opacity)));
			}
		}
		DrawGarlandCorner(canvas, bounds, cornerRadius, opacity);
	}

	private void DrawGarlandCorner(SKCanvas canvas, SKRect bounds, float cornerRadius, float opacity)
	{
		float bankHeight = MathF.Min(cornerRadius * 0.4f, 12f);
		float bankWidth = cornerRadius + 40f;
		var key = (bounds, cornerRadius, bankHeight, bankWidth);
		if (_garlandCornerSnowGeometry is null || _garlandCornerSnowKey != key)
		{
			_garlandCornerSnowGeometry?.Dispose();
			_garlandCornerSnowGeometry = LightGarlandPainter.CreateCornerSnowBanksGeometry(bounds, cornerRadius, bankHeight, bankWidth);
			_garlandCornerSnowKey = key;
		}
		_garlandCornerSnowGeometry.Draw(canvas, opacity);
		LightGarlandPainter.DrawHolly(canvas, new SKPoint(bounds.Left + 22f, bounds.Top + 19f), 15f, -12f, false, opacity, opacity >= 0.999f);
	}

	internal void DrawSparkle(SKCanvas canvas, float x, float y, float radius, SKColor color)
	{
		if (radius < 0.3f)
		{
			return;
		}
		canvas.Save();
		canvas.Translate(x, y);
		canvas.Scale(radius);
		_fillPaint.Shader = null;
		_fillPaint.Color = color;
		canvas.DrawPath(SparklePath, _fillPaint);
		canvas.Restore();
	}

	private static SKPath CreateSparklePath()
	{
		using var builder = new SKPathBuilder();
		builder.MoveTo(0f, -1f);
		builder.QuadTo(0.28f, -0.28f, 1f, 0f);
		builder.QuadTo(0.28f, 0.28f, 0f, 1f);
		builder.QuadTo(-0.28f, 0.28f, -1f, 0f);
		builder.QuadTo(-0.28f, -0.28f, 0f, -1f);
		builder.Close();
		return builder.Detach();
	}

	internal override void DisposeResources()
	{
		DisposePeachGlowShaders();
		_garlandWirePath?.Dispose();
		_garlandWirePath = null;
		_garlandSnowGeometry?.Dispose();
		_garlandSnowGeometry = null;
		_garlandCornerSnowGeometry?.Dispose();
		_garlandCornerSnowGeometry = null;
	}
}
