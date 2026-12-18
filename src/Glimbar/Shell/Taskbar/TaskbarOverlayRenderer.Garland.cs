using System;
using Glimbar.Core.Common;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float SnowDepth = 7f;
	private const int SnowSeed = 7;
	private const float BulbSpacing = 21f;
	private const float BulbRadius = 3.6f;
	private Func<float, float>? _garlandCurve;
	private SKRect _verticalSnowBounds;
	private Func<float, float>? _verticalSnowCurve;
	private float _verticalSnowStartX;
	private bool _canCacheGarland;
	private SKImage? waveformSnapshot;
	private SKImage? spectrumSnapshot;
	private (SKRect Bar, float Scale) _snowKey;
	private (SKRect Bar, float Scale, IslandSide Edge) _garlandKey;
	private LightGarlandPainter.SnowDriftGeometry? _snowGeometry;
	private (SKRect Bounds, bool Vertical, IslandSide Edge, bool IslandStyle, float SlotsLeft, float Extra, float Peak, float Middle)? _snowGeometryKey;
	private Func<float, float>? _snowCurve;
	private SKPath? _garlandWirePath;
	private SKPaint? _garlandWirePaint;
	private SKPaint? _garlandParticlePaint;

	private void DrawSnowDrift(SKCanvas canvas, SKRect bar, DockSwell? swell, float slotsLeft, float dpiScale)
	{
		if (IsVertical)
		{
			// Snow accumulates across the screen-facing top end of a vertical bar.
			_verticalSnowBounds = GetEdgeTransform(Edge).MapRect(bar);
			LightGarlandPainter.SnowDriftGeometry geometry = GetSnowGeometry(_verticalSnowBounds, true, 0f, null);
			_garlandCurve = _snowCurve;
			_canCacheGarland = swell == null;
			_verticalSnowStartX = bar.Left;
			_particleBaseline = _verticalSnowBounds.Top + 160f;
			using var restore = new CanvasState(canvas);
			canvas.Concat(InverseEdgeTransform);
			geometry.Draw(canvas, 1f);
			_verticalSnowCurve = _snowCurve;
			return;
		}

		_particleBaseline = bar.Bottom;
		float radius = GetCornerRadius(bar);
		LightGarlandPainter.SnowDriftGeometry snow = GetSnowGeometry(bar, false, slotsLeft, swell);
		_garlandCurve = _snowCurve;
		if (swell != null)
		{
			_canCacheGarland = false;
			snow.Draw(canvas, 1f);
			return;
		}
		_canCacheGarland = false;
		SKRect snapshotBounds = GetSnapshotBounds(bar, dpiScale, 14f, MathF.Max(8f, radius + 4f));
		if (waveformSnapshot == null || _snowKey != (bar, dpiScale))
		{
			waveformSnapshot?.Dispose();
			waveformSnapshot = null;
			waveformSnapshot = RenderSnapshot(snapshotBounds, dpiScale, target => snow.Draw(target, 1f));
			_snowKey = (bar, dpiScale);
		}
		if (waveformSnapshot == null)
		{
			snow.Draw(canvas, 1f);
			return;
		}
		canvas.DrawImage(waveformSnapshot, snapshotBounds, SKSamplingOptions.Default);
		_canCacheGarland = true;
	}

	private LightGarlandPainter.SnowDriftGeometry GetSnowGeometry(SKRect bounds, bool vertical, float slotsLeft, DockSwell? swell)
	{
		var key = (bounds, vertical, Edge, IsIslandStyle, vertical ? 0f : slotsLeft,
			vertical ? 0f : (swell?.Extra ?? 0f), vertical ? 0f : (swell?.Peak ?? 0f), vertical ? 0f : (swell?.Middle ?? 0f));
		if (_snowGeometry is null || _snowGeometryKey != key)
		{
			Func<float, float> curve = vertical
				? CreateVerticalEndCurve(bounds)
				: CreateTopEdgeCurve(bounds, GetCornerRadius(bounds), swell, slotsLeft);
			_snowGeometry?.Dispose();
			_snowGeometry = LightGarlandPainter.CreateSnowDriftGeometry(bounds.Left + 1f, bounds.Right - 1f,
				curve, SnowDepth, SnowSeed);
			_snowCurve = _snowGeometry.TopAt;
			_snowGeometryKey = key;
		}
		return _snowGeometry;
	}

	private static Func<float, float> CreateTopEdgeCurve(SKRect bar, float radius, DockSwell? swell, float slotsLeft)
	{
		float leftCenter = bar.Left + radius;
		float rightCenter = bar.Right - radius;
		float leftTop = bar.Top - GetDockLift(swell, leftCenter - slotsLeft);
		float rightTop = bar.Top - GetDockLift(swell, rightCenter - slotsLeft);
		return x =>
		{
			if (x < leftCenter)
			{
				return leftTop + radius - GetCircleRise(radius, leftCenter - x);
			}
			if (x > rightCenter)
			{
				return rightTop + radius - GetCircleRise(radius, x - rightCenter);
			}
			return bar.Top - GetDockLift(swell, x - slotsLeft);
		};
	}

	private Func<float, float> CreateVerticalEndCurve(SKRect bounds)
	{
		float radius = GetCornerRadius(bounds);
		bool onLeft = Edge == IslandSide.Left;
		return x =>
		{
			float fromScreen = onLeft ? x - bounds.Left : bounds.Right - x;
			float fromInside = bounds.Width - fromScreen;
			if (fromInside < radius)
			{
				return bounds.Top + radius - GetCircleRise(radius, radius - fromInside);
			}
			if (IsIslandStyle)
			{
				return fromScreen < radius ? bounds.Top + radius - GetCircleRise(radius, radius - fromScreen) : bounds.Top;
			}
			return fromScreen < FlareRadius ? bounds.Top - FlareRadius + GetCircleRise(FlareRadius, FlareRadius - fromScreen) : bounds.Top;
		};
	}

	internal static float GetCircleRise(float radius, float horizontalOffset) =>
		MathF.Sqrt(MathF.Max(0f, radius * radius - horizontalOffset * horizontalOffset));

	private void DrawGarland(SKCanvas canvas, SKRect bar, float dpiScale)
	{
		if (_garlandCurve is not { } curve)
		{
			return;
		}
		float endCap = IsIslandStyle ? bar.Height / 2f : CornerRadius;
		float startX = bar.Left + endCap * 0.75f;
		float endX = bar.Right - endCap * 0.75f;
		int count = Math.Max(2, (int)((endX - startX) / BulbSpacing) + 1);
		float spacing = (endX - startX) / (count - 1);
		PositionBulbs(count, startX, spacing);
		if (!_canCacheGarland || !IsGarlandStill())
		{
			DrawWireAndBulbs(canvas, startX, endX, spacing, curve);
			_garlandParticlePaint ??= new SKPaint { IsAntialias = true };
			using var restore = new CanvasState(canvas);
			if (IsVertical)
			{
				canvas.Concat(InverseEdgeTransform);
			}
			_particles.Draw(canvas, _garlandParticlePaint);
			return;
		}

		SKRect snapshotBounds = GetSnapshotBounds(bar, dpiScale, 34f, 16f);
		if (spectrumSnapshot == null || _garlandKey != (bar, dpiScale, Edge))
		{
			spectrumSnapshot?.Dispose();
			spectrumSnapshot = null;
			spectrumSnapshot = RenderSnapshot(snapshotBounds, dpiScale,
				target => DrawWireAndBulbs(target, startX, endX, spacing, curve));
			_garlandKey = (bar, dpiScale, Edge);
		}
		if (spectrumSnapshot == null)
		{
			DrawWireAndBulbs(canvas, startX, endX, spacing, curve);
			return;
		}
		canvas.DrawImage(spectrumSnapshot, snapshotBounds, SKSamplingOptions.Default);
	}

	private void DrawWireAndBulbs(SKCanvas canvas, float startX, float endX, float spacing, Func<float, float> curve)
	{
		bool vertical = IsVertical;
		_garlandWirePaint ??= new SKPaint
		{
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = 0.8f,
			Color = new SKColor(20, 42, 29, 140)
		};
#pragma warning disable CS0618 // Reuse one native path instead of building one for every hover frame.
		SKPath wire = _garlandWirePath ??= new SKPath();
		wire.Rewind();
		for (float x = startX; x <= endX; x += 2f)
		{
			float y = curve(x) + (vertical ? -2.2f * MathF.Abs(MathF.Sin((x - startX) / spacing * MathF.PI)) : 1.3f);
			if (x == startX)
			{
				wire.MoveTo(x, y);
			}
			else
			{
				wire.LineTo(x, y);
			}
		}
#pragma warning restore CS0618
		canvas.DrawPath(wire, _garlandWirePaint);
		for (int index = 0; index < _bulbPositions.Length; index++)
		{
			float x = _bulbPositions[index];
			float tilt = (index % 2 == 0 ? -13f : 13f) * 0.6f + (vertical ? 46f : 0f);
			float pulse = _reduceMotion ? 1f : 1f - 0.4f * _pulseStrength * (0.5f + 0.5f * MathF.Sin(_animationTime * 7f - index * 0.75f));
			var center = new SKPoint(x, curve(x) + (vertical ? 0.4f : 1.6f));
			LightGarlandPainter.DrawBulb(canvas, center, BulbRadius, 180f + tilt + spectrumRotations[index],
				LightGarlandPainter.GetBulbColor(index), _bulbScales[index] * pulse, 1f);
		}
	}

	private static SKRect GetSnapshotBounds(SKRect bar, float dpiScale, float above, float below) => new(
		SnapToPixel(bar.Left - 24f, dpiScale), SnapToPixel(bar.Top - above, dpiScale),
		SnapToPixel(bar.Right + 24f, dpiScale), SnapToPixel(bar.Top + below, dpiScale));

	private static SKImage? RenderSnapshot(SKRect bounds, float dpiScale, Action<SKCanvas> draw)
	{
		int width = (int)MathF.Round(bounds.Width * dpiScale);
		int height = (int)MathF.Round(bounds.Height * dpiScale);
		if (width <= 0 || height <= 0)
		{
			return null;
		}
		using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		canvas.Scale(dpiScale);
		canvas.Translate(-bounds.Left, -bounds.Top);
		draw(canvas);
		return surface.Snapshot();
	}

	private void DisposeGarlandSnapshots()
	{
		waveformSnapshot?.Dispose();
		waveformSnapshot = null;
		spectrumSnapshot?.Dispose();
		spectrumSnapshot = null;
		_snowGeometry?.Dispose();
		_snowGeometry = null;
		_snowGeometryKey = null;
		_snowCurve = null;
		_garlandWirePath?.Dispose();
		_garlandWirePath = null;
		_garlandWirePaint?.Dispose();
		_garlandWirePaint = null;
		_garlandParticlePaint?.Dispose();
		_garlandParticlePaint = null;
		_canCacheGarland = false;
	}
}
