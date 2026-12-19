using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using BarFrame = Glimbar.Rendering.IslandRenderer.BarFrame;

namespace Glimbar.Rendering.Painters;

internal sealed class ProgressPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private struct EmberParticle
	{
		public float OffsetX;

		public float OffsetY;

		public float VelocityX;

		public float VelocityY;

		public float RemainingLife;
	}

	private static readonly SKPath HeartPath = GetHeartPath();
	private static readonly float[] CometGradientStops = [0f, 0.75f, 1f];
	private static readonly float WaveAngularFrequency = MathF.PI / 10f;
	private static readonly double WaveStepSin = Math.Sin(WaveAngularFrequency * 5f);
	private static readonly double WaveStepCos = Math.Cos(WaveAngularFrequency * 5f);
	private readonly SKColor[] _cometGradientColors = new SKColor[3];
	private SKPath? _wavePath;
	private static SKRuntimeEffect? _waveStrokeEffect;
	private static bool _waveStrokeEffectFailed;
	private static readonly object WaveStrokeEffectLock = new();
	private unsafe delegate SKShader? ToShaderWithData(SKRuntimeEffect effect, SKData? uniforms, SKObject[]? children, SKMatrix* localMatrix);
	private static readonly ToShaderWithData? WaveToShaderWithData = CreateWaveToShaderWithData();
	private readonly float[] _waveStrokeGeo = new float[4];
	private readonly float[] _waveStrokeWave = new float[3];
	private readonly float[] _waveStrokeStyle = new float[2];
	private readonly float[] _waveStrokeTint = new float[4];
	private SKShader? _cometGradientShader;
	private (SKColor Color, float Alpha) _cometGradientKey;
	private readonly List<EmberParticle> _embers = new();
	private float _emberSpawnProgress;
	private string _progressShapeTitle = "";
	private float[] _lyricWeights = Array.Empty<float>();

	internal SKPaint? WaveStrokePaint { get; set; }

	internal SKRuntimeEffectUniforms? WaveStrokeUniforms { get; set; }

	private static SKPath GetHeartPath()
	{
		SKPath heartPath = SKPath.ParseSvgPathData("M19 14c1.49-1.46 3-3.21 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.76 0-3 .5-4.5 2-1.5-1.5-2.74-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4.05 3 5.5l7 7Z");
		SKMatrix transform = SKMatrix.CreateTranslation(-12f, -12f);
		heartPath.Transform(in transform);
		_ = heartPath.Bounds;
		_ = heartPath.TightBounds;
		return heartPath;
	}

	internal static void DrawHeart(SKCanvas canvas, SKPaint fillPaint, SKPaint hairlineStrokePaint,
		float centerX, float centerY, float size, SKColor color, bool filled)
	{
		canvas.Save();
		canvas.Translate(centerX, centerY);
		canvas.Scale(size / 24f);
		if (filled)
		{
			fillPaint.Shader = null;
			fillPaint.Color = color;
			canvas.DrawPath(HeartPath, fillPaint);
		}
		else
		{
			hairlineStrokePaint.StrokeWidth = 2.2f;
			hairlineStrokePaint.Color = color;
			canvas.DrawPath(HeartPath, hairlineStrokePaint);
		}
		canvas.Restore();
	}

	internal void ClearCometGradientShader()
	{
		_cometGradientShader?.Dispose();
		_cometGradientShader = null;
		_cometGradientKey = default;
	}

	internal void DrawSimpleProgress(BarFrame frame)
	{
		float height = 4f + 4f * frame.Hover;
		DrawRoundedBar(frame.Canvas, frame.Left, frame.Cy - height / 2f, frame.Width, height, GetProgressTrackColor((byte)38, frame.Alpha));
		if (frame.Progress > 0f)
		{
			DrawRoundedBar(frame.Canvas, frame.Left, frame.Cy - height / 2f, MathF.Max(height, frame.Head - frame.Left), height, frame.Color);
		}
	}

#pragma warning disable CS0618 // SKPathBuilder cannot reuse a detached path without allocating per frame.
	internal void DrawWaveProgress(BarFrame frame, float playingAmount)
	{
		SKCanvas canvas = frame.Canvas;
		float strokeWidth = 2.6f + 1.4f * frame.Hover;
		float amplitude = 2.8f * playingAmount;
		_hairlineStrokePaint.StrokeWidth = strokeWidth;
		if (frame.Head + 7f < frame.Right)
		{
			float start = frame.Head + 7f;
			float radius = strokeWidth * 0.5f;
			DrawRoundedBar(canvas, start - radius, frame.Cy - radius, frame.Right - start + strokeWidth, strokeWidth,
				GetProgressTrackColor((byte)46, frame.Alpha));
		}
		if (frame.Head > frame.Left + 1f)
		{
			if (canvas.Context == null || !TryDrawWaveProgressGpu(canvas, frame, amplitude, strokeWidth))
			{
				SKPath wave = _wavePath ??= new SKPath();
				wave.Rewind();
				float left = frame.Left;
				float head = frame.Head;
				float taperStart = head - 10f;
				float x = left;
				double angleSin = Math.Sin(0f - frame.Seconds * 4.4f);
				double angleCos = Math.Cos(0f - frame.Seconds * 4.4f);
				float y = (float)angleSin * amplitude * MathF.Min(1f, (head - x) / 10f);
				float taper = x > taperStart ? -0.1f : 0f;
				float slope = (float)(angleCos * WaveAngularFrequency) * amplitude * MathF.Min(1f, (head - x) / 10f)
					+ (float)angleSin * amplitude * taper;
				wave.MoveTo(x, frame.Cy + y);
				while (x < head)
				{
					float step = MathF.Min(5f, head - x);
					double stepSin = WaveStepSin;
					double stepCos = WaveStepCos;
					if (step < 5f)
					{
						stepSin = Math.Sin(WaveAngularFrequency * step);
						stepCos = Math.Cos(WaveAngularFrequency * step);
					}
					double nextSin = angleSin * stepCos + angleCos * stepSin;
					angleCos = angleCos * stepCos - angleSin * stepSin;
					angleSin = nextSin;
					float nextX = x + step;
					float nextTaperAmount = MathF.Min(1f, (head - nextX) / 10f);
					float nextY = (float)angleSin * amplitude * nextTaperAmount;
					float nextSlope = (float)(angleCos * WaveAngularFrequency) * amplitude * nextTaperAmount
						+ (nextX > taperStart ? (float)angleSin * amplitude * -0.1f : 0f);
					wave.CubicTo(x + step / 3f, frame.Cy + y + slope * step / 3f,
						nextX - step / 3f, frame.Cy + nextY - nextSlope * step / 3f,
						nextX, frame.Cy + nextY);
					x = nextX;
					y = nextY;
					slope = nextSlope;
				}
				wave.LineTo(head, frame.Cy);
				_hairlineStrokePaint.Color = frame.Color;
				canvas.DrawPath(wave, _hairlineStrokePaint);
			}
		}
		float thumbHeight = 11f + 3f * frame.Hover;
		float thumbWidth = 3.4f + frame.Hover;
		DrawRoundedBar(canvas, frame.Head - thumbWidth / 2f, frame.Cy - thumbHeight / 2f, thumbWidth, thumbHeight, GetForegroundColor().WithAlpha((byte)(255f * frame.Alpha)));
	}
#pragma warning restore CS0618

	private static SKRuntimeEffect? GetWaveStrokeEffect()
	{
		SKRuntimeEffect? effect = Volatile.Read(ref _waveStrokeEffect);
		if (effect != null || Volatile.Read(ref _waveStrokeEffectFailed))
		{
			return effect;
		}
		lock (WaveStrokeEffectLock)
		{
			if (_waveStrokeEffect != null || _waveStrokeEffectFailed)
			{
				return _waveStrokeEffect;
			}
			SKRuntimeEffect? created = SKRuntimeEffect.CreateShader(ShaderSources.WaveStroke, out string errors);
			if (created == null)
			{
				Volatile.Write(ref _waveStrokeEffectFailed, true);
				Glimbar.App.AppLogger.Log("Wave stroke shader: " + errors);
				return null;
			}
			Volatile.Write(ref _waveStrokeEffect, created);
			return created;
		}
	}

	private unsafe bool TryDrawWaveProgressGpu(SKCanvas canvas, BarFrame frame, float amplitude, float strokeWidth)
	{
		SKRuntimeEffect? effect = GetWaveStrokeEffect();
		if (effect == null || WaveToShaderWithData == null)
		{
			return false;
		}
		SKMatrix matrix = canvas.TotalMatrix;
		float scale = MathF.Abs(matrix.ScaleX);
		float mark = scale > 0.01f ? 1f / scale : 1f;
		float halfWidth = strokeWidth * 0.5f;
		float margin = halfWidth + 2f * mark;
		_waveStrokeGeo[0] = frame.Left;
		_waveStrokeGeo[1] = frame.Head;
		_waveStrokeGeo[2] = frame.Cy;
		_waveStrokeGeo[3] = amplitude;
		_waveStrokeWave[0] = WaveAngularFrequency;
		_waveStrokeWave[1] = 0f - frame.Seconds * 4.4f;
		_waveStrokeWave[2] = 10f;
		_waveStrokeStyle[0] = halfWidth;
		_waveStrokeStyle[1] = mark;
		SKColor color = frame.Color;
		_waveStrokeTint[0] = color.Red / 255f;
		_waveStrokeTint[1] = color.Green / 255f;
		_waveStrokeTint[2] = color.Blue / 255f;
		_waveStrokeTint[3] = color.Alpha / 255f;
		SKRect rect = SKRect.Create(frame.Left - margin, frame.Cy - amplitude - margin,
			frame.Head - frame.Left + margin * 2f, (amplitude + margin) * 2f);
		SKRuntimeEffectUniforms uniforms = WaveStrokeUniforms ??= new SKRuntimeEffectUniforms(effect);
		uniforms["geo"] = _waveStrokeGeo;
		uniforms["wave"] = _waveStrokeWave;
		uniforms["style"] = _waveStrokeStyle;
		uniforms["tint"] = _waveStrokeTint;
		// SkiaSharp's public ToShader(uniforms) leaves its uniform SKData for the
		// finalizer on every call. Pass an owned copy through the same private
		// native binding and dispose it with the shader instead.
		using SKData data = uniforms.ToData();
		using SKShader? shader = WaveToShaderWithData(effect, data, null, null);
		if (shader == null)
		{
			return false;
		}
		SKPaint paint = WaveStrokePaint ??= new SKPaint { IsAntialias = false };
		paint.Shader = shader;
		try
		{
			canvas.DrawRect(rect, paint);
		}
		finally
		{
			paint.Shader = null;
		}
		return true;
	}

	private static unsafe ToShaderWithData? CreateWaveToShaderWithData()
	{
		try
		{
			MethodInfo? method = typeof(SKRuntimeEffect).GetMethod("ToShader", BindingFlags.Instance | BindingFlags.NonPublic,
				null, [typeof(SKData), typeof(SKObject[]), typeof(SKMatrix*)], null);
			return method is null ? null : (ToShaderWithData)Delegate.CreateDelegate(typeof(ToShaderWithData), method);
		}
		catch
		{
			return null;
		}
	}

	internal void DrawPixelProgress(BarFrame frame, float playingAmount)
	{
		SKCanvas canvas = frame.Canvas;
		int columnCount = (int)(frame.Width / 4.5f) + 1;
		int headIndex = -1;
		int headRows = 1;
		for (int index = 0; index < columnCount; index++)
		{
			float left = frame.Left + (float)index * 4.5f;
			float centerX = left + 1.5f;
			bool played = centerX <= frame.Head;
			float hover = ((frame.HoverX >= 0f) ? (MathF.Exp(0f - MathF.Pow((centerX - frame.Left - frame.HoverX) / 15f, 2f)) * frame.Hover) : 0f);
			int rows = 1 + (int)MathF.Round(hover * 2.4f);
			if (played && centerX + 4.5f > frame.Head)
			{
				headIndex = index;
				headRows = rows;
				continue;
			}
			float intensity = (played ? (0.62f + 0.38f * (0.5f + 0.5f * MathF.Sin(frame.Seconds * 5f - (float)index * 0.45f)) * playingAmount + 0.2f * (1f - playingAmount)) : (0.17f + hover * 0.3f));
			_fillPaint.Color = (played ? frame.Color : GetContrastColor().WithAlpha((byte)(255f * frame.Alpha))).WithAlpha((byte)(Math.Clamp(intensity, 0f, 1f) * (played ? ((float)(int)frame.Color.Alpha) : (255f * frame.Alpha))));
			for (int row = 0; row < rows; row++)
			{
				canvas.DrawRect(SKRect.Create(left, frame.Cy + 1.5f - 3f - (float)row * 4.5f, 3f, 3f), _fillPaint);
			}
		}
		if (headIndex >= 0)
		{
			float headLeft = frame.Left + (float)headIndex * 4.5f - 0.5f;
			float glowSize = 7f + 4f * (0.5f + 0.5f * MathF.Sin(frame.Seconds * 4f)) * playingAmount;
			SKPaint paint = GetGlowPaintForColor(glowSize / 2f, GetProgressGlowColor(frame));
			for (int glowRow = 0; glowRow < headRows; glowRow++)
			{
				canvas.DrawRect(SKRect.Create(headLeft, frame.Cy + 2f - 4f - (float)glowRow * 4.5f, 4f, 4f), paint);
			}
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * frame.Alpha));
			for (int headRow = 0; headRow < headRows; headRow++)
			{
				canvas.DrawRect(SKRect.Create(headLeft, frame.Cy + 2f - 4f - (float)headRow * 4.5f, 4f, 4f), _fillPaint);
			}
		}
	}

	private static SKColor GetProgressGlowColor(BarFrame frame)
	{
		return frame.Color.WithAlpha((byte)((float)(int)frame.Color.Alpha * frame.Alpha));
	}

	internal void DrawCometProgress(BarFrame frame, bool playing, float playingAmount)
	{
		SKCanvas canvas = frame.Canvas;
		float height = 3f + 3f * frame.Hover;
		DrawRoundedBar(canvas, frame.Left, frame.Cy - height / 2f, frame.Width, height, GetProgressTrackColor((byte)31, frame.Alpha));
		if (frame.Head > frame.Left + 1f)
		{
			// Opacity stays in the key: modulating paint alpha changes 8-bit gradient rounding.
			var key = (frame.Color, frame.Alpha);
			if (_cometGradientShader is null || _cometGradientKey != key)
			{
				_cometGradientShader?.Dispose();
				_cometGradientColors[0] = frame.Color.WithAlpha((byte)(20f * frame.Alpha));
				_cometGradientColors[1] = frame.Color.WithAlpha((byte)(144f * frame.Alpha));
				_cometGradientColors[2] = frame.Color;
				_cometGradientShader = SKShader.CreateLinearGradient(new SKPoint(0f, 0f), new SKPoint(1f, 0f),
					_cometGradientColors, CometGradientStops, SKShaderTileMode.Clamp);
				_cometGradientKey = key;
			}
			float width = frame.Head - frame.Left;
			SKRect fillBounds = new(frame.Left, frame.Cy - height / 2f, frame.Head, frame.Cy + height / 2f);
			_fillPaint.Color = SKColors.White;
			_fillPaint.Shader = _cometGradientShader;
			int saved = canvas.Save();
			try
			{
				canvas.Translate(frame.Left, 0f);
				canvas.Scale(width, 1f);
				canvas.DrawRoundRect(SKRect.Create(0f, fillBounds.Top, 1f, height), height / 2f / width, height / 2f, _fillPaint);
			}
			finally
			{
				_fillPaint.Shader = null;
				canvas.RestoreToCount(saved);
			}
		}
		float deltaSeconds = _frameDeltaSeconds;
		if (playing && !ReduceMotion)
		{
			_emberSpawnProgress += deltaSeconds * 24f;
			while (_emberSpawnProgress > 1f)
			{
				_emberSpawnProgress--;
				_embers.Add(new EmberParticle
				{
					OffsetX = frame.Head - frame.Left,
					OffsetY = 0f,
					VelocityX = 0f - (8f + Random.Shared.NextSingle() * 24f),
					VelocityY = (Random.Shared.NextSingle() - 0.5f) * 18f,
					RemainingLife = 1f
				});
			}
		}
		for (int index = _embers.Count - 1; index >= 0; index--)
		{
			EmberParticle ember = _embers[index];
			ember.RemainingLife -= deltaSeconds * 1.5f;
			if (ember.RemainingLife <= 0f)
			{
				_embers.RemoveAt(index);
			}
			else
			{
				ember.OffsetX += ember.VelocityX * deltaSeconds;
				ember.OffsetY += ember.VelocityY * deltaSeconds;
				ember.VelocityY *= 0.95f;
				_embers[index] = ember;
				float particleSize = 0.5f + 1.6f * ember.RemainingLife;
				_fillPaint.Color = frame.Color.WithAlpha((byte)((float)(int)frame.Color.Alpha * ember.RemainingLife * 0.9f));
				canvas.DrawRect(SKRect.Create(frame.Left + ember.OffsetX - particleSize / 2f, frame.Cy + ember.OffsetY - particleSize / 2f, particleSize, particleSize), _fillPaint);
			}
		}
		if (!playing && _embers.Count > 0)
		{
			RequestRedraw();
		}
		float pulse = (ReduceMotion ? 0f : (MathF.Pow(MathF.Max(0f, MathF.Sin(frame.Seconds * MathF.PI * 2f)), 10f) * playingAmount));
		float radius = (3.4f + 1.6f * frame.Hover) * (1f + 0.3f * pulse);
		float glowRadius = (10f + 8f * pulse) / 2f;
		canvas.DrawCircle(frame.Head, frame.Cy, radius, GetGlowPaintForColor(glowRadius, GetProgressGlowColor(frame)));
		_fillPaint.Shader = null;
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(255f * frame.Alpha));
		canvas.DrawCircle(frame.Head, frame.Cy, radius, _fillPaint);
	}

	internal void DrawShapeProgress(BarFrame frame, string title, float playingAmount)
	{
		if (_progressShapeTitle != title || _lyricWeights.Length != 96)
		{
			_progressShapeTitle = title;
			_lyricWeights = LyricStyleCatalog.BuildWeights(title, 96);
		}
		float spacing = frame.Width / 96f;
		float barWidth = MathF.Max(1.6f, spacing - 1.4f);
		float hoverX = ((frame.HoverX >= 0f) ? (frame.Left + frame.HoverX) : (-1f));
		for (int index = 0; index < 96; index++)
		{
			float left = frame.Left + (float)index * spacing;
			float centerX = left + barWidth / 2f;
			float pulse = MathF.Max(0f, 1f - MathF.Abs(centerX - frame.Head) / 9f) * 0.4f * MathF.Abs(MathF.Sin(frame.Seconds * 9f + (float)index)) * playingAmount;
			float height = MathF.Max(2.2f, (_lyricWeights[index] + pulse) * (12f + 4f * frame.Hover));
			SKColor color;
			if (centerX <= frame.Head)
			{
				color = frame.Color;
			}
			else
			{
				color = ((centerX <= hoverX) ? frame.Color.WithAlpha((byte)(112f * frame.Alpha)) : GetProgressTrackColor((byte)56, frame.Alpha));
			}
			DrawRoundedBar(frame.Canvas, left, frame.Cy - height / 2f, barWidth, height, color);
		}
	}

	internal void DrawHeartProgress(BarFrame frame, float playingAmount)
	{
		SKCanvas canvas = frame.Canvas;
		int heartCount = Math.Max(2, (int)(frame.Width / 11f));
		float spacing = frame.Width / (float)(heartCount - 1);
		int playedCount = (int)MathF.Round(frame.Progress * (float)(heartCount - 1));
		for (int index = 0; index < heartCount; index++)
		{
			float x = frame.Left + (float)index * spacing;
			float hover = ((frame.HoverX >= 0f) ? (MathF.Exp(0f - MathF.Pow((x - frame.Left - frame.HoverX) / 16f, 2f)) * frame.Hover) : 0f);
			bool played = index < playedCount;
			float lift = (played ? (MathF.Sin(frame.Seconds * 4f - (float)index * 0.5f) * 1.4f * playingAmount) : 0f);
			float scale = 1f + hover * 0.6f;
			if (index == playedCount)
			{
				float pulse = 1f + 0.18f * MathF.Max(0f, MathF.Sin(frame.Seconds * 7.5f)) * playingAmount;
				DrawHeart(canvas, _fillPaint, _hairlineStrokePaint, x, frame.Cy, 10.5f * pulse * scale,
					GetForegroundColor().WithAlpha((byte)(255f * frame.Alpha)), true);
			}
			else if (played)
			{
				DrawHeart(canvas, _fillPaint, _hairlineStrokePaint, x, frame.Cy + lift, 7.5f * scale, frame.Color, true);
			}
			else
			{
				DrawHeart(canvas, _fillPaint, _hairlineStrokePaint, x, frame.Cy, 7.5f * scale,
					GetProgressTrackColor((byte)(64f + 64f * hover), frame.Alpha), false);
			}
		}
	}

	private void DrawRoundedBar(SKCanvas canvas, float x, float y, float width, float height, SKColor color)
	{
		_fillPaint.Color = color;
		_fillPaint.Shader = null;
		float radius = MathF.Min(width, height) / 2f;
		canvas.DrawRoundRect(SKRect.Create(x, y, width, height), radius, radius, _fillPaint);
	}

	private SKColor GetProgressTrackColor(byte alpha, float opacity)
	{
		return GetContrastColor().WithAlpha((byte)(alpha * opacity));
	}

	internal override void DisposeResources()
	{
		_wavePath?.Dispose();
		_wavePath = null;
		WaveStrokePaint?.Dispose();
		WaveStrokePaint = null;
		WaveStrokeUniforms?.Dispose();
		WaveStrokeUniforms = null;
		ClearCometGradientShader();
	}
}
